using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SdkManagerForAndroid.Models;

public static partial class SdkVersionComparer
{
    private static readonly string[] PreReleaseStages = ["canary", "alpha", "preview", "beta", "rc"];

    /// <summary>Orders version strings oldest first.</summary>
    public static readonly IComparer<string> VersionOrder = Comparer<string>.Create(CompareVersionStrings);

    [GeneratedRegex(@"(\d+(?:\.\d+)*)\s*$")]
    private static partial Regex TrailingVersionRegex();

    [GeneratedRegex(@"^\s*(?<core>\d+(?:\.\d+)*)[\s\-_.]*(?<stage>canary|alpha|preview|beta|rc)[\s\-_.]*(?<number>\d*)", RegexOptions.IgnoreCase)]
    private static partial Regex PreReleaseRegex();

    [GeneratedRegex(@"addon-(?<tag>[a-zA-Z0-9_]+)-google-\d+", RegexOptions.IgnoreCase)]
    private static partial Regex AddonTagRegex();

    [GeneratedRegex(@"-google-(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex AddonApiRegex();

    [GeneratedRegex(@"[^\d.]")]
    private static partial Regex NonVersionCharRegex();

    public static int Compare(SdkPackage a, SdkPackage b)
    {
        var familyCmp = string.Compare(ExtractFamilyKey(a), ExtractFamilyKey(b), StringComparison.OrdinalIgnoreCase);
        if (familyCmp != 0)
            return familyCmp;

        // Same package family: newest version first
        var verCmp = CompareVersionStrings(ExtractSortKey(b), ExtractSortKey(a));
        if (verCmp != 0)
            return verCmp;

        return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Same order as <see cref="Compare"/>, with each package's keys worked out once instead of per comparison.</summary>
    public static List<SdkPackage> SortForDisplay(IEnumerable<SdkPackage> packages)
    {
        return packages
            .Select(p => (Package: p, Family: ExtractFamilyKey(p), Version: ParsedVersion.Parse(ExtractSortKey(p))))
            .OrderBy(x => x.Family, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(x => x.Version)
            .ThenBy(x => x.Package.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Package)
            .ToList();
    }

    public static string ExtractFamilyKey(SdkPackage package)
    {
        var path = package.Path;
        if (string.IsNullOrWhiteSpace(path))
            return package.DisplayName;

        // System images: system-images;android-XX;<tag>;<abi> or system-images;android-XX;<tag>
        if (path.StartsWith("system-images;", StringComparison.OrdinalIgnoreCase))
        {
            var parts = path.Split(';');
            return parts.Length switch
            {
                >= 4 => $"system-images;{parts[2]};{parts[3]}",
                3 => $"system-images;{parts[2]}",
                _ => "system-images"
            };
        }

        // Add-ons: add-ons;addon-google_apis-google-XX
        if (path.StartsWith("add-ons;", StringComparison.OrdinalIgnoreCase))
        {
            var match = AddonTagRegex().Match(path);
            return match.Success ? $"add-ons;{match.Groups["tag"].Value}" : "add-ons";
        }

        if (path.StartsWith("ndk-bundle", StringComparison.OrdinalIgnoreCase))
            return "ndk";

        // platforms, sources, build-tools, cmdline-tools, cmake, ndk and the rest: the part before the version
        var sep = path.IndexOf(';');
        return sep > 0 ? path[..sep] : path;
    }

    public static string ExtractSortKey(SdkPackage package)
    {
        var path = package.Path;
        if (!string.IsNullOrWhiteSpace(path))
        {
            // System images: system-images;android-34;... -> sort by the API level
            if (path.StartsWith("system-images;", StringComparison.OrdinalIgnoreCase))
            {
                var parts = path.Split(';');
                if (parts.Length >= 2)
                    return TrimAndroidPrefix(parts[1]);
            }

            // Add-ons: add-ons;addon-google_apis-google-19 -> sort by API 19
            if (path.StartsWith("add-ons;", StringComparison.OrdinalIgnoreCase))
            {
                var match = AddonApiRegex().Match(path);
                if (match.Success)
                    return match.Groups[1].Value;
            }

            var separatorIndex = path.IndexOf(';');
            if (separatorIndex >= 0 && separatorIndex < path.Length - 1)
            {
                var pathVersion = TrimAndroidPrefix(path[(separatorIndex + 1)..]);

                // Platforms and sources keep extensions such as 35-ext15, which sort after 35
                if (path.StartsWith("platforms;", StringComparison.OrdinalIgnoreCase) || path.StartsWith("sources;", StringComparison.OrdinalIgnoreCase))
                    return pathVersion;

                var extIndex = pathVersion.IndexOf('-');
                if (extIndex > 0)
                    pathVersion = pathVersion[..extIndex];

                if (!string.IsNullOrWhiteSpace(pathVersion))
                    return pathVersion;
            }
        }

        var displayMatch = TrailingVersionRegex().Match(package.DisplayName);
        return displayMatch.Success ? displayMatch.Groups[1].Value : package.Version;
    }

    private static string TrimAndroidPrefix(string text) =>
        text.StartsWith("android-", StringComparison.OrdinalIgnoreCase) ? text["android-".Length..] : text;

    public static int CompareVersionStrings(string? a, string? b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
            return 0;

        return ParsedVersion.Parse(a).CompareTo(ParsedVersion.Parse(b));
    }

    /// <summary>A version string split into numbers once, so sorting doesn't parse it on every comparison.</summary>
    private sealed class ParsedVersion : IComparable<ParsedVersion>
    {
        private readonly string? _raw;
        private readonly bool _isLatest;
        private readonly int[] _parts;

        // Orders pre-releases of one version; final releases get int.MaxValue
        private readonly int _preRelease;

        private ParsedVersion(string? raw, bool isLatest, int[] parts, int preRelease)
        {
            _raw = raw;
            _isLatest = isLatest;
            _parts = parts;
            _preRelease = preRelease;
        }

        public static ParsedVersion Parse(string? version)
        {
            if (string.Equals(version, "latest", StringComparison.OrdinalIgnoreCase))
                return new ParsedVersion(version, true, [], int.MaxValue);

            if (!string.IsNullOrWhiteSpace(version))
            {
                var match = PreReleaseRegex().Match(version);
                if (match.Success)
                {
                    var stage = Array.IndexOf(PreReleaseStages, match.Groups["stage"].Value.ToLowerInvariant());
                    _ = int.TryParse(match.Groups["number"].Value, out var number);
                    return new ParsedVersion(version, false, ParseParts(match.Groups["core"].Value), stage * 10000 + number);
                }
            }

            return new ParsedVersion(version, false, ParseParts(version), int.MaxValue);
        }

        public int CompareTo(ParsedVersion? other)
        {
            if (other == null) return 1;
            if (string.Equals(_raw, other._raw, StringComparison.OrdinalIgnoreCase)) return 0;
            if (_isLatest) return 1;
            if (other._isLatest) return -1;

            var maxLength = Math.Max(_parts.Length, other._parts.Length);
            for (var i = 0; i < maxLength; i++)
            {
                var valueA = i < _parts.Length ? _parts[i] : 0;
                var valueB = i < other._parts.Length ? other._parts[i] : 0;
                if (valueA != valueB)
                    return valueA.CompareTo(valueB);
            }

            // Same numbers: a final release is newer than any of its pre-releases
            if (_preRelease != other._preRelease)
                return _preRelease.CompareTo(other._preRelease);

            return string.Compare(_raw, other._raw, StringComparison.OrdinalIgnoreCase);
        }

        private static int[] ParseParts(string? version)
        {
            if (string.IsNullOrWhiteSpace(version))
                return [];

            var normalized = NonVersionCharRegex().Replace(version, ".").Trim('.');
            if (normalized.Length == 0)
                return [];

            return normalized
                .Split('.', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => int.TryParse(part, out var number) ? number : 0)
                .ToArray();
        }
    }
}
