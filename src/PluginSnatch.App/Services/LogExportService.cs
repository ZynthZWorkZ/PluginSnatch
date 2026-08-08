using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PluginSnatch.App.Models;

namespace PluginSnatch.App.Services;

public static class LogExportService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string LogsDirectory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PluginSnatch",
            "logs");

    public static string SaveSession(
        string site,
        string query,
        string url,
        IEnumerable<InvestigatorEvent> events)
    {
        Directory.CreateDirectory(LogsDirectory);

        var export = new InvestigatorSessionExport
        {
            Site = site,
            Query = query,
            Url = url,
            SavedAt = DateTimeOffset.Now,
            Events = events.Reverse().ToList()
        };

        var fileName = $"{SanitizeFileName(site)}_{SanitizeFileName(query)}_{DateTime.Now:yyyyMMdd_HHmmss}.json";
        var path = Path.Combine(LogsDirectory, fileName);

        var json = JsonSerializer.Serialize(export, JsonOptions);
        File.WriteAllText(path, json);

        return path;
    }

    private static string SanitizeFileName(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "session";
        }

        var sanitized = Regex.Replace(value.Trim(), @"[^\w\-]+", "_");
        return sanitized.Trim('_').Length == 0 ? "session" : sanitized;
    }
}
