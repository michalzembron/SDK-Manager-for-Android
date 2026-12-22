using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SdkManagerForAndroid.Models;

/// <summary>One package path per line, the format sdkmanager accepts through --package_file.</summary>
public static partial class PackageListFile
{
    // Package IDs become command-line arguments. Reject invalid entries before starting an import.
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.\-]*(?:;(?!\.{1,2}(?:;|$))[A-Za-z0-9_.\-]+)*\z")]
    private static partial Regex PackagePathRegex();

    internal static bool IsPackagePath(string path) => PackagePathRegex().IsMatch(path);

    public static void Write(string filePath, IEnumerable<string> packagePaths)
    {
        File.WriteAllLines(filePath, packagePaths.Order(StringComparer.OrdinalIgnoreCase));
    }

    public static List<string> Read(string filePath)
    {
        return Parse(File.ReadLines(filePath));
    }

    public static List<string> Parse(IEnumerable<string> lines)
    {
        var packages = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lineNumber = 0;
        foreach (var line in lines)
        {
            lineNumber++;
            var path = line.Trim();
            if (path.Length == 0 || path.StartsWith('#')) continue;
            if (!IsPackagePath(path))
                throw new FormatException($"Invalid package ID on line {lineNumber}. Use one SDK package ID per line.");
            if (seen.Add(path)) packages.Add(path);
        }
        return packages;
    }
}
