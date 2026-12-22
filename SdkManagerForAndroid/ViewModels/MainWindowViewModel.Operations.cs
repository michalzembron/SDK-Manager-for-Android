using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SdkManagerForAndroid.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SdkManagerForAndroid.ViewModels;

// SDK operations: one at a time, cancellable, with progress and a visible error on failure
public partial class MainWindowViewModel
{
    private CancellationTokenSource? _operationCts;

    /// <summary>Runs one blocking task at a time, with cancellation and a visible error on failure.</summary>
    private async Task RunOperationAsync(string status, Func<CancellationToken, Task> body)
    {
        if (!CanStartOperation) return;

        using var cts = new CancellationTokenSource();
        _operationCts = cts;
        _acceptRemainingLicenses = false;
        ToastMessage = null;

        ErrorMessage = null;
        OperationTitle = status;
        LoadingStatus = string.Empty;
        ProgressPercent = null;
        IsLoading = true;

        try
        {
            await body(cts.Token);
        }
        catch (OperationCanceledException)
        {
            AppendLog("Operation cancelled.\n");
        }
        catch (Exception ex)
        {
            AppendLog($"Operation failed: {ex}\n");
            ShowError(ex is UnauthorizedAccessException
                ? "The SDK folder can't be written to. Choose a different folder or run as Administrator."
                : ex.Message);
        }
        finally
        {
            FlushLogToUi();
            _operationCts = null;
            IsLoading = false;
        }
    }

    [RelayCommand]
    public void CancelOperation()
    {
        OperationTitle = "Cancelling...";
        _operationCts?.Cancel();
    }

    private SdkToolOptions BuildToolOptions()
    {
        if (ProxyValidationError is { } error) throw new ArgumentException(error);
        return new SdkToolOptions
        {
            Jdk = _jdk,
            Channel = ChannelIndex,
            IncludeObsolete = IncludeObsolete,
            ProxyType = _settings.ProxyType,
            ProxyHost = _settings.ProxyHost,
            ProxyPort = _settings.ProxyPort
        };
    }

    private Task InstallPackagesAsync(IReadOnlyList<string> paths, string? label = null)
    {
        if (paths.Count == 0) return Task.CompletedTask;
        label ??= paths.Count == 1 ? paths[0] : $"{paths.Count} packages";
        return ChangePackagesAsync(SdkOperation.Install, paths, $"Installing {label}...", $"Installed {label}");
    }

    private async Task UninstallPackagesAsync(IReadOnlyList<SdkPackage> packages)
    {
        if (packages.Count == 0) return;
        var paths = packages.Select(p => p.Path).ToList();
        if (SdkManagerService.WouldRemoveLastCliTool(_installedPackages, paths, SdkPath))
        {
            ShowError("Keep at least one set of command-line tools installed so you can still manage this SDK.");
            return;
        }

        var label = packages.Count == 1 ? packages[0].DisplayName : $"{packages.Count} packages";
        var size = packages.Sum(p => p.SizeBytes ?? 0);
        var space = size > 0 ? $" This frees about {SdkCleanupService.FormatSize(size)}." : string.Empty;
        var sdkPath = SdkPath;
        var message = $"This deletes the following packages from {sdkPath}.{space}{Environment.NewLine}{Environment.NewLine}{PreviewPaths(paths)}";
        if (await ConfirmAsync($"Uninstall {label}?", message, "Uninstall") && sdkPath == SdkPath)
            await ChangePackagesAsync(SdkOperation.Uninstall, paths, $"Uninstalling {label}...", $"Uninstalled {label}");
    }

    private static string PreviewPaths(IReadOnlyList<string> paths)
    {
        const int limit = 12;
        var preview = string.Join(Environment.NewLine, paths.Take(limit));
        return paths.Count <= limit ? preview : $"{preview}{Environment.NewLine}...and {paths.Count - limit} more";
    }

    private async Task ChangePackagesAsync(SdkOperation operation, IReadOnlyList<string> paths, string status, string doneMessage,
        SdkPackage? singleUpdate = null)
    {
        var cancelledDuringChange = false;
        await RunOperationAsync(status, async token =>
        {
            AppendLog($"\n=== {status} ===\n");
            var sdkPath = SdkPath;
            IReadOnlyList<SdkPackage> requestedUpdates = operation == SdkOperation.UpdateAll
                ? _updatePackages
                : singleUpdate != null ? [singleUpdate] : _updatePackages
                    .Where(p => paths.Contains(p.Path, StringComparer.OrdinalIgnoreCase)).ToList();
            var updatesTools = requestedUpdates.Any(p => SdkManagerService.IsToolPath(p.Path));
            var result = await _sdkService.RunCommandAsync(
                sdkPath, operation, paths, BuildToolOptions(), AppendLog, AskLicenseAsync, updatesTools, token);

            if (result.Cancelled)
            {
                cancelledDuringChange = true;
                throw new OperationCanceledException(token);
            }
            if (!result.Success && !result.CrashedOnExit)
            {
                ShowError(result.ErrorMessage ?? "The SDK tool failed. See Terminal Logs for details.");
                return;
            }

            if (result.CrashedOnExit)
                AppendLog("[WARN] Android CLI crashed during shutdown. Checking the package list...\n");

            if (sdkPath != SdkPath) return;
            await RefreshPackagesAsync(token);
            if (HasError || sdkPath != SdkPath) return;

            if (!SdkManagerService.PackageChangesApplied(operation, paths, _installedPackages, _updatePackages, requestedUpdates))
            {
                ShowError("The package list does not reflect all requested changes. See Terminal Logs for details.");
                return;
            }

            AppendLog($"[SUCCESS] {doneMessage}\n");
            ShowToast(doneMessage);
        });

        // A cancelled package change may leave a partial install. Never retry a cancelled list request.
        if (cancelledDuringChange && IsValidSdk && !_closed)
            await LoadPackagesAsync();
    }

    private bool IsPackageInstalled(string path) =>
        _installedPackages.Exists(p => p.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

    [ObservableProperty]
    private string _operationTitle = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressValue))]
    [NotifyPropertyChangedFor(nameof(IsProgressIndeterminate))]
    private double? _progressPercent;

    public double ProgressValue => ProgressPercent ?? 0;
    public bool IsProgressIndeterminate => ProgressPercent == null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartOperation))]
    [NotifyPropertyChangedFor(nameof(CanUpdateAll))]
    [NotifyPropertyChangedFor(nameof(ShowInstalledEmpty))]
    [NotifyPropertyChangedFor(nameof(ShowAvailableEmpty))]
    [NotifyPropertyChangedFor(nameof(ShowUpdatesEmpty))]
    [NotifyCanExecuteChangedFor(nameof(LoadPackagesCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallPackageCommand))]
    [NotifyCanExecuteChangedFor(nameof(UninstallPackageCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(UninstallSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(UpdateAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportPackageListCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedCleanupCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteLeftoversCommand))]
    [NotifyCanExecuteChangedFor(nameof(SetupSdkToolsCommand))]
    [NotifyCanExecuteChangedFor(nameof(ReviewLicensesCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoDetectSdkCommand))]
    [NotifyCanExecuteChangedFor(nameof(BrowseSdkFolderCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallUnityToolCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallAllUnityToolsCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConfigureUnityExternalToolsCommand))]
    private bool _isLoading;

    // One SDK operation at a time, but the lists stay readable while it runs
    public bool CanStartOperation => !_closed && !IsLoading && !IsDialogOpen;

    public bool CanUpdateAll => CanStartOperation && _updatePackages.Count > 0;

    [ObservableProperty]
    private string _loadingStatus = string.Empty;
}
