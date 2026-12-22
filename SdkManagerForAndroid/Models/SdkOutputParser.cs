using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace SdkManagerForAndroid.Models;

public static partial class SdkOutputParser
{
    private enum Section { None, Installed, Available, Updates }

    // Android CLI colors its rows even when the output is redirected
    [GeneratedRegex(@"\x1B\[[0-9;]*m")]
    private static partial Regex AnsiColorRegex();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex ColumnGapRegex();

    public static bool Parse(
        string rawOutput,
        List<SdkPackage> installed,
        List<SdkPackage> available,
        List<SdkPackage> updates)
    {
        var section = Section.None;
        using var reader = new StringReader(rawOutput);
        while (reader.ReadLine() is { } rawLine)
        {
            var line = (rawLine.Contains('\x1B') ? AnsiColorRegex().Replace(rawLine, string.Empty) : rawLine).Trim();
            if (line.Length == 0) continue;

            if (line.StartsWith("Installed packages:", StringComparison.OrdinalIgnoreCase))
                section = Section.Installed;
            else if (line.StartsWith("Available packages:", StringComparison.OrdinalIgnoreCase))
                section = Section.Available;
            else if (line.StartsWith("Available updates:", StringComparison.OrdinalIgnoreCase))
                section = Section.Updates;
            else if (section != Section.None)
                ParseRow(line, section, installed, available, updates);
        }

        return section != Section.None;
    }

    private static void ParseRow(string line, Section section, List<SdkPackage> installed,
        List<SdkPackage> available, List<SdkPackage> updates)
    {
        // sdkmanager uses pipes and reports the install location. Android CLI uses aligned columns.
        var hasPipes = line.Contains('|');
        var columns = hasPipes ? line.Split('|', StringSplitOptions.TrimEntries) : ColumnGapRegex().Split(line);
        var requiredColumns = hasPipes ? (section == Section.Installed ? 4 : 3) : 2;
        if (columns.Length < requiredColumns || columns[1].Length == 0) return;

        var path = columns[0].Replace('/', ';');
        if (path.Equals("Path", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("ID", StringComparison.OrdinalIgnoreCase) ||
            !PackageListFile.IsPackagePath(path)) return;

        if (section == Section.Updates)
        {
            updates.Add(new SdkPackage
            {
                Path = path,
                InstalledVersion = columns[1],
                AvailableVersion = columns.Length > 2 ? columns[2] : columns[1],
                IsUpdateAvailable = true
            });
            return;
        }

        var isInstalled = section == Section.Installed;
        var location = isInstalled && hasPipes ? columns[3] : path.Replace(';', Path.DirectorySeparatorChar);
        var destination = isInstalled ? installed : available;
        destination.Add(new SdkPackage
        {
            Path = path,
            Version = columns[1],
            Description = columns.Length > 2 ? columns[2] : columns[0],
            Location = isInstalled ? location : string.Empty,
            IsInstalled = isInstalled
        });
    }
}
