using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SdkManagerForAndroid.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SdkManagerForAndroid.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly IDesktopServices _desktop;
    private readonly SdkManagerService _sdkService;
    private readonly UnityCompatService _unityService;
    private readonly AppSettings _settings;
    private readonly bool _persistSettings;

    private CancellationTokenSource? _pathCheckCts;
    private CancellationTokenSource? _toastCts;

    private List<SdkPackage> _installedPackages = [];
    private List<SdkPackage> _availablePackages = [];
    private List<SdkPackage> _updatePackages = [];
    private IReadOnlyList<JdkInfo> _jdks = [];
    private IReadOnlyList<UnityEditorInstall> _editors = [];
    private bool _closed;

    // Resolving reads the JDK's files, so it happens when the choice or the JDK list changes, not per use
    private JdkInfo? _jdk;

    // A view model without user settings stays offline for headless tests.
    public MainWindowViewModel(IDesktopServices desktop, AppSettings? settings = null)
    {
        _desktop = desktop;
        _sdkService = new SdkManagerService(ApproveToolAsync);
        _unityService = new UnityCompatService();
        _settings = settings ?? new AppSettings();
        _selectedPalette = ThemePalette.Resolve(_settings.ThemeColor);
        if (settings == null) return;

        _persistSettings = true;

        _sdkPath = AppSettingsService.GetInitialSdkPath(_settings);
        _isValidSdk = SdkManagerService.FindCliTool(_sdkPath) != null;
        _isSdkWritable = AppSettingsService.IsDirectoryWritable(_sdkPath);

        _channelIndex = Math.Clamp(_settings.Channel, 0, 3);
        _includeObsolete = _settings.IncludeObsolete;
        _proxyTypeIndex = _settings.ProxyType switch { "http" => 1, "socks" => 2, _ => 0 };
        _proxyHost = _settings.ProxyHost;
        _proxyPort = _settings.ProxyPort.ToString();
        _showOnlyInstalledUnity = _settings.ShowOnlyInstalledUnity;
        _availableStableOnly = _settings.AvailableStableOnly;
        _availableHideInstalled = _settings.AvailableHideInstalled;
        _jdk = JdkService.Resolve(_settings.JdkPath, _jdks);

        StartLogTimer();
        _ = InitializeAsync();
    }

    public void Close()
    {
        if (_closed) return;
        _closed = true;
        _logFlushTimer?.Stop();
        _operationCts?.Cancel();
        _confirmChoice?.TrySetResult(false);
        _pathCheckCts?.Cancel();
        _searchDebounceCts?.Cancel();
        _toastCts?.Cancel();
        _storageCts?.Cancel();
        _downloadsCts?.Cancel();
        FlushPendingSettings();
    }

    private async Task InitializeAsync()
    {
        await RefreshEnvironmentAsync();

        // Auto-load if default path is valid
        if (IsValidSdk)
        {
            await LoadPackagesAsync();
        }
    }

    private async Task RefreshEnvironmentAsync()
    {
        (_jdks, _editors) = await Task.Run<(IReadOnlyList<JdkInfo>, IReadOnlyList<UnityEditorInstall>)>(() =>
        {
            var editors = UnityInstallService.FindEditors();
            return (JdkService.FindInstalledJdks(editors), editors);
        });
        UpdateResolvedJdk();

        var options = new List<JdkOption> { new("Automatic", string.Empty) };
        options.AddRange(_jdks.Select(j => new JdkOption(j.DisplayName, j.HomePath)));

        var selected = _settings.JdkPath;
        if (!string.IsNullOrWhiteSpace(selected) && options.All(o => !o.Path.Equals(selected, StringComparison.OrdinalIgnoreCase)))
        {
            var custom = JdkService.Inspect(selected, "Selected");
            options.Add(new JdkOption(custom?.DisplayName ?? $"Not found - {selected}", selected));
        }

        JdkOptions = new ObservableCollection<JdkOption>(options);
        SelectedJdkOption = options.Find(o => o.Path.Equals(selected, StringComparison.OrdinalIgnoreCase)) ?? options[0];
        RefreshUnityCompatibility();
    }

    private void ShowError(string message)
    {
        ErrorMessage = message;
        AppendLog($"[ERROR] {message}\n");
    }

    [RelayCommand]
    public void DismissError() => ErrorMessage = null;

    /// <summary>Cancels the previous debounce or timeout kept in <paramref name="cts"/> and starts a new one.</summary>
    private static CancellationToken RestartToken(ref CancellationTokenSource? cts)
    {
        cts?.Cancel();
        cts?.Dispose();
        cts = new CancellationTokenSource();
        return cts.Token;
    }

    private void ShowToast(string message)
    {
        ToastMessage = message;
        _ = HideToastAsync(RestartToken(ref _toastCts));
    }

    private async Task HideToastAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(4), token);
            ToastMessage = null;
        }
        catch (OperationCanceledException)
        {
            // A newer message took over
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSdkWriteWarning))]
    private string _sdkPath = @"C:\Android";

    partial void OnSdkPathChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            _settings.SdkPath = value;
            SaveSettingsSoon();
        }

        // Never allow actions on the previous SDK while the new path is being checked.
        _approvedTool = null;
        IsValidSdk = false;
        ClearPackages();
        _ = CheckSdkPathAsync(value, RestartToken(ref _pathCheckCts));
    }

    private async Task CheckSdkPathAsync(string path, CancellationToken token)
    {
        try
        {
            await Task.Delay(400, token);

            var (valid, writable) = await Task.Run(() =>
                (SdkManagerService.FindCliTool(path) != null, AppSettingsService.IsDirectoryWritable(path)), token);

            token.ThrowIfCancellationRequested();

            IsValidSdk = valid;
            IsSdkWritable = writable;

            if (valid)
            {
                await LoadPackagesAsync();
            }
        }
        catch (OperationCanceledException)
        {
            // A newer path replaced this one
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSetupScreen))]
    [NotifyPropertyChangedFor(nameof(ShowSdkWriteWarning))]
    private bool _isValidSdk;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSdkWriteWarning))]
    private bool _isSdkWritable;

    public bool ShowSdkWriteWarning => IsValidSdk && !IsSdkWritable;

    public bool ShowSetupScreen => !IsValidSdk && !IsLogsTabActive && !IsSettingsTabActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _errorMessage;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    [ObservableProperty]
    private string? _toastMessage;

    partial void OnToastMessageChanged(string? value) => OnPropertyChanged(nameof(HasToast));

    public bool HasToast => !string.IsNullOrEmpty(ToastMessage);

    [ObservableProperty]
    private string _activeTab = "installed";

    // Tab state for XAML bindings
    public bool IsInstalledTabActive => ActiveTab == "installed";
    public bool IsAvailableTabActive => ActiveTab == "available";
    public bool IsUpdatesTabActive => ActiveTab == "updates";
    public bool IsLogsTabActive => ActiveTab == "logs";
    public bool IsSettingsTabActive => ActiveTab == "settings";
    public bool IsUnityTabActive => ActiveTab == "unity";
    public bool IsStorageTabActive => ActiveTab == "storage";

    partial void OnActiveTabChanging(string value)
    {
        if (_searchDebounceCts == null) return;

        // Finish the old tab's pending filter before typing in another tab can cancel it.
        _searchDebounceCts.Cancel();
        _searchDebounceCts.Dispose();
        _searchDebounceCts = null;
        ApplySearch(ActiveTab);
    }

    partial void OnActiveTabChanged(string value)
    {
        OnPropertyChanged(nameof(IsInstalledTabActive));
        OnPropertyChanged(nameof(IsAvailableTabActive));
        OnPropertyChanged(nameof(IsUpdatesTabActive));
        OnPropertyChanged(nameof(IsLogsTabActive));
        OnPropertyChanged(nameof(IsSettingsTabActive));
        OnPropertyChanged(nameof(IsUnityTabActive));
        OnPropertyChanged(nameof(IsStorageTabActive));
        OnPropertyChanged(nameof(ShowSetupScreen));

        OnPropertyChanged(nameof(SearchText));
    }

    [RelayCommand]
    public void SelectTab(string tab)
    {
        if (!IsDialogOpen) ActiveTab = tab;
    }
}
