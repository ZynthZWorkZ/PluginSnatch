using System.IO;
using System.Net;

namespace PluginSnatch.Sources.FileCr;

public static class FileCrSession
{
    public const string ExtensionId = "cgdlgjfaminolmljfokbbienpoibhknp";

    public static string UserIdCookieName => $"user_id_{ExtensionId}";

    public static string GetOrCreateUserId()
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PluginSnatch",
            "filecr-user-id.txt");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        if (File.Exists(path))
        {
            var existing = File.ReadAllText(path).Trim();
            if (Guid.TryParse(existing, out _))
            {
                return existing;
            }
        }

        var userId = Guid.NewGuid().ToString();
        File.WriteAllText(path, userId);
        return userId;
    }

    public static string BuildCookieHeader()
    {
        var userId = GetOrCreateUserId();
        return $"extensionIsInstalled=true; {UserIdCookieName}={userId}";
    }

    public static void ApplyToCookieContainer(CookieContainer container, Uri baseUri)
    {
        foreach (var domain in new[] { ".filecr.com", "filecr.com" })
        {
            container.Add(baseUri, new Cookie("extensionIsInstalled", "true", "/", domain));
            container.Add(baseUri, new Cookie(UserIdCookieName, GetOrCreateUserId(), "/", domain));
        }
    }
}
