using Avalonia;
using Avalonia.Headless;
using SdkManagerForAndroid.ViewModels;

[assembly: AvaloniaTestApplication(typeof(SdkManagerForAndroid.Tests.TestAppBuilder))]

namespace SdkManagerForAndroid.Tests;

public sealed class TempDirectory : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SdkManagerForAndroidTests_" + Guid.NewGuid().ToString("N"));

    public TempDirectory()
    {
        Directory.CreateDirectory(Path);
    }

    public string CreateDirectory(params string[] parts)
    {
        var path = System.IO.Path.Combine([Path, .. parts]);
        Directory.CreateDirectory(path);
        return path;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A killed process may still hold the folder for a moment
        }
    }
}

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont();
}

public sealed class StubDesktopServices : IDesktopServices
{
    public string? OpenFile { get; init; }
    public string? ClipboardText { get; private set; }
    public bool ClipboardUnavailable { get; init; }

    public Task SetClipboardTextAsync(string text)
    {
        if (ClipboardUnavailable) return Task.FromException(new IOException("Clipboard unavailable"));
        ClipboardText = text;
        return Task.CompletedTask;
    }
    public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);
    public Task<string?> PickOpenFileAsync(string title) => Task.FromResult(OpenFile);
    public Task<string?> PickSaveFileAsync(string title, string suggestedName) => Task.FromResult<string?>(null);
    public Task<bool> OpenUrlAsync(string url) => Task.FromResult(true);
    public Task<bool> OpenFolderAsync(string path) => Task.FromResult(true);
}
