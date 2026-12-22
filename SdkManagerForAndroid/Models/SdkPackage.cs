using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace SdkManagerForAndroid.Models;

public enum SdkReleaseChannel
{
    Stable,
    Canary,
    ReleaseCandidate,
    Beta,
    Alpha,
    Preview
}

public partial class SdkPackage
{
    public string Path { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Location { get; init; } = string.Empty;

    /// <summary>A platform's Version is a revision of that API level, not a version of Android.</summary>
    public string VersionLabel => Path.StartsWith("platforms;", StringComparison.OrdinalIgnoreCase) ? "Revision" : "Version";

    // For updates
    public string InstalledVersion { get; init; } = string.Empty;
    public string AvailableVersion { get; init; } = string.Empty;

    public bool IsInstalled { get; set; }
    public bool IsUpdateAvailable { get; init; }

    /// <summary>Disk size for installed packages, download size otherwise. Null when unknown.</summary>
    public long? SizeBytes { get; set; }

    private string? _displayName;
    private int? _categoryIndex;

    public int CategoryIndex => _categoryIndex ??= Array.FindIndex(Categories, category =>
        Path.StartsWith(category.Prefix, StringComparison.OrdinalIgnoreCase) ||
        (category.Alternate != null && Path.StartsWith(category.Alternate, StringComparison.OrdinalIgnoreCase)));

    public string Category => Categories[CategoryIndex].Name;

    public bool HasDistinctPath => !DisplayName.Equals(Path, StringComparison.OrdinalIgnoreCase);

    public string DisplayName => _displayName ??= BuildDisplayName();

    // Public names for API levels, so nobody has to remember that API 34 is Android 14
    private static readonly Dictionary<int, string> AndroidVersionNames = new()
    {
        [21] = "5.0", [22] = "5.1", [23] = "6", [24] = "7.0", [25] = "7.1", [26] = "8.0", [27] = "8.1", [28] = "9",
        [29] = "10", [30] = "11", [31] = "12", [32] = "12L", [33] = "13", [34] = "14", [35] = "15", [36] = "16", [37] = "17"
    };

    [GeneratedRegex(@"^platforms;android-(?<api>\d+)(?<minor>\.\d+)?(?<ext>-ext\d+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex StablePlatformRegex();

    [GeneratedRegex(@"addon-(?:google_apis(?:_(?<type>playstore))?|(?<type>[a-zA-Z0-9_]+))-google-(?<ver>\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex AddonRegex();

    [GeneratedRegex(@"(?i)(?:[-_.]|\b)canary(?:\s*[-_.]?(\d+))?\b")]
    private static partial Regex CanaryRegex();

    [GeneratedRegex(@"(?i)(?:[-_.]|\b)(?:rc|release candidate)(?:\s*[-_.]?(\d+))?\b")]
    private static partial Regex ReleaseCandidateRegex();

    [GeneratedRegex(@"(?i)(?:[-_.]|\b)beta(?:\s*[-_.]?(\d+))?\b")]
    private static partial Regex BetaRegex();

    [GeneratedRegex(@"(?i)(?:[-_.]|\b)alpha(?:\s*[-_.]?(\d+))?\b")]
    private static partial Regex AlphaRegex();

    [GeneratedRegex(@"(?i)(?:[-_.]|\b)preview(?:\s*[-_.]?(\d+))?\b|(?i)\b(Baklava|VanillaIceCream|UpsideDownCake|Tiramisu)\b")]
    private static partial Regex PreviewRegex();

    private string BuildDisplayName()
    {
        var baseName = string.IsNullOrWhiteSpace(Description) ? Path : Description;

        // Platforms (e.g. platforms;android-36 -> Android 16 (API 36))
        var platform = StablePlatformRegex().Match(Path);
        if (platform.Success && int.TryParse(platform.Groups["api"].Value, out var api) && AndroidVersionNames.TryGetValue(api, out var androidVersion))
        {
            return $"Android {androidVersion} (API {platform.Groups["api"].Value}{platform.Groups["minor"].Value}{platform.Groups["ext"].Value})";
        }

        // Add-ons (e.g. add-ons;addon-google_apis-google-19 -> Google APIs 19)
        if (Path.StartsWith("add-ons;", StringComparison.OrdinalIgnoreCase))
        {
            var match = AddonRegex().Match(Path);
            if (match.Success)
            {
                var ver = match.Groups["ver"].Value;
                var type = match.Groups["type"].Value;

                if (!baseName.Contains(ver, StringComparison.OrdinalIgnoreCase))
                {
                    if (type.Equals("playstore", StringComparison.OrdinalIgnoreCase))
                        return $"Google APIs (Play Store) {ver}";
                    if (baseName.Equals("Google APIs", StringComparison.OrdinalIgnoreCase))
                        return $"Google APIs {ver}";

                    return $"{baseName} {ver}";
                }
            }
        }

        // System images and sources often omit the API level in the description.
        var isImage = Path.StartsWith("system-images;", StringComparison.OrdinalIgnoreCase);
        if (isImage || Path.StartsWith("sources;", StringComparison.OrdinalIgnoreCase))
        {
            var apiPart = Path.Split(';', 3)[1].Trim();
            var apiName = apiPart.StartsWith("android-", StringComparison.OrdinalIgnoreCase)
                ? apiPart["android-".Length..]
                : apiPart;

            if (apiName.Length > 0 && !baseName.Contains(apiName, StringComparison.OrdinalIgnoreCase))
                return isImage ? $"{baseName} (API {apiName})" : $"Sources for Android {apiName}";
        }

        return baseName;
    }

    // Unity Compatibility Helpers
    public bool IsCmdlineTools => Path.StartsWith("cmdline-tools;", StringComparison.OrdinalIgnoreCase);

    // First cmdline-tools major whose warnings make Unity report false build errors
    private static int FirstUnityProblematicMajor => UnityCompatService.CmdlineToolsMaxMajor + 1;

    /// <summary>Version number of a cmdline-tools package, taken from Version for the "latest" alias.</summary>
    public double CmdlineVersion
    {
        get
        {
            if (!IsCmdlineTools) return 0;
            var sub = GetCmdlineVersionIdentifier();
            var text = sub.Equals("latest", StringComparison.OrdinalIgnoreCase) ? Version : sub;
            return double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var version) ? version : 0;
        }
    }

    public bool IsUnityRecommended => (int)CmdlineVersion is 12 or 13 or 16 or 21;

    public bool IsUnityProblematic => CmdlineVersion >= FirstUnityProblematicMajor;

    public bool HasUnityTag => IsUnityRecommended || IsUnityProblematic;

    public string UnityTagText =>
        IsUnityRecommended ? "Unity Recommended" :
        IsUnityProblematic ? "Unity: Stderr Warning (v23+)" : string.Empty;

    public string UnityTagTooltip =>
        IsUnityRecommended ? "Verified & natively compatible with Unity Editor (LTS and Unity 6)." :
        IsUnityProblematic ? "cmdline-tools v23+ (Android CLI) emits deprecation warnings to stderr, causing Unity Editor to report false-positive errors. For Unity, use version 21.0 (bundled with current Unity 6 patches) or 16.0." : string.Empty;

    // Prefer a specific release label over a generic preview name.
    private static readonly (SdkReleaseChannel Channel, string Label, Regex Pattern)[] ReleasePatterns =
    [
        (SdkReleaseChannel.Canary, "Canary", CanaryRegex()),
        (SdkReleaseChannel.ReleaseCandidate, "RC", ReleaseCandidateRegex()),
        (SdkReleaseChannel.Beta, "Beta", BetaRegex()),
        (SdkReleaseChannel.Alpha, "Alpha", AlphaRegex()),
        (SdkReleaseChannel.Preview, "Preview", PreviewRegex())
    ];

    private (SdkReleaseChannel Channel, string Tag)? _release;
    private (SdkReleaseChannel Channel, string Tag) Release => _release ??= DetermineReleaseChannel();

    public SdkReleaseChannel ReleaseChannel => Release.Channel;
    public string ReleaseTagText => Release.Tag;
    public bool HasReleaseTag => ReleaseChannel != SdkReleaseChannel.Stable;

    private (SdkReleaseChannel, string) DetermineReleaseChannel()
    {
        var text = $"{Path} {Version} {AvailableVersion} {Description}";
        foreach (var (channel, label, pattern) in ReleasePatterns)
        {
            var match = pattern.Match(text);
            if (!match.Success) continue;

            if (channel == SdkReleaseChannel.Preview && match.Groups[2].Success)
                return (channel, $"Preview ({match.Groups[2].Value})");

            var number = match.Groups[1].Value;
            return (channel, number.Length == 0 ? label : $"{label} {number}");
        }

        return (SdkReleaseChannel.Stable, string.Empty);
    }

    public string ReleaseTagTooltip => ReleaseChannel switch
    {
        SdkReleaseChannel.Canary => "Canary build: Experimental early access version. May contain breaking bugs or unstable behavior.",
        SdkReleaseChannel.ReleaseCandidate => "Release Candidate (RC): Feature-complete pre-release build undergoing final stability verification.",
        SdkReleaseChannel.Beta => "Beta build: Pre-release version for testing and feedback.",
        SdkReleaseChannel.Alpha => "Alpha build: Early experimental pre-release version.",
        SdkReleaseChannel.Preview => "Developer Preview: Early access SDK build for testing new APIs and OS versions.",
        _ => string.Empty
    };

    private string GetCmdlineVersionIdentifier()
    {
        var sep = Path.IndexOf(';');
        return sep >= 0 && sep < Path.Length - 1 ? Path[(sep + 1)..].Trim() : string.Empty;
    }

    // The order here is also the display order. Specific prefixes must precede general ones.
    private static readonly (string Name, string Prefix, string? Alternate)[] Categories =
    [
        ("SDK Platforms", "platforms;", null),
        ("SDK Build-Tools", "build-tools;", null),
        ("Android SDK Command-Line Tools", "cmdline-tools;", null),
        ("CMake", "cmake;", null),
        ("NDK (Side by side)", "ndk;", "ndk-bundle"),
        ("SDK Platform-Tools", "platform-tools", null),
        ("Android Emulator", "emulator", null),
        ("Google APIs & Libraries", "extras;google;", "add-ons;addon-google"),
        ("System Images", "system-images;", null),
        ("Sources for Android SDK", "sources;", null),
        ("SDK Patch Applier", "patcher;", null),
        ("Support & Extras", "extras;", null),
        ("Legacy SDK Tools", "tools", null),
        ("Other Tools", "", null)
    ];
}
