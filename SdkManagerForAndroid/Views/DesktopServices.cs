using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using SdkManagerForAndroid.ViewModels;

namespace SdkManagerForAndroid.Views;

public sealed class DesktopServices(TopLevel topLevel) : IDesktopServices
{
    public async Task SetClipboardTextAsync(string text)
    {
        var clipboard = topLevel.Clipboard ?? throw new InvalidOperationException("The clipboard is unavailable.");
        await clipboard.SetTextAsync(text);
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });

        return folders.FirstOrDefault()?.Path.LocalPath;
    }

    public async Task<string?> PickOpenFileAsync(string title)
    {
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Package list") { Patterns = ["*.txt"] }]
        });

        return files.FirstOrDefault()?.Path.LocalPath;
    }

    public async Task<string?> PickSaveFileAsync(string title, string suggestedName)
    {
        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = "txt",
            FileTypeChoices = [new FilePickerFileType("Package list") { Patterns = ["*.txt"] }]
        });

        return file?.Path.LocalPath;
    }

    public Task<bool> OpenUrlAsync(string url) => topLevel.Launcher.LaunchUriAsync(new Uri(url));

    public Task<bool> OpenFolderAsync(string path) => topLevel.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path));
}
