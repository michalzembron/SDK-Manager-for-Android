using System;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace SdkManagerForAndroid.Models;

/// <summary>
/// Unity stores EditorPrefs in the registry under "name_h&lt;hash&gt;", with strings as
/// NUL-terminated UTF-8 binary values. Plain value names are ignored by the Editor.
/// </summary>
public static class UnityEditorPrefs
{
    public const string RegistryKeyPath = @"Software\Unity Technologies\Unity Editor 5.x";

    public static uint HashKey(string key)
    {
        var hash = 5381u;
        foreach (var c in key)
            hash = unchecked(hash * 33) ^ c;
        return hash;
    }

    public static string ValueName(string key) => $"{key}_h{HashKey(key)}";

    public static byte[] EncodeString(string value) => [.. Encoding.UTF8.GetBytes(value), 0];

    public static string? DecodeString(byte[]? value) =>
        value == null ? null : Encoding.UTF8.GetString(value).TrimEnd('\0');
}

public static class UnityEditorToolsService
{
    public static (bool Success, string Message) ConfigureUnityExternalTools(
        string sdkPath,
        string ndkVersion,
        string ndkPrefKey,
        string registryKeyPath = UnityEditorPrefs.RegistryKeyPath,
        bool setEnvironmentVariables = true)
    {
        if (string.IsNullOrWhiteSpace(sdkPath) || !Directory.Exists(sdkPath))
        {
            return (false, "Invalid SDK directory path.");
        }

        // A different NDK would break the build, so the exact version is required here
        var ndkPath = ResolveNdkPath(sdkPath, ndkVersion);
        if (ndkPath == null)
        {
            return (false, $"NDK {ndkVersion} is not installed. Install it first, nothing was changed.");
        }

        var results = new StringBuilder();
        var success = true;

        if (setEnvironmentVariables)
        {
            try
            {
                Environment.SetEnvironmentVariable("ANDROID_HOME", sdkPath, EnvironmentVariableTarget.User);
                Environment.SetEnvironmentVariable("ANDROID_SDK_ROOT", sdkPath, EnvironmentVariableTarget.User);
                Environment.SetEnvironmentVariable("ANDROID_NDK_ROOT", ndkPath, EnvironmentVariableTarget.User);
                Environment.SetEnvironmentVariable("ANDROID_NDK_HOME", ndkPath, EnvironmentVariableTarget.User);
                results.AppendLine($"[ENV] Set ANDROID_HOME and ANDROID_SDK_ROOT = {sdkPath}");
                results.AppendLine($"[ENV] Set ANDROID_NDK_ROOT and ANDROID_NDK_HOME = {ndkPath}");
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or ArgumentException)
            {
                success = false;
                results.AppendLine($"[ERROR] Could not update Environment Variables: {ex.Message}");
            }
        }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(registryKeyPath, true);
                key.SetValue(UnityEditorPrefs.ValueName("AndroidSdkRoot"), UnityEditorPrefs.EncodeString(sdkPath), RegistryValueKind.Binary);
                key.SetValue(UnityEditorPrefs.ValueName(ndkPrefKey), UnityEditorPrefs.EncodeString(ndkPath), RegistryValueKind.Binary);
                key.SetValue(UnityEditorPrefs.ValueName("SdkUseEmbedded"), 0, RegistryValueKind.DWord);
                key.SetValue(UnityEditorPrefs.ValueName("NdkUseEmbedded"), 0, RegistryValueKind.DWord);
                results.AppendLine($"[REGISTRY] Set Unity Android SDK = {sdkPath}");
                results.AppendLine($"[REGISTRY] Set Unity {ndkPrefKey} = {ndkPath}");
                results.AppendLine("[REGISTRY] Turned off the bundled SDK and NDK in Unity Preferences");
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                success = false;
                results.AppendLine($"[ERROR] Could not write to Unity Registry: {ex.Message}");
            }
        }

        return (success, results.ToString());
    }

    /// <summary>True when Unity's Preferences already use this SDK and the expected NDK.</summary>
    public static bool IsActive(
        string sdkPath,
        string ndkVersion,
        string ndkPrefKey,
        string registryKeyPath = UnityEditorPrefs.RegistryKeyPath)
    {
        if (!OperatingSystem.IsWindows()) return false;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(registryKeyPath);
            if (key == null) return false;

            var usesExternalSdk = key.GetValue(UnityEditorPrefs.ValueName("SdkUseEmbedded")) is 0;
            var usesExternalNdk = key.GetValue(UnityEditorPrefs.ValueName("NdkUseEmbedded")) is 0;
            var sdk = UnityEditorPrefs.DecodeString(key.GetValue(UnityEditorPrefs.ValueName("AndroidSdkRoot")) as byte[]);
            var ndk = UnityEditorPrefs.DecodeString(key.GetValue(UnityEditorPrefs.ValueName(ndkPrefKey)) as byte[]);

            return usesExternalSdk && usesExternalNdk
                   && PathsMatch(sdk, sdkPath)
                   && PathsMatch(ndk, Path.Combine(sdkPath, "ndk", ndkVersion));
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    private static bool PathsMatch(string? a, string b) =>
        a != null && string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    public static string GetFormattedPathsForClipboard(string sdkPath, string ndkVersion)
    {
        var ndkPath = ResolveNdkPath(sdkPath, ndkVersion);
        if (ndkPath == null)
            throw new DirectoryNotFoundException($"NDK {ndkVersion} is not installed. Install it first.");

        var sb = new StringBuilder();
        sb.AppendLine($"Android SDK: {sdkPath}");
        sb.AppendLine($"Android NDK: {ndkPath}");
        sb.AppendLine($"Command-Line Tools: {Path.Combine(sdkPath, "cmdline-tools")}");
        return sb.ToString().TrimEnd();
    }

    private static string? ResolveNdkPath(string sdkPath, string ndkVersion)
    {
        if (string.IsNullOrWhiteSpace(ndkVersion)) return null;
        var path = Path.Combine(sdkPath, "ndk", ndkVersion);
        return Directory.Exists(path) ? path : null;
    }
}
