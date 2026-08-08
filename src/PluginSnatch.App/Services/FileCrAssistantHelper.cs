using Microsoft.Web.WebView2.Core;
using PluginSnatch.Sources.FileCr;

namespace PluginSnatch.App.Services;

internal static class FileCrAssistantHelper
{
    public static string ExtensionId => FileCrSession.ExtensionId;

    private static string UserIdCookieName => FileCrSession.UserIdCookieName;

    public static bool IsFileCr(Uri url) =>
        url.Host.Contains("filecr.com", StringComparison.OrdinalIgnoreCase);

    public static Task PrepareAsync(CoreWebView2 core, CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        SetAssistantCookies(core);
        return core.AddScriptToExecuteOnDocumentCreatedAsync(
            """
            (() => {
              if (!location.hostname.includes('filecr.com')) {
                return;
              }
              if (window.__pluginSnatchFileCrAssistant) {
                return;
              }
              window.__pluginSnatchFileCrAssistant = true;

              window.addEventListener('message', (event) => {
                if (!event?.data || typeof event.data !== 'object') {
                  return;
                }

                const response = {
                  direction: 'from-content-script',
                  responseFor: event.data.id,
                  type: 'response',
                };

                if (event.data.action === 'app.info') {
                  response.data = {
                    id: 'cgdlgjfaminolmljfokbbienpoibhknp',
                    version: '9.9.9',
                  };
                  window.postMessage(response, '*');
                  return;
                }

                if (event.data.id === 'install-check') {
                  window.postMessage(response, '*');
                  return;
                }

                if (event.data.action === 'downloads.extractLink' && event.data.data?.url) {
                  response.data = event.data.data.url;
                  window.location.href = event.data.data.url;
                  window.postMessage(response, '*');
                }
              });

              if (!document.cookie.includes('extensionIsInstalled')) {
                document.cookie = 'extensionIsInstalled=true;path=/;domain=.filecr.com';
              }
            })();
            """);
    }

    public static async Task EnsureAssistantAsync(
        CoreWebView2 core,
        CancellationToken cancellationToken = default)
    {
        SetAssistantCookies(core);
        await core.ExecuteScriptAsync(InjectionScript);
        cancellationToken.ThrowIfCancellationRequested();
    }

    private static void SetAssistantCookies(CoreWebView2 core)
    {
        var manager = core.CookieManager;
        var userId = GetOrCreateUserId();

        foreach (var domain in new[] { ".filecr.com", "filecr.com" })
        {
            AddCookie(manager, "extensionIsInstalled", "true", domain);
            AddCookie(manager, UserIdCookieName, userId, domain);
        }
    }

    private static string GetOrCreateUserId() => FileCrSession.GetOrCreateUserId();

    private static void AddCookie(
        CoreWebView2CookieManager manager,
        string name,
        string value,
        string domain)
    {
        var cookie = manager.CreateCookie(name, value, domain, "/");
        cookie.IsSecure = true;
        cookie.SameSite = CoreWebView2CookieSameSiteKind.None;
        manager.AddOrUpdateCookie(cookie);
    }

    // Mirrors the public FileCR Assistant handshake used by the site.
    private const string InjectionScript =
        """
        (() => {
          if (window.__pluginSnatchFileCrAssistant) {
            return;
          }
          window.__pluginSnatchFileCrAssistant = true;

          window.addEventListener('message', (event) => {
            if (!event?.data || typeof event.data !== 'object') {
              return;
            }

            const response = {
              direction: 'from-content-script',
              responseFor: event.data.id,
              type: 'response',
            };

            if (event.data.action === 'app.info') {
              response.data = {
                id: 'cgdlgjfaminolmljfokbbienpoibhknp',
                version: '9.9.9',
              };
              window.postMessage(response, '*');
              return;
            }

            if (event.data.id === 'install-check') {
              window.postMessage(response, '*');
              return;
            }

            if (event.data.action === 'downloads.extractLink' && event.data.data?.url) {
              response.data = event.data.data.url;
              window.location.href = event.data.data.url;
              window.postMessage(response, '*');
            }
          });

          if (!document.cookie.includes('extensionIsInstalled')) {
            document.cookie = 'extensionIsInstalled=true;path=/;domain=.filecr.com';
          }
        })();
        """;
}
