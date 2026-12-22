using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace SdkManagerForAndroid.Models;

public sealed record CleanupCandidate(SdkPackage Package, string Reason);

public sealed record SdkSizes(long TotalBytes, IReadOnlyDictionary<string, long> BytesByLocation);

public sealed record LeftoverItem(string Path, long SizeBytes)
{
    public string SizeText => SdkCleanupService.FormatSize(SizeBytes);
}

public static class SdkCleanupService
{
    public const string TempToolPrefix = "SdkManagerForAndroid_temp_";

    // Versioned side-by-side packages where an older copy is normally redundant. Platforms are
    // left out: projects target old API levels on purpose.
    private static readonly string[] SupersededFamilies = ["build-tools", "ndk", "cmake", "cmdline-tools"];

    private static readonly string[] SdkLeftovers =
        [".temp", ".downloadIntermediates", "cmdline-tools-temp.zip", "cmdline-tools-temp-extract"];

    /// <summary>Older side-by-side versions, excluding anything in <paramref name="protectedPaths"/>.</summary>
    public static List<CleanupCandidate> FindCandidates(IEnumerable<SdkPackage> installed, IReadOnlySet<string> protectedPaths)
    {
        var result = new List<CleanupCandidate>();

        foreach (var family in installed
                     .Where(p => p.Path.Contains(';') && SupersededFamilies.Contains(SdkVersionComparer.ExtractFamilyKey(p)))
                     .GroupBy(SdkVersionComparer.ExtractFamilyKey))
        {
            var ordered = family
                .OrderByDescending(p => p.Version, SdkVersionComparer.VersionOrder)
                .ToList();

            var newest = ordered[0];
            result.AddRange(ordered
                .Skip(1)
                .Where(p => !protectedPaths.Contains(p.Path))
                .Select(p => new CleanupCandidate(p, $"Older than {newest.Version}")));
        }

        return result;
    }

    public static List<LeftoverItem> FindLeftovers(string sdkPath, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var paths = SdkLeftovers.Select(name => Path.Combine(sdkPath, name)).ToList();

        try
        {
            paths.AddRange(Directory.GetDirectories(Path.GetTempPath(), TempToolPrefix + "*")
                .Where(path => Guid.TryParseExact(Path.GetFileName(path)[TempToolPrefix.Length..], "N", out _))
                .Where(path => Directory.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddDays(-1)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The system temp folder is optional here
        }

        return paths
            .Select(path => new LeftoverItem(path, GetPathSize(path, token)))
            .Where(item => item.SizeBytes > 0)
            .ToList();
    }

    public static void DeleteLeftover(LeftoverItem item)
    {
        if (File.Exists(item.Path))
            File.Delete(item.Path);
        else if (Directory.Exists(item.Path))
            Directory.Delete(item.Path, true);
    }

    /// <summary>
    /// Size of the whole SDK and of each package folder (keyed by <paramref name="packageLocations"/>),
    /// from a single walk over the SDK instead of one walk per package plus one for the total.
    /// </summary>
    public static SdkSizes MeasureSdk(string sdkPath, IEnumerable<string> packageLocations, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var bytesByLocation = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(sdkPath))
            return new SdkSizes(0, bytesByLocation);

        var root = NormalizeDirectory(Path.GetFullPath(sdkPath));
        var locationByDirectory = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var location in packageLocations)
        {
            if (string.IsNullOrWhiteSpace(location) || bytesByLocation.ContainsKey(location)) continue;

            bytesByLocation[location] = 0;
            locationByDirectory.TryAdd(NormalizeDirectory(Path.GetFullPath(Path.Combine(root, location))), location);
        }

        // Files in one folder share an owner, so each folder is looked up once
        var ownerByDirectory = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        string? FindOwner(string directory)
        {
            if (ownerByDirectory.TryGetValue(directory, out var cached)) return cached;

            string? owner = null;
            for (var dir = directory; dir != null && dir.Length >= root.Length; dir = Path.GetDirectoryName(dir))
            {
                if (locationByDirectory.TryGetValue(dir, out owner)) break;
            }

            ownerByDirectory[directory] = owner;
            return owner;
        }

        var total = 0L;
        try
        {
            foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", AllFilesOptions))
            {
                token.ThrowIfCancellationRequested();
                total += file.Length;
                if (file.DirectoryName != null && FindOwner(NormalizeDirectory(file.DirectoryName)) is { } location)
                    bytesByLocation[location] += file.Length;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A folder changed during the walk: the sizes so far are still useful
        }

        return new SdkSizes(total, bytesByLocation);
    }

    private static readonly EnumerationOptions AllFilesOptions = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint
    };

    private static string NormalizeDirectory(string path) => Path.TrimEndingDirectorySeparator(path);

    public static long GetPathSize(string path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return 0;
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return 0;
            if (File.Exists(path)) return new FileInfo(path).Length;

            long total = 0;
            foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", AllFilesOptions))
            {
                token.ThrowIfCancellationRequested();
                total += file.Length;
            }
            return total;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    public static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;

        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{value:0.#} {units[unit]}");
    }
}
