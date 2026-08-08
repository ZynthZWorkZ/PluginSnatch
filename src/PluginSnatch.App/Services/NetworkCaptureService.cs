using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using PluginSnatch.App.Models;

namespace PluginSnatch.App.Services;

public sealed class NetworkCaptureService
{
    private const int MaxPostDataSizeBytes = 1_048_576;
    private const int MaxStoredResponseBodyLength = 32_768;

    private static readonly HashSet<string> CapturedResourceTypes =
        new(StringComparer.OrdinalIgnoreCase) { "XHR", "Fetch" };

    private readonly CoreWebView2 _core;
    private readonly Action<InvestigatorEvent> _onEvent;
    private readonly Dictionary<string, PendingRequest> _pendingRequests = new();

    public NetworkCaptureService(CoreWebView2 core, Action<InvestigatorEvent> onEvent)
    {
        _core = core;
        _onEvent = onEvent;
    }

    public async Task EnableAsync()
    {
        await _core.CallDevToolsProtocolMethodAsync(
            "Network.enable",
            $$"""{"maxPostDataSize":{{MaxPostDataSizeBytes}}}""");

        var requestReceiver = _core.GetDevToolsProtocolEventReceiver("Network.requestWillBeSent");
        requestReceiver.DevToolsProtocolEventReceived += OnRequestWillBeSent;

        var responseReceiver = _core.GetDevToolsProtocolEventReceiver("Network.responseReceived");
        responseReceiver.DevToolsProtocolEventReceived += OnResponseReceived;

        _onEvent(new InvestigatorEvent
        {
            Kind = InvestigatorEventKind.Info,
            Message = "Network capture enabled (XHR/Fetch; FileCR downloadlink + file-download JSON + redirect Location)."
        });
    }

    private void OnRequestWillBeSent(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        try
        {
            using var document = JsonDocument.Parse(e.ParameterObjectAsJson);
            var root = document.RootElement;

            if (!root.TryGetProperty("requestId", out var requestIdElement) ||
                !root.TryGetProperty("type", out var typeElement))
            {
                return;
            }

            var resourceType = typeElement.GetString();
            if (string.IsNullOrWhiteSpace(resourceType) ||
                !CapturedResourceTypes.Contains(resourceType))
            {
                return;
            }

            if (!root.TryGetProperty("request", out var requestElement) ||
                !requestElement.TryGetProperty("url", out var urlElement) ||
                !requestElement.TryGetProperty("method", out var methodElement))
            {
                return;
            }

            var requestId = requestIdElement.GetString();
            if (string.IsNullOrWhiteSpace(requestId))
            {
                return;
            }

            _pendingRequests[requestId] = new PendingRequest(
                methodElement.GetString() ?? "GET",
                urlElement.GetString() ?? string.Empty,
                resourceType,
                ExtractRequestBody(requestElement));
        }
        catch
        {
            // CDP payloads vary; ignore malformed events during investigation.
        }
    }

    private async void OnResponseReceived(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        try
        {
            using var document = JsonDocument.Parse(e.ParameterObjectAsJson);
            var root = document.RootElement;

            if (!root.TryGetProperty("requestId", out var requestIdElement) ||
                !root.TryGetProperty("type", out var typeElement) ||
                !root.TryGetProperty("response", out var responseElement))
            {
                return;
            }

            var resourceType = typeElement.GetString();
            if (string.IsNullOrWhiteSpace(resourceType) ||
                !CapturedResourceTypes.Contains(resourceType))
            {
                return;
            }

            if (!responseElement.TryGetProperty("url", out var urlElement) ||
                !responseElement.TryGetProperty("status", out var statusElement))
            {
                return;
            }

            var requestId = requestIdElement.GetString() ?? string.Empty;
            var url = urlElement.GetString() ?? string.Empty;
            var status = statusElement.GetInt32();

            var method = "GET";
            string? requestBody = null;
            if (!string.IsNullOrWhiteSpace(requestId) &&
                _pendingRequests.TryGetValue(requestId, out var pending))
            {
                method = pending.Method;
                requestBody = pending.RequestBody;
                if (string.IsNullOrWhiteSpace(url))
                {
                    url = pending.Url;
                }
            }

            string? responseBody = null;
            var captureBody = ShouldCaptureResponseBody(url, method, requestBody, status);
            if (captureBody)
            {
                responseBody = await TryGetResponseBodyAsync(requestId);
            }

            var location = ExtractResponseHeader(responseElement, "location");
            if (string.IsNullOrWhiteSpace(responseBody) && !string.IsNullOrWhiteSpace(location))
            {
                responseBody = $"(redirect) {location}";
            }

            _pendingRequests.Remove(requestId);

            var captureSuffix = BuildCaptureSuffix(requestBody, responseBody);
            _onEvent(new InvestigatorEvent
            {
                Kind = InvestigatorEventKind.Network,
                Message = $"{method} {status} ({resourceType}){captureSuffix}",
                Url = url,
                HttpStatus = status,
                Method = method,
                ResourceType = resourceType,
                RequestBody = requestBody,
                ResponseBody = responseBody,
                IsSuccess = status is >= 200 and < 400
            });
        }
        catch
        {
            // CDP payloads vary; ignore malformed events during investigation.
        }
    }

    private async Task<string?> TryGetResponseBodyAsync(string requestId)
    {
        if (string.IsNullOrWhiteSpace(requestId))
        {
            return null;
        }

        try
        {
            var json = await _core.CallDevToolsProtocolMethodAsync(
                "Network.getResponseBody",
                $$"""{"requestId":"{{requestId}}"}""");

            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.TryGetProperty("body", out var bodyElement))
            {
                return null;
            }

            var body = bodyElement.GetString();
            if (string.IsNullOrEmpty(body))
            {
                return null;
            }

            if (root.TryGetProperty("base64Encoded", out var base64Element) &&
                base64Element.GetBoolean())
            {
                body = Encoding.UTF8.GetString(Convert.FromBase64String(body));
            }

            if (body.Length <= MaxStoredResponseBodyLength)
            {
                return body;
            }

            return body[..MaxStoredResponseBodyLength] + "…";
        }
        catch
        {
            return null;
        }
    }

    private static bool ShouldCaptureResponseBody(
        string url,
        string method,
        string? requestBody,
        int status)
    {
        if (status is < 200 or >= 400)
        {
            return false;
        }

        if (IsHighValueInvestigationUrl(url))
        {
            return true;
        }

        if (url.Contains("mod=search", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("/ajax/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase) &&
               !string.IsNullOrWhiteSpace(requestBody);
    }

    private static bool IsHighValueInvestigationUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (url.Contains("/api/actions/downloadlink", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (url.Contains("file-download.json", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (url.Contains("g-meh.com/api/library/", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("api.g-meh.com/getURL", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return url.Contains("filecr.com/_next/data/", StringComparison.OrdinalIgnoreCase) &&
               url.Contains("postSlug=", StringComparison.OrdinalIgnoreCase);
    }

    private static string? ExtractResponseHeader(JsonElement responseElement, string headerName)
    {
        if (!responseElement.TryGetProperty("headers", out var headersElement))
        {
            return null;
        }

        foreach (var property in headersElement.EnumerateObject())
        {
            if (!string.Equals(property.Name, headerName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return property.Value.GetString();
        }

        return null;
    }

    private static string BuildCaptureSuffix(string? requestBody, string? responseBody)
    {
        var hasRequest = !string.IsNullOrWhiteSpace(requestBody);
        var hasResponse = !string.IsNullOrWhiteSpace(responseBody);

        return (hasRequest, hasResponse) switch
        {
            (true, true) => " + req/res body",
            (true, false) => " + body",
            (false, true) => " + response",
            _ => string.Empty
        };
    }

    private static string? ExtractRequestBody(JsonElement requestElement)
    {
        if (requestElement.TryGetProperty("postData", out var postDataElement))
        {
            var postData = postDataElement.GetString();
            if (!string.IsNullOrWhiteSpace(postData))
            {
                return postData;
            }
        }

        if (!requestElement.TryGetProperty("postDataEntries", out var entriesElement) ||
            entriesElement.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var parts = new List<string>();
        foreach (var entry in entriesElement.EnumerateArray())
        {
            if (entry.TryGetProperty("bytes", out var bytesElement))
            {
                var encoded = bytesElement.GetString();
                if (!string.IsNullOrWhiteSpace(encoded))
                {
                    try
                    {
                        parts.Add(Encoding.UTF8.GetString(Convert.FromBase64String(encoded)));
                    }
                    catch
                    {
                        parts.Add(encoded);
                    }
                }
            }
        }

        return parts.Count == 0 ? null : string.Concat(parts);
    }

    private sealed record PendingRequest(
        string Method,
        string Url,
        string ResourceType,
        string? RequestBody);
}
