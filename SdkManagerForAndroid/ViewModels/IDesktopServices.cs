using System.Threading.Tasks;

namespace SdkManagerForAndroid.ViewModels;

/// <summary>What the view model needs from the window, so it never touches controls itself.</summary>
public interface IDesktopServices
{
    Task SetClipboardTextAsync(string text);
    Task<string?> PickFolderAsync(string title);
    Task<string?> PickOpenFileAsync(string title);
    Task<string?> PickSaveFileAsync(string title, string suggestedName);

    /// <summary>Opens a web page in the default browser. False when the system refused.</summary>
    Task<bool> OpenUrlAsync(string url);

    /// <summary>Opens a folder in the file manager. False when the system refused.</summary>
    Task<bool> OpenFolderAsync(string path);
}
