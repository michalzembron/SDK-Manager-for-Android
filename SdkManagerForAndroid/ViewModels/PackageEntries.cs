using System;
using System.Collections.Generic;
using System.Windows.Input;
using SdkManagerForAndroid.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SdkManagerForAndroid.ViewModels;

public enum PackageRowKind
{
    Installed,
    Available,
    Update
}

/// <summary>One row of a virtualized package list: a category header or a package.</summary>
public abstract class PackageListEntry : ObservableObject;

public sealed class PackageHeaderEntry : PackageListEntry
{
    private bool _isExpanded;

    public string Name { get; }
    public IReadOnlyList<PackageEntry> Children { get; }
    public string Title => $"{Name} ({Children.Count})";

    public bool IsExpanded
    {
        get => _isExpanded;
        private set => SetProperty(ref _isExpanded, value);
    }

    public IRelayCommand ToggleExpandCommand { get; }

    public PackageHeaderEntry(string name, IReadOnlyList<PackageEntry> children, bool isExpanded, Action<PackageHeaderEntry> onExpandedChanged)
    {
        Name = name;
        Children = children;
        _isExpanded = isExpanded;
        ToggleExpandCommand = new RelayCommand(() =>
        {
            IsExpanded = !IsExpanded;
            onExpandedChanged(this);
        });
    }
}

public sealed class PackageEntry : PackageListEntry
{
    private readonly Action<PackageEntry>? _onSelectionChanged;
    private bool _isSelected;

    public SdkPackage Package { get; }
    public PackageRowKind Kind { get; }
    public ICommand? ActionCommand { get; }

    public bool IsUpdateRow => Kind == PackageRowKind.Update;
    public bool ShowUninstall => Kind == PackageRowKind.Installed;
    public bool ShowInstall => Kind == PackageRowKind.Available && !Package.IsInstalled;
    public bool ShowInstalledBadge => Kind == PackageRowKind.Available && Package.IsInstalled;
    public bool HasSelectionColumn => _onSelectionChanged != null;
    public bool CanSelect => HasSelectionColumn && !ShowInstalledBadge;

    public bool HasSize => Package.SizeBytes is > 0;
    public string SizeText => HasSize ? SdkCleanupService.FormatSize(Package.SizeBytes!.Value) : string.Empty;
    public string SizeLabel => Kind == PackageRowKind.Installed ? "On disk" : "Download";

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
                _onSelectionChanged?.Invoke(this);
        }
    }

    public PackageEntry(SdkPackage package, PackageRowKind kind, ICommand? actionCommand, bool isSelected, Action<PackageEntry>? onSelectionChanged)
    {
        Package = package;
        Kind = kind;
        ActionCommand = actionCommand;
        _isSelected = isSelected;
        _onSelectionChanged = onSelectionChanged;
    }

    public void RefreshSize()
    {
        OnPropertyChanged(nameof(HasSize));
        OnPropertyChanged(nameof(SizeText));
    }
}

public sealed partial class CleanupEntry : ObservableObject
{
    private readonly Action _onSelectionChanged;

    public CleanupCandidate Candidate { get; }
    public string DisplayName => Candidate.Package.DisplayName;
    public string Path => Candidate.Package.Path;
    public string Reason => Candidate.Reason;
    public long SizeBytes => Candidate.Package.SizeBytes ?? 0;
    public string SizeText => SizeBytes > 0 ? SdkCleanupService.FormatSize(SizeBytes) : "—";

    [ObservableProperty]
    private bool _isSelected;

    public CleanupEntry(CleanupCandidate candidate, Action onSelectionChanged)
    {
        Candidate = candidate;
        _onSelectionChanged = onSelectionChanged;
    }

    partial void OnIsSelectedChanged(bool value) => _onSelectionChanged();

    public void RefreshSize()
    {
        OnPropertyChanged(nameof(SizeBytes));
        OnPropertyChanged(nameof(SizeText));
    }
}

public sealed record JdkOption(string Label, string Path);

public sealed record StorageCategory(string Name, string SizeText, double Percent);

public enum LogLineKind
{
    Normal,
    Heading,
    Success,
    Warning,
    Error
}

public sealed record LogLine(string Text, LogLineKind Kind)
{
    public static LogLine From(string text)
    {
        if (text.StartsWith("[ERROR]", StringComparison.Ordinal) || text.StartsWith("Error:", StringComparison.OrdinalIgnoreCase))
            return new LogLine(text, LogLineKind.Error);
        if (text.StartsWith("[WARN]", StringComparison.Ordinal) || text.StartsWith("Warning:", StringComparison.OrdinalIgnoreCase))
            return new LogLine(text, LogLineKind.Warning);
        if (text.StartsWith("===", StringComparison.Ordinal))
            return new LogLine(text, LogLineKind.Heading);
        if (text.StartsWith("[SUCCESS]", StringComparison.Ordinal) || text.Contains("successfully", StringComparison.OrdinalIgnoreCase))
            return new LogLine(text, LogLineKind.Success);

        return new LogLine(text, LogLineKind.Normal);
    }
}
