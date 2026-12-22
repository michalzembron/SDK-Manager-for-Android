using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SdkManagerForAndroid.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SdkManagerForAndroid.ViewModels;

// Storage tab: disk usage, older package versions and leftover temporary files
public partial class MainWindowViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCleanupEntries))]
    private ObservableCollection<CleanupEntry> _cleanupEntries = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLeftovers))]
    private ObservableCollection<LeftoverItem> _leftovers = [];

    [ObservableProperty]
    private ObservableCollection<StorageCategory> _storageCategories = [];

    [ObservableProperty]
    private string _totalSdkSizeText = "—";

    [ObservableProperty]
    private string _reclaimableText = "—";

    public bool HasLeftovers => Leftovers.Count > 0;
    public bool HasCleanupEntries => CleanupEntries.Count > 0;
    public bool HasSelectedCleanup => CleanupEntries.Any(e => e.IsSelected);
    public string SelectAllCleanupText => CleanupEntries.All(e => e.IsSelected) ? "Clear Selection" : "Select All";

    private CancellationTokenSource? _storageCts;
    private CancellationTokenSource? _downloadsCts;

    private Task LoadPackageSizesAsync() => Task.WhenAll(
        MeasureStorageAsync(RestartToken(ref _storageCts)),
        LoadDownloadSizesAsync(RestartToken(ref _downloadsCts)));

    private async Task MeasureStorageAsync(CancellationToken token)
    {
        var sdkPath = SdkPath;
        var installed = _installedPackages;
        try
        {
            var (sizes, leftovers) = await Task.Run(() =>
            {
                var measured = SdkCleanupService.MeasureSdk(sdkPath, installed.Select(p => p.Location), token);
                return (measured, SdkCleanupService.FindLeftovers(sdkPath, token));
            }, token);
            token.ThrowIfCancellationRequested();

            // Apply one consistent snapshot to the rows on the UI thread.
            foreach (var package in installed)
            {
                if (sizes.BytesByLocation.TryGetValue(package.Location, out var bytes))
                    package.SizeBytes = bytes;
            }

            TotalSdkSizeText = SdkCleanupService.FormatSize(sizes.TotalBytes);
            StorageCategories = BuildStorageCategories(installed);
            Leftovers = new ObservableCollection<LeftoverItem>(leftovers);
            foreach (var entry in CleanupEntries)
                entry.RefreshSize();
            UpdateReclaimableText();
            RefreshEntrySizes(InstalledEntries);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The SDK changed or the window closed.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            AppendLog($"[WARN] Could not measure the SDK folder: {ex.Message}\n");
        }
    }

    private async Task LoadDownloadSizesAsync(CancellationToken token)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var archives = await SdkCatalogService.LoadArchivesAsync(BuildToolOptions(), timeout.Token);
            token.ThrowIfCancellationRequested();

            foreach (var package in _availablePackages)
            {
                if (archives.TryGetValue(package.Path, out var archive))
                    package.SizeBytes = archive.SizeBytes;
            }

            RefreshEntrySizes(AvailableEntries);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Xml.XmlException or FormatException or OverflowException or ArgumentException)
        {
            if (!token.IsCancellationRequested)
                AppendLog($"[WARN] Could not read download sizes: {ex.Message}\n");
        }
    }

    private static ObservableCollection<StorageCategory> BuildStorageCategories(IEnumerable<SdkPackage> installed)
    {
        var groups = installed
            .GroupBy(p => p.Category)
            .Select(g => (Name: g.Key, Size: g.Sum(p => p.SizeBytes ?? 0)))
            .Where(g => g.Size > 0)
            .OrderByDescending(g => g.Size)
            .ToList();

        var largest = groups.Count > 0 ? groups[0].Size : 1;
        return new ObservableCollection<StorageCategory>(
            groups.Select(g => new StorageCategory(g.Name, SdkCleanupService.FormatSize(g.Size), 100.0 * g.Size / largest)));
    }

    private static void RefreshEntrySizes(IEnumerable<PackageListEntry> entries)
    {
        foreach (var header in entries.OfType<PackageHeaderEntry>())
            foreach (var child in header.Children)
                child.RefreshSize();
    }

    [RelayCommand]
    public void SelectAllCleanup()
    {
        var select = !CleanupEntries.All(e => e.IsSelected);
        foreach (var entry in CleanupEntries)
            entry.IsSelected = select;
    }

    private void RefreshCleanupCandidates()
    {
        var protectedPaths = _unityService.GetProtectedPackagePaths(_editors, _installedPackages);

        var activeTool = SdkManagerService.FindCliTool(SdkPath);
        var activeToolDir = activeTool == null ? null : Path.GetDirectoryName(Path.GetDirectoryName(activeTool.ExecutablePath));
        if (activeToolDir != null)
            protectedPaths.Add($"cmdline-tools;{Path.GetFileName(activeToolDir)}");

        var selected = CleanupEntries.Where(e => e.IsSelected).Select(e => e.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);

        CleanupEntries = new ObservableCollection<CleanupEntry>(
            SdkCleanupService.FindCandidates(_installedPackages, protectedPaths)
                .Select(c => new CleanupEntry(c, UpdateReclaimableText) { IsSelected = selected.Contains(c.Package.Path) }));

        UpdateReclaimableText();
    }

    private void UpdateReclaimableText()
    {
        var total = CleanupEntries.Sum(e => e.SizeBytes) + Leftovers.Sum(l => l.SizeBytes);
        ReclaimableText = SdkCleanupService.FormatSize(total);
        OnPropertyChanged(nameof(HasSelectedCleanup));
        OnPropertyChanged(nameof(SelectAllCleanupText));
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    public Task RemoveSelectedCleanupAsync() =>
        UninstallPackagesAsync(CleanupEntries.Where(e => e.IsSelected).Select(e => e.Candidate.Package).ToList());

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    public async Task DeleteLeftoversAsync()
    {
        var items = Leftovers.ToList();
        if (items.Count == 0) return;

        var size = SdkCleanupService.FormatSize(items.Sum(i => i.SizeBytes));
        var list = string.Join(Environment.NewLine, items.Select(i => i.Path));
        if (!await ConfirmAsync("Delete temporary files?", $"{list}{Environment.NewLine}{Environment.NewLine}This frees about {size}.", "Delete"))
            return;

        await RunOperationAsync("Deleting temporary files...", async token =>
        {
            _storageCts?.Cancel();
            try
            {
                await Task.Run(() =>
                {
                    foreach (var item in items)
                    {
                        token.ThrowIfCancellationRequested();
                        SdkCleanupService.DeleteLeftover(item);
                        AppendLog($"Deleted {item.Path}\n");
                    }
                }, token);
            }
            finally
            {
                // A failed or cancelled batch may already have removed some files.
                if (!_closed) _ = MeasureStorageAsync(RestartToken(ref _storageCts));
            }
            ShowToast($"Freed about {size}");
        });
    }
}
