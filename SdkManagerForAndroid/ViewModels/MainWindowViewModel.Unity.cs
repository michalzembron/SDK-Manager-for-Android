using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SdkManagerForAndroid.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SdkManagerForAndroid.ViewModels;

// Unity tab: required SDK packages per Unity version and the editor's External Tools paths
public partial class MainWindowViewModel
{
    private const string UnityDocsUrl =
        "https://docs.unity.com/en-us/engine/6000.7/manual/platform-specific/android/getting-started/sdksetup/supported-dependency-versions";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleUnityStatuses))]
    private List<UnityVersionStatus> _unityVersionStatuses = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleUnityStatuses))]
    private bool _showOnlyInstalledUnity = true;

    partial void OnShowOnlyInstalledUnityChanged(bool value)
    {
        _settings.ShowOnlyInstalledUnity = value;
        SaveSettingsSoon();
    }

    public bool HasDetectedEditors => _editors.Count > 0;

    public IEnumerable<UnityVersionStatus> VisibleUnityStatuses =>
        ShowOnlyInstalledUnity && UnityVersionStatuses.Exists(s => s.HasInstalledEditors)
            ? UnityVersionStatuses.Where(s => s.HasInstalledEditors)
            : UnityVersionStatuses;

    private void RefreshUnityCompatibility()
    {
        var statuses = _unityService.CheckCompatibility(_installedPackages, _jdks, _editors);
        foreach (var status in statuses)
            status.IsActive = UnityEditorToolsService.IsActive(SdkPath, status.NdkVersion, status.NdkPrefKey);

        UnityVersionStatuses = statuses;
        OnPropertyChanged(nameof(HasDetectedEditors));
    }

    [RelayCommand]
    public async Task OpenUnityDocsAsync()
    {
        if (!await _desktop.OpenUrlAsync(UnityDocsUrl))
            ShowError($"Could not open the browser. The page is at {UnityDocsUrl}");
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    public Task InstallUnityToolAsync(UnityToolStatus? tool)
    {
        if (tool == null || string.IsNullOrWhiteSpace(tool.PackagePath)) return Task.CompletedTask;

        return InstallPackagesAsync([tool.PackagePath], $"{tool.ToolName} ({tool.RequiredVersion})");
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    public Task InstallAllUnityToolsAsync(UnityVersionStatus? versionStatus)
    {
        if (versionStatus == null) return Task.CompletedTask;
        var paths = versionStatus.MissingTools.Select(t => t.PackagePath).ToList();
        return InstallPackagesAsync(paths, $"packages for {versionStatus.UnityVersion}");
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    public async Task ConfigureUnityExternalToolsAsync(UnityVersionStatus? versionStatus)
    {
        if (versionStatus == null) return;

        if (!IsValidSdk)
        {
            ShowError("Invalid Android SDK path. Check it in Settings.");
            return;
        }

        var runningWarning = UnityInstallService.IsEditorRunning()
            ? $"{Environment.NewLine}{Environment.NewLine}Unity is running. Close it first: the Editor rewrites its preferences when it exits."
            : string.Empty;

        var message = $"Unity will use:{Environment.NewLine}{SdkPath}{Environment.NewLine}NDK {versionStatus.NdkVersion}{Environment.NewLine}{Environment.NewLine}" +
                      $"This changes Unity's Preferences for every project and your user variables ANDROID_HOME, ANDROID_SDK_ROOT, ANDROID_NDK_ROOT and ANDROID_NDK_HOME.{runningWarning}";

        if (!await ConfirmAsync($"Set active for {versionStatus.UnityVersion}?", message, "Set Active", isDangerous: false))
            return;

        await RunOperationAsync("Configuring Unity...", async _ =>
        {
            AppendLog($"\n=== Setting Active External Tools Paths for {versionStatus.UnityVersion} ===\n");
            var sdkPath = SdkPath;
            var (success, output) = await Task.Run(() =>
                UnityEditorToolsService.ConfigureUnityExternalTools(sdkPath, versionStatus.NdkVersion, versionStatus.NdkPrefKey));

            AppendLog(output);
            if (success)
            {
                AppendLog($"[SUCCESS] Unity External Tools paths set for {versionStatus.UnityVersion}. Restart Unity to apply them.\n");
                ShowToast($"{versionStatus.UnityVersion} is active. Restart Unity to apply it");
                RefreshUnityCompatibility();
            }
            else
            {
                ShowError(output.Trim());
            }
        });
    }

    [RelayCommand]
    public async Task CopyUnityPathsAsync(UnityVersionStatus? version)
    {
        if (version == null) return;
        try
        {
            var text = UnityEditorToolsService.GetFormattedPathsForClipboard(SdkPath, version.NdkVersion);
            await _desktop.SetClipboardTextAsync(text);
            ShowToast($"SDK and NDK paths for {version.UnityVersion} copied to clipboard");
        }
        catch (Exception ex)
        {
            ShowError($"Could not copy to clipboard: {ex.Message}");
        }
    }
}
