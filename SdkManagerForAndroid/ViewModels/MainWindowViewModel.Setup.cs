using System;
using System.IO;
using System.Threading.Tasks;
using SdkManagerForAndroid.Models;
using CommunityToolkit.Mvvm.Input;

namespace SdkManagerForAndroid.ViewModels;

// Setup screen: downloads the command-line tools into an empty or new SDK folder
public partial class MainWindowViewModel
{
    public string SetupToolsDescription { get; } =
        $"We will download the official cmdline-tools {SdkManagerService.SetupCmdlineToolsVersion} zip from Google, verify its checksum " +
        $"and extract it to 'cmdline-tools/{SdkManagerService.SetupCmdlineToolsVersion}/'. Existing tools will not be overwritten.";

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    public Task SetupSdkToolsAsync()
    {
        return RunOperationAsync("Initializing setup...", async token =>
        {
            AppendLog("\n=== Starting Android Command-Line Tools Setup ===\n");

            var targetDir = SdkPath;
            if (string.IsNullOrWhiteSpace(targetDir))
            {
                targetDir = @"C:\Android";
                SdkPath = targetDir;
            }

            var version = SdkManagerService.SetupCmdlineToolsVersion;
            var toolsDir = Path.Combine(targetDir, "cmdline-tools");
            var finalToolsDir = Path.Combine(toolsDir, version);
            if (Directory.Exists(finalToolsDir) || File.Exists(finalToolsDir))
                throw new IOException($"The tools path already exists: {finalToolsDir}. Choose a different SDK folder or move the existing files first.");

            // 1. Resolve the archive and its checksum
            LoadingStatus = "Fetching package catalog from Google...";
            AppendLog("Fetching repository catalog...\n");
            var options = BuildToolOptions();
            var archives = await SdkCatalogService.LoadArchivesAsync(options, token);
            if (!archives.TryGetValue(SdkManagerService.SetupCmdlineToolsPackage, out var archive))
                throw new InvalidOperationException($"Google's catalog no longer lists {SdkManagerService.SetupCmdlineToolsPackage}.");

            AppendLog($"Target download URL: {archive.Url}\n");
            AppendLog($"Target SDK directory: {targetDir}\n");

            // 2. Prepare paths
            Directory.CreateDirectory(toolsDir);
            var staging = Path.Combine(targetDir, $".sdkmanager-setup-{Guid.NewGuid():N}");
            Directory.CreateDirectory(staging);
            var tempZipPath = Path.Combine(staging, "tools.zip");
            var tempExtractDir = Path.Combine(staging, "extracted");

            try
            {
                // 3. Download and verify
                AppendLog("Downloading command-line tools...\n");
                var lastPercentage = -1;
                await SdkCatalogService.DownloadVerifiedAsync(archive, tempZipPath, options, progress =>
                {
                    var percentage = (int)(progress * 100);
                    if (percentage == lastPercentage) return;
                    lastPercentage = percentage;
                    LoadingStatus = $"Downloading Command-line Tools ({percentage}%)...";
                }, token);
                AppendLog("Download completed and checksum verified.\n");

                // 4. Extract
                LoadingStatus = "Extracting files...";
                AppendLog($"Extracting ZIP to: {tempExtractDir}\n");
                await Task.Run(() => System.IO.Compression.ZipFile.ExtractToDirectory(tempZipPath, tempExtractDir), token);

                // 5. Relocate
                LoadingStatus = "Structuring files...";
                var binDir = SdkManagerService.FindBinDirectory(tempExtractDir)
                             ?? throw new InvalidDataException("Could not find command-line tools directory structure inside the downloaded ZIP package.");

                token.ThrowIfCancellationRequested();
                AppendLog($"Moving tools to: {finalToolsDir}\n");
                Directory.Move(binDir, finalToolsDir);
            }
            finally
            {
                try
                {
                    Directory.Delete(staging, true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AppendLog($"Could not remove setup files: {ex.Message}\n");
                }
            }

            AppendLog("Setup completed successfully!\n");

            IsValidSdk = SdkManagerService.FindCliTool(targetDir) != null;
            IsSdkWritable = AppSettingsService.IsDirectoryWritable(targetDir);

            // Automatically load packages
            await RefreshPackagesAsync(token);
        });
    }
}
