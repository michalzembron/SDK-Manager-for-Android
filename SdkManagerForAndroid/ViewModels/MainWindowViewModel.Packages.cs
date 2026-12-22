using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SdkManagerForAndroid.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SdkManagerForAndroid.ViewModels;

// Installed, Available and Updates lists: loading, search, selection, install and uninstall
public partial class MainWindowViewModel
{
    private CancellationTokenSource? _searchDebounceCts;
    private bool _hasPackageList;

    private readonly Dictionary<string, string> _searchByTab = new(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> _selectedInstalled = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _selectedAvailable = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, bool> _categoryExpandedState = new(StringComparer.OrdinalIgnoreCase);

    public string SearchText
    {
        get => _searchByTab.GetValueOrDefault(ActiveTab, string.Empty);
        set
        {
            if (value == SearchText) return;
            _searchByTab[ActiveTab] = value;
            OnPropertyChanged();
            _ = DebounceSearchAsync(ActiveTab, RestartToken(ref _searchDebounceCts));
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInstalledEmpty))]
    [NotifyPropertyChangedFor(nameof(InstalledEmptyText))]
    private ObservableCollection<PackageListEntry> _installedEntries = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAvailableEmpty))]
    [NotifyPropertyChangedFor(nameof(AvailableEmptyText))]
    private ObservableCollection<PackageListEntry> _availableEntries = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUpdatesEmpty))]
    [NotifyPropertyChangedFor(nameof(UpdatesEmptyText))]
    private ObservableCollection<PackageListEntry> _updateEntries = [];

    private async Task DebounceSearchAsync(string tab, CancellationToken token)
    {
        try
        {
            await Task.Delay(200, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (token.IsCancellationRequested) return;
        _searchDebounceCts?.Dispose();
        _searchDebounceCts = null;
        ApplySearch(tab);
    }

    private void ApplySearch(string tab)
    {
        switch (tab)
        {
            case "installed": RebuildInstalledList(); break;
            case "available": RebuildAvailableList(); break;
            case "updates": RebuildUpdatesList(); break;
        }
    }

    public int SelectedInstalledCount => _selectedInstalled.Count;
    public int SelectedAvailableCount => _selectedAvailable.Count;
    public bool HasSelectedInstalled => SelectedInstalledCount > 0;
    public bool HasSelectedAvailable => SelectedAvailableCount > 0;
    public string UninstallSelectedText => $"Uninstall Selected ({SelectedInstalledCount})";
    public string InstallSelectedText => $"Install Selected ({SelectedAvailableCount})";

    private void NotifySelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedInstalledCount));
        OnPropertyChanged(nameof(SelectedAvailableCount));
        OnPropertyChanged(nameof(HasSelectedInstalled));
        OnPropertyChanged(nameof(HasSelectedAvailable));
        OnPropertyChanged(nameof(UninstallSelectedText));
        OnPropertyChanged(nameof(InstallSelectedText));
    }

    private void RebuildPackageLists()
    {
        RebuildInstalledList();
        RebuildAvailableList();
        RebuildUpdatesList();
    }

    private void RebuildInstalledList()
    {
        InstalledEntries = BuildGroupedEntries(FilterPackages(_installedPackages, "installed"), PackageRowKind.Installed, UninstallPackageCommand, _selectedInstalled);
    }

    private void RebuildAvailableList()
    {
        AvailableEntries = BuildGroupedEntries(FilterAvailablePackages(), PackageRowKind.Available, InstallPackageCommand, _selectedAvailable);
    }

    private void RebuildUpdatesList()
    {
        UpdateEntries = new ObservableCollection<PackageListEntry>(
            FilterPackages(_updatePackages, "updates").Select(p => new PackageEntry(p, PackageRowKind.Update, InstallPackageCommand, false, null)));

        OnPropertyChanged(nameof(UpdatesCount));
        OnPropertyChanged(nameof(HasUpdates));
        OnPropertyChanged(nameof(CanUpdateAll));
        UpdateAllCommand.NotifyCanExecuteChanged();
    }

    private IEnumerable<SdkPackage> FilterAvailablePackages()
    {
        var packages = FilterPackages(_availablePackages, "available");

        if (AvailableStableOnly)
            packages = packages.Where(p => p.ReleaseChannel == SdkReleaseChannel.Stable);
        if (AvailableHideInstalled)
            packages = packages.Where(p => !p.IsInstalled);

        return packages;
    }

    public int UpdatesCount => _updatePackages.Count;
    public bool HasUpdates => UpdatesCount > 0;

    public bool ShowInstalledEmpty => !IsLoading && InstalledEntries.Count == 0;
    public bool ShowAvailableEmpty => !IsLoading && AvailableEntries.Count == 0;
    public bool ShowUpdatesEmpty => !IsLoading && UpdateEntries.Count == 0;

    public string InstalledEmptyText => HasSearch("installed") ? "No installed packages match your search." : "No packages are installed yet.";
    public string AvailableEmptyText => _availablePackages.Count > 0 ? "No packages match your search and filters." : "No package list yet. Reload packages to fetch it.";
    public string UpdatesEmptyText => !_hasPackageList ? "Reload packages to check for updates." :
        HasSearch("updates") ? "No updates match your search." : "Everything is up to date.";

    private bool HasSearch(string tab) => !string.IsNullOrWhiteSpace(_searchByTab.GetValueOrDefault(tab));

    [ObservableProperty]
    private bool _availableStableOnly = true;

    partial void OnAvailableStableOnlyChanged(bool value)
    {
        _settings.AvailableStableOnly = value;
        SaveSettingsSoon();
        RebuildAvailableList();
    }

    [ObservableProperty]
    private bool _availableHideInstalled;

    partial void OnAvailableHideInstalledChanged(bool value)
    {
        _settings.AvailableHideInstalled = value;
        SaveSettingsSoon();
        RebuildAvailableList();
    }

    /// <summary>Groups packages by category. <paramref name="packages"/> must already be in display order.</summary>
    private ObservableCollection<PackageListEntry> BuildGroupedEntries(
        IEnumerable<SdkPackage> packages,
        PackageRowKind kind,
        IRelayCommand action,
        HashSet<string> selection)
    {
        var entries = new ObservableCollection<PackageListEntry>();

        void OnSelectionChanged(PackageEntry entry)
        {
            if (entry.IsSelected)
                selection.Add(entry.Package.Path);
            else
                selection.Remove(entry.Package.Path);
            NotifySelectionChanged();
        }

        var groups = packages.GroupBy(p => p.CategoryIndex).OrderBy(g => g.Key);
        foreach (var group in groups)
        {
            var children = group
                .Select(p => new PackageEntry(p, kind, action, selection.Contains(p.Path), OnSelectionChanged))
                .ToList();

            var name = children[0].Package.Category;
            var isExpanded = IsGroupExpanded(name, kind, group.Key == 0);
            var header = new PackageHeaderEntry(name, children, isExpanded, h => ToggleGroup(h, kind, entries));

            entries.Add(header);
            if (isExpanded)
            {
                foreach (var child in children)
                    entries.Add(child);
            }
        }

        return entries;
    }

    private bool IsGroupExpanded(string category, PackageRowKind kind, bool isPlatform)
    {
        // A search result must never hide inside a collapsed group
        if (HasSearch(kind == PackageRowKind.Available ? "available" : "installed")) return true;

        if (_categoryExpandedState.TryGetValue($"{kind}:{category}", out var state)) return state;

        // The available list is long, so it opens with only the most used group
        return kind != PackageRowKind.Available || isPlatform;
    }

    // Edits the list in place so the scroll position stays put
    private void ToggleGroup(PackageHeaderEntry header, PackageRowKind kind, ObservableCollection<PackageListEntry> entries)
    {
        _categoryExpandedState[$"{kind}:{header.Name}"] = header.IsExpanded;

        var index = entries.IndexOf(header);
        if (index < 0) return;

        if (header.IsExpanded)
        {
            for (var i = 0; i < header.Children.Count; i++)
                entries.Insert(index + 1 + i, header.Children[i]);
        }
        else
        {
            for (var i = 0; i < header.Children.Count; i++)
                entries.RemoveAt(index + 1);
        }
    }

    private IEnumerable<SdkPackage> FilterPackages(IEnumerable<SdkPackage> packages, string tab)
    {
        if (!HasSearch(tab))
            return packages;

        var query = _searchByTab[tab].Trim();
        return packages.Where(p => PackageMatchesSearch(p, query));
    }

    private static bool PackageMatchesSearch(SdkPackage package, string query)
    {
        return package.Path.Contains(query, StringComparison.OrdinalIgnoreCase)
               || package.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
               || package.Version.Contains(query, StringComparison.OrdinalIgnoreCase)
               || package.InstalledVersion.Contains(query, StringComparison.OrdinalIgnoreCase)
               || package.AvailableVersion.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void ClearPackages()
    {
        _storageCts?.Cancel();
        _downloadsCts?.Cancel();
        _hasPackageList = false;
        _installedPackages = [];
        _availablePackages = [];
        _updatePackages = [];
        _selectedInstalled.Clear();
        _selectedAvailable.Clear();
        NotifySelectionChanged();
        RebuildPackageLists();
        RefreshUnityCompatibility();
        CleanupEntries = [];
        Leftovers = [];
        StorageCategories = [];
        TotalSdkSizeText = "—";
        UpdateReclaimableText();
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    public Task LoadPackagesAsync() =>
        RunOperationAsync("Loading SDK packages...", RefreshPackagesAsync);

    private async Task RefreshPackagesAsync(CancellationToken token)
    {
        if (!IsValidSdk)
        {
            ShowError("Invalid Android SDK path. Check it in Settings.");
            return;
        }

        OperationTitle = "Loading SDK packages...";
        LoadingStatus = string.Empty;
        ProgressPercent = null;
        AppendLog("\n=== Loading Package List ===\n");

        var sdkPath = SdkPath;
        var result = await _sdkService.LoadPackagesAsync(sdkPath, BuildToolOptions(), AppendLog, token);
        token.ThrowIfCancellationRequested();
        if (sdkPath != SdkPath) return;
        if (result.ErrorMessage != null)
        {
            ShowError(result.ErrorMessage);
            return;
        }

        _hasPackageList = true;
        _installedPackages = SdkVersionComparer.SortForDisplay(result.Installed);
        _availablePackages = SdkVersionComparer.SortForDisplay(result.Available);
        _updatePackages = result.Updates;

        _selectedInstalled.IntersectWith(_installedPackages.Select(p => p.Path));
        _selectedAvailable.IntersectWith(_availablePackages.Where(p => !p.IsInstalled).Select(p => p.Path));
        NotifySelectionChanged();

        RebuildPackageLists();
        RefreshUnityCompatibility();
        RefreshCleanupCandidates();

        AppendLog("Package list loaded successfully.\n");
        _ = LoadPackageSizesAsync();
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    public Task InstallPackageAsync(SdkPackage? package) =>
        package switch
        {
            null => Task.CompletedTask,
            { IsUpdateAvailable: true } => ChangePackagesAsync(SdkOperation.Install, [package.Path],
                $"Updating {package.DisplayName}...", $"Updated {package.DisplayName}", package),
            _ => InstallPackagesAsync([package.Path], package.DisplayName)
        };

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    public Task UninstallPackageAsync(SdkPackage? package) =>
        package == null ? Task.CompletedTask : UninstallPackagesAsync([package]);

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    public Task InstallSelectedAsync() => InstallPackagesAsync(_selectedAvailable.ToList());

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    public Task UninstallSelectedAsync() =>
        UninstallPackagesAsync(_installedPackages.Where(p => _selectedInstalled.Contains(p.Path)).ToList());

    [RelayCommand(CanExecute = nameof(CanUpdateAll))]
    public Task UpdateAllAsync() =>
        ChangePackagesAsync(SdkOperation.UpdateAll, [], "Updating packages...", "All packages are up to date");

    [RelayCommand]
    public async Task ExportPackageListAsync()
    {
        try
        {
            var file = await _desktop.PickSaveFileAsync("Export installed packages", "android-sdk-packages.txt");
            if (file == null) return;

            PackageListFile.Write(file, _installedPackages.Select(p => p.Path));
            ShowToast($"Exported {_installedPackages.Count} packages");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError($"Could not export the package list: {ex.Message}");
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    public async Task ImportPackageListAsync()
    {
        try
        {
            var file = await _desktop.PickOpenFileAsync("Import package list");
            if (file == null) return;

            var packages = PackageListFile.Read(file);
            if (packages.Count == 0)
            {
                ShowError("No valid package IDs found. Use one SDK package ID per line.");
                return;
            }
            var missing = packages.Where(p => !IsPackageInstalled(p)).ToList();
            if (missing.Count == 0)
            {
                ShowToast("Every package in the list is already installed");
                return;
            }

            if (await ConfirmAsync($"Install {missing.Count} packages?", PreviewPaths(missing), "Install", isDangerous: false))
                await InstallPackagesAsync(missing);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            ShowError($"Could not read the package list: {ex.Message}");
        }
    }
}
