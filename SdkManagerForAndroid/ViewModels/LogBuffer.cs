using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace SdkManagerForAndroid.ViewModels;

/// <summary>What changed in the log since the UI last asked.</summary>
/// <param name="Rebuild">The UI must replace its rows with <paramref name="Lines"/> instead of updating them.</param>
/// <param name="Start">Index of the first line in <paramref name="Lines"/>.</param>
/// <param name="ProgressStatus">Latest progress text from the tool, or null when there was none.</param>
public sealed record LogChanges(bool Rebuild, int Start, List<string> Lines, string? ProgressStatus, double? ProgressPercent);

/// <summary>
/// Collects tool output from any thread. Progress lines replace each other in place, and the log is
/// capped so a long install can't grow it without limit.
/// </summary>
public sealed partial class LogBuffer
{
    public const int MaxLines = 2000;

    // Trimming well below the cap means the UI rebuilds its rows once per few hundred lines
    public const int TrimmedLines = 1500;

    private readonly object _lock = new();
    private readonly List<string> _lines = [];
    private bool _dirty;
    private bool _trimmed;
    private string? _progressStatus;
    private double? _progressPercent;

    [GeneratedRegex(@"(\d{1,3})\s*%")]
    private static partial Regex PercentRegex();

    [GeneratedRegex(@"\d{1,3}\s*%.*")]
    private static partial Regex ProgressTextRegex();

    public void Append(string message)
    {
        if (string.IsNullOrEmpty(message)) return;

        var parts = message.Split(["\r\n", "\r", "\n"], StringSplitOptions.None);
        lock (_lock)
        {
            for (var i = 0; i < parts.Length; i++)
            {
                var part = parts[i].Trim();
                if (part.Length == 0)
                {
                    // Keep one blank line between blocks, but not a trailing one per message
                    if (i < parts.Length - 1 && _lines.Count > 0 && _lines[^1].Length > 0)
                    {
                        _lines.Add(string.Empty);
                        _dirty = true;
                    }
                    continue;
                }

                if (IsProgressIndicator(part))
                {
                    var status = ProgressTextRegex().Match(part) is { Success: true } match ? match.Value.Trim() : part;
                    if (status.Length > 0)
                    {
                        _progressStatus = status;
                        _progressPercent = ParsePercent(part) ?? _progressPercent;
                    }

                    if (_lines.Count > 0 && IsProgressIndicator(_lines[^1]))
                        _lines[^1] = part;
                    else
                        _lines.Add(part);
                }
                else
                {
                    _lines.Add(part);
                }

                _dirty = true;
            }

            if (_lines.Count > MaxLines)
            {
                _lines.RemoveRange(0, _lines.Count - TrimmedLines);
                _trimmed = true;
            }
        }
    }

    /// <summary>
    /// Lines the UI doesn't have yet, given it shows <paramref name="shownCount"/> rows. The last shown
    /// row is included again because progress lines rewrite it. Null when nothing changed.
    /// </summary>
    public LogChanges? TakeChanges(int shownCount)
    {
        lock (_lock)
        {
            if (!_dirty) return null;

            var rebuild = _trimmed || _lines.Count < shownCount;
            var start = rebuild ? 0 : Math.Max(shownCount - 1, 0);
            var changes = new LogChanges(rebuild, start, _lines.GetRange(start, _lines.Count - start), _progressStatus, _progressPercent);

            _dirty = false;
            _trimmed = false;
            _progressStatus = null;
            _progressPercent = null;
            return changes;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _lines.Clear();
            _dirty = false;
            _trimmed = false;
            _progressStatus = null;
            _progressPercent = null;
        }
    }

    public string GetText()
    {
        lock (_lock)
        {
            return string.Join(Environment.NewLine, _lines);
        }
    }

    private static bool IsProgressIndicator(string text) =>
        text.Contains('%') && (text.Contains('[') || text.Contains("ETA:") || text.Contains("B/"));

    private static double? ParsePercent(string text)
    {
        var match = PercentRegex().Match(text);
        return match.Success && double.TryParse(match.Groups[1].Value, out var percent) ? Math.Min(percent, 100) : null;
    }
}
