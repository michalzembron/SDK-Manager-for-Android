using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SdkManagerForAndroid.Models;

public sealed record JdkInfo(string HomePath, string Version, int MajorVersion, string Source)
{
    public string DisplayName => $"Java {Version} ({Source}) - {HomePath}";
}

public static partial class JdkService
{
    private static readonly string[] VendorFolders =
        ["Eclipse Adoptium", "Java", "Microsoft", "Zulu", "Amazon Corretto", "BellSoft", "Semeru"];

    public static List<JdkInfo> FindInstalledJdks(IEnumerable<UnityEditorInstall> editors)
    {
        var found = new Dictionary<string, JdkInfo>(StringComparer.OrdinalIgnoreCase);

        void Add(string? home, string source)
        {
            var jdk = Inspect(home, source);
            if (jdk != null)
                found.TryAdd(NormalizePath(jdk.HomePath), jdk);
        }

        Add(Environment.GetEnvironmentVariable("JAVA_HOME"), "JAVA_HOME");

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (File.Exists(Path.Combine(dir, "java.exe")))
                Add(Path.GetDirectoryName(dir.TrimEnd('\\', '/')), "PATH");
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        foreach (var studio in new[]
                 {
                     Path.Combine(programFiles, "Android", "Android Studio"),
                     Path.Combine(localAppData, "Programs", "Android Studio")
                 })
        {
            Add(Path.Combine(studio, "jbr"), "Android Studio");
            Add(Path.Combine(studio, "jre"), "Android Studio");
        }

        foreach (var editor in editors)
            Add(editor.EmbeddedJdkPath, $"Unity {editor.Version}");

        foreach (var vendor in VendorFolders)
        {
            var vendorDir = Path.Combine(programFiles, vendor);
            if (!Directory.Exists(vendorDir)) continue;

            string[] dirs;
            try
            {
                dirs = Directory.GetDirectories(vendorDir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var dir in dirs)
                Add(dir, vendor);
        }

        return found.Values
            .OrderByDescending(j => j.MajorVersion)
            .ThenBy(j => j.HomePath, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Oldest Java that runs current cmdline-tools (class file version 61).</summary>
    public const int MinimumToolsJavaMajor = 17;

    /// <summary>
    /// Selected path first, then JAVA_HOME or a PATH entry new enough to run the tools, then the newest JDK found.
    /// </summary>
    public static JdkInfo? Resolve(string? selectedPath, IReadOnlyList<JdkInfo> installed)
    {
        if (!string.IsNullOrWhiteSpace(selectedPath))
        {
            var selected = Inspect(selectedPath, "Selected");
            if (selected != null) return selected;
        }

        var usable = installed.Where(j => j.MajorVersion >= MinimumToolsJavaMajor).ToList();
        return usable.Find(j => j.Source == "JAVA_HOME")
               ?? usable.Find(j => j.Source == "PATH")
               ?? installed.FirstOrDefault();
    }

    public static JdkInfo? Inspect(string? homePath, string source)
    {
        if (string.IsNullOrWhiteSpace(homePath)) return null;

        try
        {
            var home = homePath.TrimEnd('\\', '/');
            if (!File.Exists(Path.Combine(home, "bin", "java.exe"))) return null;

            var version = ReadVersion(Path.Combine(home, "release"));
            return new JdkInfo(home, version ?? "unknown", ParseMajorVersion(version), source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public static int ParseMajorVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return 0;

        var parts = version.Split('.', '_', '-', '+');
        if (!int.TryParse(parts[0], out var first)) return 0;

        // Legacy numbering: 1.8.0_292 is Java 8
        if (first == 1 && parts.Length > 1 && int.TryParse(parts[1], out var second))
            return second;

        return first;
    }

    private static string? ReadVersion(string releaseFile)
    {
        if (!File.Exists(releaseFile)) return null;

        var match = JavaVersionRegex().Match(File.ReadAllText(releaseFile));
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string NormalizePath(string path) => path.TrimEnd('\\', '/');

    [GeneratedRegex("^JAVA_VERSION=\"([^\"]+)\"", RegexOptions.Multiline)]
    private static partial Regex JavaVersionRegex();
}
