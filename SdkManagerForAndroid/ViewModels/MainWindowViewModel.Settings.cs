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

public sealed record ThemePalette(string Name, string Accent, string Tint, string Glow)
{
    // Glass presets with the secondary light colors precomputed in OKLCH.
    public static IReadOnlyList<ThemePalette> All { get; } =
    [
        new("Android", "#8BEF99", "#20743D", "#1D5F4E"),
        new("Glass", "#A8E8FF", "#3457A4", "#4F3FA0"),
        new("Teal", "#86BCAE", "#266F62", "#1D5D61"),
        new("Blue", "#90BFFF", "#245DA6", "#4343A2"),
        new("Violet", "#C3ABFA", "#7243AB", "#782D81"),
        new("Amber", "#E8B473", "#985618", "#6A4D13"),
        new("Rose", "#F29AAB", "#AD4058", "#932412"),
        new("Graphite", "#BDC1C7", "#515660", "#51515E"),
        new("Sage", "#B0CC93", "#456829", "#126239"),
        new("Lagoon", "#7BD9E9", "#086B84", "#095787"),
        new("Indigo", "#A4ADFF", "#464BB2", "#5F3999"),
        new("Coral", "#FFA58E", "#AD452B", "#784416"),
        new("Orchid", "#E8A4EE", "#92359A", "#882463"),
        new("Stone", "#D4C8B4", "#71624B", "#585335")
    ];

    public static ThemePalette Resolve(string? name) =>
        All.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? All[0];
}

// Settings tab: SDK folder, Java, repository channel and proxy, saved shortly after each change
public partial class MainWindowViewModel
{
    private CancellationTokenSource? _saveDebounceCts;

    [ObservableProperty]
    private ThemePalette _selectedPalette = ThemePalette.All[0];

    partial void OnSelectedPaletteChanged(ThemePalette value)
    {
        _settings.ThemeColor = value.Name;
        SaveSettingsSoon();
    }

    private void FlushPendingSettings()
    {
        if (_saveDebounceCts == null) return;
        _saveDebounceCts.Cancel();
        _saveDebounceCts.Dispose();
        _saveDebounceCts = null;
        AppSettingsService.SaveSettings(_settings);
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    public Task ReviewLicensesAsync()
    {
        return RunOperationAsync("Reviewing Android SDK licenses...", async token =>
        {
            AppendLog("\n=== Reviewing SDK Licenses ===\n");
            var result = await _sdkService.RunCommandAsync(
                SdkPath, SdkOperation.Licenses, [], BuildToolOptions(), AppendLog, AskLicenseAsync, cancellationToken: token);

            if (result.Cancelled)
                throw new OperationCanceledException(token);

            if (!result.Success)
                ShowError($"License review failed: {result.ErrorMessage}");
        });
    }

    [RelayCommand]
    public async Task OpenSdkFolderAsync()
    {
        if (string.IsNullOrWhiteSpace(SdkPath) || !Directory.Exists(SdkPath))
        {
            ShowError($"Cannot open SDK folder: Directory '{SdkPath}' does not exist.");
            return;
        }

        if (!await _desktop.OpenFolderAsync(SdkPath))
            ShowError($"Could not open SDK folder: {SdkPath}");
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    public async Task BrowseSdkFolderAsync()
    {
        var folder = await _desktop.PickFolderAsync("Select Android SDK Directory");
        if (folder != null && CanStartOperation)
            SdkPath = folder;
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    public async Task AutoDetectSdkAsync()
    {
        AppendLog("\n=== Auto-Detecting Android SDK Path ===\n");
        var originalPath = SdkPath;
        var detected = await Task.Run(AppSettingsService.DetectSdkPath);
        if (!CanStartOperation || originalPath != SdkPath) return;
        if (string.IsNullOrWhiteSpace(detected))
        {
            ShowError("No Android SDK with command-line tools was found on this computer. Choose a folder, or download the tools.");
            return;
        }

        AppendLog($"Android SDK found and configured at: {detected}\n");
        if (detected.Equals(SdkPath, StringComparison.OrdinalIgnoreCase))
        {
            IsValidSdk = true;
            IsSdkWritable = AppSettingsService.IsDirectoryWritable(detected);
            await LoadPackagesAsync();
        }
        else
        {
            SdkPath = detected;
        }
    }

    [ObservableProperty]
    private ObservableCollection<JdkOption> _jdkOptions = [];

    [ObservableProperty]
    private JdkOption? _selectedJdkOption;

    partial void OnSelectedJdkOptionChanged(JdkOption? value)
    {
        if (value == null || value.Path == _settings.JdkPath) return;

        _settings.JdkPath = value.Path;
        SaveSettingsSoon();
        UpdateResolvedJdk();
    }

    private void UpdateResolvedJdk()
    {
        _jdk = JdkService.Resolve(_settings.JdkPath, _jdks);
        OnPropertyChanged(nameof(HasJdk));
        OnPropertyChanged(nameof(JdkStatusText));
    }

    public bool HasJdk => _jdk != null;

    public string JdkStatusText => _jdk == null
        ? "No JDK found. sdkmanager needs Java to run: install a JDK or browse to one."
        : $"Using Java {_jdk.Version} from {_jdk.HomePath}";

    [RelayCommand]
    public async Task BrowseJdkAsync()
    {
        var folder = await _desktop.PickFolderAsync("Select JDK Directory");
        if (folder == null) return;

        var jdk = JdkService.Inspect(folder, "Selected");
        if (jdk == null)
        {
            ShowError($"No JDK found in {folder}: bin\\java.exe is missing.");
            return;
        }

        var option = JdkOptions.FirstOrDefault(o => o.Path.Equals(jdk.HomePath, StringComparison.OrdinalIgnoreCase));
        if (option == null)
        {
            option = new JdkOption(jdk.DisplayName, jdk.HomePath);
            JdkOptions.Add(option);
        }

        SelectedJdkOption = option;
    }

    [ObservableProperty]
    private int _channelIndex;

    partial void OnChannelIndexChanged(int value)
    {
        _settings.Channel = value;
        SaveSettingsSoon();
    }

    [ObservableProperty]
    private bool _includeObsolete;

    partial void OnIncludeObsoleteChanged(bool value)
    {
        _settings.IncludeObsolete = value;
        SaveSettingsSoon();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProxyEnabled))]
    [NotifyPropertyChangedFor(nameof(ProxyValidationError))]
    private int _proxyTypeIndex;

    public bool IsProxyEnabled => ProxyTypeIndex > 0;
    public string? ProxyValidationError => !IsProxyEnabled ? null :
        SdkToolOptions.ProxyError(ProxyHost.Trim(), int.TryParse(ProxyPort, out var port) ? port : 0);

    partial void OnProxyTypeIndexChanged(int value)
    {
        _settings.ProxyType = value switch { 1 => "http", 2 => "socks", _ => "none" };
        SaveSettingsSoon();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProxyValidationError))]
    private string _proxyHost = string.Empty;

    partial void OnProxyHostChanged(string value)
    {
        _settings.ProxyHost = value.Trim();
        SaveSettingsSoon();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProxyValidationError))]
    private string _proxyPort = string.Empty;

    partial void OnProxyPortChanged(string value)
    {
        if (int.TryParse(value, out var port) && port is > 0 and <= 65535)
        {
            _settings.ProxyPort = port;
            SaveSettingsSoon();
        }
    }

    private void SaveSettingsSoon()
    {
        if (_persistSettings && !_closed)
            _ = SaveSettingsAfterDelayAsync(RestartToken(ref _saveDebounceCts));
    }

    private async Task SaveSettingsAfterDelayAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(500, token);
            await Task.Run(() => AppSettingsService.SaveSettings(_settings), token);
            if (!token.IsCancellationRequested)
            {
                _saveDebounceCts?.Dispose();
                _saveDebounceCts = null;
            }
        }
        catch (OperationCanceledException)
        {
            // A newer change will save
        }
    }
}
