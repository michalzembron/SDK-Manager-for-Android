using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using SdkManagerForAndroid.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SdkManagerForAndroid.ViewModels;

// License and confirmation dialogs, awaited by the operations that open them
public partial class MainWindowViewModel
{
    private enum LicenseChoice
    {
        Decline,
        Accept,
        AcceptAll
    }

    private TaskCompletionSource<LicenseChoice>? _licenseChoice;
    private TaskCompletionSource<bool>? _confirmChoice;
    private bool _acceptRemainingLicenses;
    private (string Path, string Hash)? _approvedTool;

    private async Task ApproveToolAsync(AndroidCliTool tool, CancellationToken token)
    {
        var path = Path.GetFullPath(tool.ExecutablePath);
        var sdk = SdkPath;
        using var file = File.OpenRead(path);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(file, token));
        token.ThrowIfCancellationRequested();
        if (_closed || sdk != SdkPath) throw new OperationCanceledException(token);
        if (_approvedTool == (path, hash)) return;

        var message = $"This program will run with your Windows account permissions:\n\n{path}\n\n" +
                      "Continue only if you trust the SDK folder and everyone who can change its files. " +
                      "This approval lasts until you close the app or change tools.";
        if (!await ConfirmAsync("Run this SDK tool?", message, "Trust and Run", token: token))
        {
            if (!_closed) ShowError("SDK tool blocked. Choose a trusted SDK in Settings or reload packages to try again.");
            throw new OperationCanceledException(token);
        }

        token.ThrowIfCancellationRequested();
        if (_closed || sdk != SdkPath) throw new OperationCanceledException(token);
        _approvedTool = (path, hash);
    }

    /// <summary>Esc closes whatever dialog is open with its safe answer.</summary>
    public void HandleEscape()
    {
        if (IsLicenseDialogVisible)
            DeclineLicense();
        else if (IsConfirmDialogVisible)
            ConfirmNo();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDialogOpen))]
    [NotifyPropertyChangedFor(nameof(IsMainUiEnabled))]
    private bool _isLicenseDialogVisible;

    public bool IsDialogOpen => IsLicenseDialogVisible || IsConfirmDialogVisible;

    // Keeps keyboard focus inside an open dialog
    public bool IsMainUiEnabled => !IsDialogOpen;

    [ObservableProperty]
    private string _licenseDialogText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDialogOpen))]
    [NotifyPropertyChangedFor(nameof(IsMainUiEnabled))]
    private bool _isConfirmDialogVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfirmSafe))]
    private bool _isConfirmDangerous;

    public bool IsConfirmSafe => !IsConfirmDangerous;

    [ObservableProperty]
    private string _confirmTitle = string.Empty;

    [ObservableProperty]
    private string _confirmMessage = string.Empty;

    [ObservableProperty]
    private string _confirmActionText = string.Empty;

    private Task<bool> AskLicenseAsync(ToolPrompt prompt, CancellationToken token)
    {
        return Dispatcher.UIThread.InvokeAsync(async () =>
        {
            token.ThrowIfCancellationRequested();
            if (!SdkManagerService.IsLicensePrompt(prompt))
                return await ConfirmAsync("SDK tool confirmation", $"{prompt.Question}\n\n{prompt.Context}".Trim(), "Yes", token: token);

            if (_acceptRemainingLicenses) return true;

            _licenseChoice = new TaskCompletionSource<LicenseChoice>();
            LicenseDialogText = $"{SdkManagerService.ExtractLicenseText(prompt.Context)}\n\n{prompt.Question}";
            IsLicenseDialogVisible = true;

            await using var cancel = token.Register(() => _licenseChoice?.TrySetCanceled());
            try
            {
                var choice = await _licenseChoice.Task;
                _acceptRemainingLicenses = choice == LicenseChoice.AcceptAll;
                return choice != LicenseChoice.Decline;
            }
            finally
            {
                IsLicenseDialogVisible = false;
                _licenseChoice = null;
            }
        });
    }

    [RelayCommand]
    public void AcceptLicense() => _licenseChoice?.TrySetResult(LicenseChoice.Accept);

    [RelayCommand]
    public void AcceptRemainingLicenses() => _licenseChoice?.TrySetResult(LicenseChoice.AcceptAll);

    [RelayCommand]
    public void DeclineLicense() => _licenseChoice?.TrySetResult(LicenseChoice.Decline);

    private async Task<bool> ConfirmAsync(string title, string message, string actionText, bool isDangerous = true,
        CancellationToken token = default)
    {
        if (_closed || IsDialogOpen) return false;
        IsConfirmDangerous = isDangerous;
        ConfirmTitle = title;
        ConfirmMessage = message;
        ConfirmActionText = actionText;
        var choice = _confirmChoice = new TaskCompletionSource<bool>();
        IsConfirmDialogVisible = true;
        using var cancel = token.Register(() => choice.TrySetCanceled(token));

        try
        {
            return await choice.Task;
        }
        finally
        {
            IsConfirmDialogVisible = false;
            _confirmChoice = null;
        }
    }

    [RelayCommand]
    public void ConfirmYes() => _confirmChoice?.TrySetResult(true);

    [RelayCommand]
    public void ConfirmNo() => _confirmChoice?.TrySetResult(false);
}
