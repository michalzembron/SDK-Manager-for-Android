using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SdkManagerForAndroid.Models;

public class AppSettings
{
    public string ThemeColor { get; set; } = "Android";

    public string SdkPath { get; set; } = string.Empty;

    /// <summary>Selected JDK home. Empty means automatic detection.</summary>
    public string JdkPath { get; set; } = string.Empty;

    /// <summary>sdkmanager channel: 0 Stable, 1 Beta, 2 Dev, 3 Canary.</summary>
    public int Channel { get; set; }

    public bool IncludeObsolete { get; set; }

    /// <summary>"none", "http" or "socks".</summary>
    public string ProxyType { get; set; } = "none";

    private string _proxyHost = string.Empty;
    public string ProxyHost
    {
        get => _proxyHost;
        set => _proxyHost = SdkToolOptions.IsValidProxyHost(value) ? value : string.Empty;
    }
    public int ProxyPort { get; set; } = 8080;

    public bool ShowOnlyInstalledUnity { get; set; } = true;
    public bool AvailableStableOnly { get; set; } = true;
    public bool AvailableHideInstalled { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
internal partial class AppSettingsJsonContext : JsonSerializerContext;

public static class AppSettingsService
{
    private const string SettingsFolder = "SdkManagerForAndroid";
    private static readonly string AppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static readonly string SettingsDirectory = Path.Combine(AppData, SettingsFolder);

    public static AppSettings LoadSettings() => LoadSettings(AppData);

    public static AppSettings LoadSettings(string appData)
    {
        try
        {
            var currentPath = Path.Combine(appData, SettingsFolder, "settings.json");
            var path = currentPath;
            // Read preferences from local builds before the rename. Only save to the new folder.
            if (!File.Exists(path))
                path = Path.Combine(appData, "CleanAndroidSDKManager", "settings.json");

            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var settings = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
                if (settings != null)
                {
                    // Scrub invalid proxy hosts saved by previous builds, without modifying legacy files.
                    if (path == currentPath && settings.ProxyHost.Length == 0)
                    {
                        using var document = JsonDocument.Parse(json);
                        if (document.RootElement.TryGetProperty(nameof(AppSettings.ProxyHost), out var host)
                            && host.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(host.GetString()))
                            WriteSettings(settings, currentPath);
                    }
                    return settings;
                }
            }
        }
        catch
        {
            // Ignore read errors and return default
        }

        return new AppSettings();
    }

    private static readonly object SaveLock = new();

    public static void SaveSettings(AppSettings settings)
    {
        // Closing the window can flush the latest choice during a background save.
        lock (SaveLock)
        {
            WriteSettings(settings, Path.Combine(SettingsDirectory, "settings.json"));
        }
    }

    private static void WriteSettings(AppSettings settings, string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var json = JsonSerializer.Serialize(settings, AppSettingsJsonContext.Default.AppSettings);
            File.WriteAllText(path, json);
        }
        catch
        {
            // Ignore write errors (e.g. disk permission edge cases)
        }
    }

    public static string GetInitialSdkPath(AppSettings settings)
    {
        return string.IsNullOrWhiteSpace(settings.SdkPath) ? DetectSdkPath() ?? @"C:\Android" : settings.SdkPath;
    }

    public static string? DetectSdkPath()
    {
        foreach (var variable in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
        {
            var path = Environment.GetEnvironmentVariable(variable);
            if (!string.IsNullOrWhiteSpace(path) && IsValidSdkDirectory(path))
                return path;
        }

        // Check Android Studio default Windows location (%LOCALAPPDATA%\Android\Sdk)
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            var androidStudioPath = Path.Combine(localAppData, "Android", "Sdk");
            if (IsValidSdkDirectory(androidStudioPath))
                return androidStudioPath;
        }

        if (IsValidSdkDirectory(@"C:\Android"))
            return @"C:\Android";

        // Check Unity last because its bundled SDK usually lives in a protected folder.
        foreach (var editor in UnityInstallService.FindEditors())
        {
            if (IsValidSdkDirectory(editor.EmbeddedSdkPath))
                return editor.EmbeddedSdkPath;
        }

        return null;
    }

    public static bool IsDirectoryWritable(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return false;

            var probe = Path.Combine(path, $".sdkmanager-write-test-{Guid.NewGuid():N}");
            using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    private static bool IsValidSdkDirectory(string path) => SdkManagerService.FindCliTool(path) != null;
}
