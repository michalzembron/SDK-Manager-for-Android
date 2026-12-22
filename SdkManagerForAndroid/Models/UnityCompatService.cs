using System;
using System.Collections.Generic;
using System.Linq;

namespace SdkManagerForAndroid.Models;

public enum UnityStatusKind
{
    Ok,
    Warning,
    Error,
    Neutral
}

public class UnityVersionRequirement
{
    public string UnityVersion { get; set; } = string.Empty;
    public string BuildToolsVersion { get; set; } = string.Empty;

    /// <summary>The version Unity documents and bundles; installed and kept by cleanup.</summary>
    public string CmdlineToolsVersion { get; set; } = string.Empty;

    /// <summary>Oldest major known to work, as bundled by earlier patches of the same editor line.</summary>
    public int CmdlineToolsMajor { get; set; }

    /// <summary>
    /// Newest major known to work. Newer cmdline-tools print warnings to stderr that Unity reports as
    /// build errors, and JDK 11 editors can't run tools built for Java 17.
    /// </summary>
    public int CmdlineToolsMaxMajor { get; set; }

    public string PlatformToolsVersion { get; set; } = string.Empty;
    public string NdkVersion { get; set; } = string.Empty;

    /// <summary>Unity keeps one EditorPrefs entry per NDK release.</summary>
    public string NdkPrefKey { get; set; } = string.Empty;

    public int JdkMajor { get; set; }
    public string CmakeVersion { get; set; } = string.Empty;

    public int EditorMajor { get; set; }
    public int EditorMinorFrom { get; set; }
    public int EditorMinorTo { get; set; }

    public string CmdlineToolsPackagePath => $"cmdline-tools;{CmdlineToolsVersion}";

    public bool AcceptsCmdlineTools(SdkPackage package)
    {
        var major = (int)package.CmdlineVersion;
        return major >= CmdlineToolsMajor && major <= CmdlineToolsMaxMajor;
    }

    public bool MatchesEditor(string editorVersion)
    {
        var parts = editorVersion.Split('.');
        return parts.Length >= 2
               && int.TryParse(parts[0], out var major)
               && int.TryParse(parts[1], out var minor)
               && major == EditorMajor
               && minor >= EditorMinorFrom
               && minor <= EditorMinorTo;
    }
}

public class UnityToolStatus
{
    public string ToolName { get; set; } = string.Empty;
    public string RequiredVersion { get; set; } = string.Empty;
    public string InstalledVersion { get; set; } = string.Empty;
    public string PackagePath { get; set; } = string.Empty;
    public bool IsInstalled { get; set; }
    public bool IsVersionMatch { get; set; }

    /// <summary>Reported for information only: Unity can use its own bundled copy.</summary>
    public bool IsOptional { get; set; }

    public bool CanInstall => !IsVersionMatch && !string.IsNullOrWhiteSpace(PackagePath);
    public string ActionButtonText => !IsInstalled ? "Install" : "Fix Version";

    public bool IsReady => IsInstalled && IsVersionMatch;

    public UnityStatusKind StatusKind =>
        IsReady ? UnityStatusKind.Ok :
        IsOptional ? UnityStatusKind.Neutral :
        IsInstalled ? UnityStatusKind.Warning : UnityStatusKind.Error;

    public string StatusIcon => IsReady ? "✓" : IsOptional ? "i" : IsInstalled ? "~" : "✗";

    public string StatusText =>
        IsReady ? "Compatible" :
        IsOptional ? "Uses Unity’s bundled JDK" :
        IsInstalled ? "Unsupported version" : "Not installed";

    public string InstalledVersionDisplay => string.IsNullOrEmpty(InstalledVersion) ? "—" : InstalledVersion;
}

public class UnityVersionStatus
{
    public string UnityVersion { get; set; } = string.Empty;
    public string NdkVersion { get; set; } = string.Empty;
    public string NdkPrefKey { get; set; } = string.Empty;
    public List<string> InstalledEditors { get; set; } = [];
    public List<UnityToolStatus> Tools { get; set; } = [];

    private IEnumerable<UnityToolStatus> RequiredTools => Tools.Where(t => !t.IsOptional);

    public bool AllInstalled => RequiredTools.All(t => t.IsReady);
    public bool AnyMissing => RequiredTools.Any(t => !t.IsInstalled);
    public bool AnyUnsupportedInstalled => RequiredTools.Any(t => t.IsInstalled && !t.IsVersionMatch);
    public bool CanInstallAllMissing => Tools.Any(t => t.CanInstall);
    public List<UnityToolStatus> MissingTools => Tools.Where(t => t.CanInstall).ToList();

    public bool HasInstalledEditors => InstalledEditors.Count > 0;
    public string InstalledEditorsText => $"On this computer: {string.Join(", ", InstalledEditors)}";

    /// <summary>Unity's Preferences already point at this SDK and this version's NDK.</summary>
    public bool IsActive { get; set; }
    public bool CanSetActive => !IsActive;

    public UnityStatusKind OverallStatusKind =>
        AllInstalled ? UnityStatusKind.Ok : AnyMissing ? UnityStatusKind.Error : UnityStatusKind.Warning;

    public string OverallStatusText =>
        AllInstalled ? "Ready" : AnyMissing ? "Missing packages" : "Version mismatch";
}

public class UnityCompatService
{
    // Every Unity 6 line accepts the same cmdline-tools range: 16 is the oldest bundled, 23+ prints
    // Android CLI warnings that Unity reports as build errors
    private const int Unity6CmdlineToolsMinMajor = 16;
    private const int Unity6CmdlineToolsMaxMajor = 22;

    // From Unity's "Supported dependency versions" pages (6000.7 manual, plus the 6000.0, 6000.3 and
    // 6000.6 pages it links to). Unity lists versions per patch; each row holds what the newest patch
    // of that line bundles. Platform tools and build tools are minimums, so older patches are covered.
    private static readonly List<UnityVersionRequirement> _knownRequirements =
    [
        Unity6("Unity 6000.3+", 3, int.MaxValue, "36.0.0", "21.0", "37.0.1"),
        Unity6("Unity 6000.2", 2, 2, "36.0.0", "16.0", "36.0.0"),
        Unity6("Unity 6000.1", 1, 1, "34.0.0", "16.0", "34.0.5"),
        Unity6("Unity 6000.0", 0, 0, "36.0.0", "21.0", "37.0.1"),

        new UnityVersionRequirement
        {
            UnityVersion = "Unity 2022.3 LTS",
            BuildToolsVersion = "34.0.0",
            CmdlineToolsVersion = "6.0",
            CmdlineToolsMajor = 6,
            CmdlineToolsMaxMajor = 6,
            PlatformToolsVersion = "32.0.0",
            NdkVersion = "23.1.7779620",
            NdkPrefKey = "AndroidNdkRootR23B",
            JdkMajor = 11,
            CmakeVersion = "N/A",
            EditorMajor = 2022,
            EditorMinorFrom = 3,
            EditorMinorTo = 3
        },

        new UnityVersionRequirement
        {
            UnityVersion = "Unity 2021.3 LTS",
            BuildToolsVersion = "34.0.0",
            CmdlineToolsVersion = "6.0",
            CmdlineToolsMajor = 6,
            CmdlineToolsMaxMajor = 6,
            PlatformToolsVersion = "32.0.0",
            NdkVersion = "21.3.6528147",
            NdkPrefKey = "AndroidNdkRootR21D",
            JdkMajor = 11,
            CmakeVersion = "N/A",
            EditorMajor = 2021,
            EditorMinorFrom = 3,
            EditorMinorTo = 3
        }
    ];

    /// <summary>cmdline-tools version bundled with the newest Unity release.</summary>
    public static string NewestCmdlineToolsVersion => _knownRequirements[0].CmdlineToolsVersion;

    /// <summary>Newest cmdline-tools major any known Unity version works with.</summary>
    public static int CmdlineToolsMaxMajor => _knownRequirements.Max(r => r.CmdlineToolsMaxMajor);

    private static UnityVersionRequirement Unity6(
        string label, int minorFrom, int minorTo, string buildTools, string cmdlineTools, string platformTools) => new()
    {
        UnityVersion = label,
        BuildToolsVersion = buildTools,
        CmdlineToolsVersion = cmdlineTools,
        CmdlineToolsMajor = Unity6CmdlineToolsMinMajor,
        CmdlineToolsMaxMajor = Unity6CmdlineToolsMaxMajor,
        PlatformToolsVersion = platformTools,
        NdkVersion = "27.2.12479018",
        NdkPrefKey = "AndroidNdkRootR27C",
        JdkMajor = 17,
        CmakeVersion = "3.22.1",
        EditorMajor = 6000,
        EditorMinorFrom = minorFrom,
        EditorMinorTo = minorTo
    };

    public List<UnityVersionStatus> CheckCompatibility(
        List<SdkPackage> installedPackages,
        IReadOnlyList<JdkInfo>? jdks = null,
        IReadOnlyList<UnityEditorInstall>? editors = null)
    {
        var result = new List<UnityVersionStatus>();
        var byTool = installedPackages.ToLookup(p => p.Path.Split(';', 2)[0], StringComparer.OrdinalIgnoreCase);
        var commandLineTools = installedPackages.Where(p => p.IsCmdlineTools).ToList();

        foreach (var req in _knownRequirements)
        {
            var status = new UnityVersionStatus
            {
                UnityVersion = req.UnityVersion,
                NdkVersion = req.NdkVersion,
                NdkPrefKey = req.NdkPrefKey,
                InstalledEditors = (editors ?? [])
                    .Where(e => req.MatchesEditor(e.Version))
                    .Select(e => e.Version)
                    .ToList()
            };

            // Build and platform tools have minimum versions. NDK and CMake must match exactly.
            status.Tools.Add(PackageStatus("Build Tools", "build-tools", req.BuildToolsVersion, minimum: true));
            status.Tools.Add(PackageStatus("Platform Tools", "platform-tools", req.PlatformToolsVersion, minimum: true));
            status.Tools.Add(CreateCmdlineToolsStatus(req, commandLineTools));
            status.Tools.Add(PackageStatus("NDK", "ndk", req.NdkVersion));
            if (req.CmakeVersion != "N/A")
                status.Tools.Add(PackageStatus("CMake", "cmake", req.CmakeVersion));

            status.Tools.Add(CreateJdkStatus(req, jdks ?? []));

            result.Add(status);
        }

        return result;

        UnityToolStatus PackageStatus(string name, string tool, string required, bool minimum = false)
        {
            var candidates = byTool[tool];
            var exact = minimum ? null : candidates.FirstOrDefault(p =>
                SdkVersionComparer.CompareVersionStrings(GetPackageVersion(p), required) == 0);
            var installed = exact ?? FindNewest(candidates);
            var version = installed == null ? string.Empty : GetPackageVersion(installed);
            return new UnityToolStatus
            {
                ToolName = name,
                RequiredVersion = minimum ? required + "+" : required,
                InstalledVersion = version,
                PackagePath = tool == "platform-tools" ? tool : $"{tool};{required}",
                IsInstalled = installed != null,
                IsVersionMatch = minimum
                    ? version.Length > 0 && SdkVersionComparer.CompareVersionStrings(version, required) >= 0
                    : exact != null
            };
        }
    }

    /// <summary>Package paths that must survive a cleanup, for the given editors or every known Unity version.</summary>
    public HashSet<string> GetProtectedPackagePaths(
        IReadOnlyList<UnityEditorInstall> editors,
        IReadOnlyList<SdkPackage> installedPackages)
    {
        // Unknown editors may rely on any of the versions we know about.
        var requirements = editors.Count == 0 || editors.Any(e => !_knownRequirements.Exists(r => r.MatchesEditor(e.Version)))
            ? _knownRequirements
            : _knownRequirements.Where(r => editors.Any(e => r.MatchesEditor(e.Version))).ToList();

        var installedTools = installedPackages.Where(p => p.IsCmdlineTools).ToList();

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var req in requirements)
        {
            paths.Add($"build-tools;{req.BuildToolsVersion}");
            paths.Add($"ndk;{req.NdkVersion}");

            paths.Add(req.CmdlineToolsPackagePath);

            // Without the documented version, the newest one in Unity's working range is the one to keep
            if (!installedTools.Exists(p => p.Path.Equals(req.CmdlineToolsPackagePath, StringComparison.OrdinalIgnoreCase))
                && FindNewestAccepted(req, installedTools) is { } accepted)
            {
                paths.Add(accepted.Path);
            }

            if (req.CmakeVersion != "N/A")
                paths.Add($"cmake;{req.CmakeVersion}");
        }

        return paths;
    }

    private static UnityToolStatus CreateCmdlineToolsStatus(UnityVersionRequirement req, List<SdkPackage> tools)
    {
        var accepted = FindNewestAccepted(req, tools);
        var best = accepted ?? FindNewest(tools);

        return new UnityToolStatus
        {
            ToolName = "Command-line Tools",
            RequiredVersion = req.CmdlineToolsMaxMajor > req.CmdlineToolsMajor
                ? $"{req.CmdlineToolsMajor} - {req.CmdlineToolsMaxMajor}"
                : req.CmdlineToolsMajor.ToString(),
            InstalledVersion = best != null ? GetPackageVersion(best) : "",
            PackagePath = req.CmdlineToolsPackagePath,
            IsInstalled = best != null,
            IsVersionMatch = accepted != null
        };
    }

    private static UnityToolStatus CreateJdkStatus(UnityVersionRequirement req, IReadOnlyList<JdkInfo> jdks)
    {
        var match = jdks.FirstOrDefault(j => j.MajorVersion == req.JdkMajor);

        return new UnityToolStatus
        {
            ToolName = "JDK",
            RequiredVersion = req.JdkMajor.ToString(),
            InstalledVersion = match?.Version ?? string.Empty,
            IsInstalled = match != null,
            IsVersionMatch = match != null,
            IsOptional = true
        };
    }

    private static SdkPackage? FindNewestAccepted(UnityVersionRequirement req, IEnumerable<SdkPackage> tools) =>
        FindNewest(tools.Where(req.AcceptsCmdlineTools));

    private static SdkPackage? FindNewest(IEnumerable<SdkPackage> packages) =>
        packages.MaxBy(GetPackageVersion, SdkVersionComparer.VersionOrder);

    private static string GetPackageVersion(SdkPackage package)
    {
        if (!string.IsNullOrWhiteSpace(package.Version))
            return package.Version.Trim();

        var separatorIndex = package.Path.IndexOf(';');
        if (separatorIndex >= 0 && separatorIndex < package.Path.Length - 1)
            return package.Path[(separatorIndex + 1)..].Trim();

        return string.Empty;
    }
}
