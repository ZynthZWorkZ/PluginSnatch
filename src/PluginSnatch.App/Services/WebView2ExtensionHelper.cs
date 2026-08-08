using System.IO;
using Microsoft.Web.WebView2.Core;
using PluginSnatch.App.Models;

namespace PluginSnatch.App.Services;

internal static class WebView2ExtensionHelper
{
    private static readonly (string Folder, string DisplayName)[] BundledExtensions =
    [
        ("crx-extractor", "CRX Extractor/Downloader"),
        ("crx-launcher", "CRXLauncher")
    ];

    public static async Task InstallBundledExtensionsAsync(
        CoreWebView2 core,
        Action<InvestigatorEvent> onEvent,
        CancellationToken cancellationToken = default)
    {
        var extensionsRoot = Path.Combine(AppContext.BaseDirectory, "Assets", "Extensions");

        foreach (var (folder, displayName) in BundledExtensions)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var extensionPath = Path.Combine(extensionsRoot, folder);
            var manifestPath = Path.Combine(extensionPath, "manifest.json");

            if (!Directory.Exists(extensionPath) || !File.Exists(manifestPath))
            {
                onEvent(new InvestigatorEvent
                {
                    Kind = InvestigatorEventKind.Error,
                    Message = $"Extension bundle missing: {displayName} ({extensionPath})"
                });
                continue;
            }

            try
            {
                var installed = await core.Profile.AddBrowserExtensionAsync(extensionPath);
                onEvent(new InvestigatorEvent
                {
                    Kind = InvestigatorEventKind.Info,
                    Message = $"Loaded extension: {displayName} ({installed.Name}, id={installed.Id})"
                });
            }
            catch (Exception ex)
            {
                onEvent(new InvestigatorEvent
                {
                    Kind = InvestigatorEventKind.Error,
                    Message = $"Failed to load extension {displayName}: {ex.Message}"
                });
            }
        }
    }
}
