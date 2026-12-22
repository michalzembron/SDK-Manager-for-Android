using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using SdkManagerForAndroid.Models;

namespace SdkManagerForAndroid.ViewModels;

/// <summary>Converts bool IsExpanded to a chevron path string (▼ vs ▶).</summary>
public class BoolToChevronConverter : IValueConverter
{
    public static readonly BoolToChevronConverter Instance = new();

    // Down chevron (expanded), Right chevron (collapsed)
    private const string Down = "M7.41 8.59 12 13.17l4.59-4.58L18 10l-6 6-6-6 1.41-1.41z";
    private const string Right = "M8.59 16.59 13.17 12 8.59 7.41 10 6l6 6-6 6-1.41-1.41z";

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Down : Right;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Maps model states to badge colors, keeping presentation out of the models.</summary>
public sealed class PaletteConverter(Func<object?, string> pickColor) : IValueConverter
{
    // Converters run on the UI thread only, so a plain dictionary is enough
    private static readonly Dictionary<string, IBrush> Brushes = new(StringComparer.OrdinalIgnoreCase);

    public static readonly PaletteConverter UnityTagBackground = new(v => v is true ? "#153438" : "#332515");
    public static readonly PaletteConverter UnityTagBorder = new(v => v is true ? "#32665F" : "#66481F");
    public static readonly PaletteConverter UnityTagForeground = new(v => v is true ? "#80EAC7" : "#FFB74D");

    public static readonly PaletteConverter ReleaseTagBackground = new(v => v switch
    {
        SdkReleaseChannel.Canary => "#2D1833",
        SdkReleaseChannel.ReleaseCandidate => "#162736",
        SdkReleaseChannel.Beta => "#2A2016",
        SdkReleaseChannel.Alpha => "#301B1B",
        SdkReleaseChannel.Preview => "#282315",
        _ => "Transparent"
    });

    public static readonly PaletteConverter ReleaseTagBorder = new(v => v switch
    {
        SdkReleaseChannel.Canary => "#682D78",
        SdkReleaseChannel.ReleaseCandidate => "#285375",
        SdkReleaseChannel.Beta => "#6B4520",
        SdkReleaseChannel.Alpha => "#6E3030",
        SdkReleaseChannel.Preview => "#5E4E26",
        _ => "Transparent"
    });

    public static readonly PaletteConverter ReleaseTagForeground = new(v => v switch
    {
        SdkReleaseChannel.Canary => "#CE93D8",
        SdkReleaseChannel.ReleaseCandidate => "#90CAF9",
        SdkReleaseChannel.Beta => "#FFCC80",
        SdkReleaseChannel.Alpha => "#EF9A9A",
        SdkReleaseChannel.Preview => "#FFE082",
        _ => "#D6DEEE"
    });

    public static readonly PaletteConverter UnityStatus = new(v => v switch
    {
        UnityStatusKind.Ok => "#65DDBC",
        UnityStatusKind.Warning => "#FFB300",
        UnityStatusKind.Error => "#FF819A",
        _ => "#D6DEEE"
    });

    public static readonly PaletteConverter LogLine = new(v => v switch
    {
        LogLineKind.Heading => "#F6F6F8",
        LogLineKind.Success => "#80EAC7",
        LogLineKind.Warning => "#FFB74D",
        LogLineKind.Error => "#EF9A9A",
        _ => "#E1E4E6"
    });

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var color = pickColor(value);
        if (!Brushes.TryGetValue(color, out var brush))
        {
            brush = new ImmutableSolidColorBrush(Color.Parse(color));
            Brushes[color] = brush;
        }

        return brush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
