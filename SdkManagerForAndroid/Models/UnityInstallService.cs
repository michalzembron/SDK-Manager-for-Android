using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace SdkManagerForAndroid.Models;

public sealed record UnityEditorInstall(string Version, string Path)
{
    private string AndroidPlayerPath =>
        System.IO.Path.Combine(Path, "Editor", "Data", "PlaybackEngines", "AndroidPlayer");

    public string EmbeddedSdkPath => System.IO.Path.Combine(AndroidPlayerPath, "SDK");
    public string EmbeddedJdkPath => System.IO.Path.Combine(AndroidPlayerPath, "OpenJDK");
}

public static class UnityInstallService
{
    public static List<UnityEditorInstall> FindEditors()
    {
        var editors = new List<UnityEditorInstall>();

        foreach (var root in GetEditorRoots())
        {
            try
            {
                if (!Directory.Exists(root)) continue;

                editors.AddRange(Directory.GetDirectories(root)
                    .Where(dir => File.Exists(Path.Combine(dir, "Editor", "Unity.exe")))
                    .Select(dir => new UnityEditorInstall(Path.GetFileName(dir), dir)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Skip unreadable locations
            }
        }

        return editors
            .DistinctBy(e => e.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static bool IsEditorRunning()
    {
        var processes = Process.GetProcessesByName("Unity");
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }

    private static IEnumerable<string> GetEditorRoots()
    {
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity", "Hub", "Editor");

        var secondary = ReadHubSecondaryInstallPath();
        if (!string.IsNullOrWhiteSpace(secondary))
            yield return secondary;
    }

    // Unity Hub stores a custom install location as a bare JSON string
    private static string? ReadHubSecondaryInstallPath()
    {
        var file = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "UnityHub",
            "secondaryInstallPath.json");

        try
        {
            if (!File.Exists(file)) return null;

            using var document = JsonDocument.Parse(File.ReadAllText(file));
            return document.RootElement.ValueKind == JsonValueKind.String ? document.RootElement.GetString() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
