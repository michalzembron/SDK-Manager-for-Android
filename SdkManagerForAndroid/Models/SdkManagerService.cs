using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SdkManagerForAndroid.Models;

public record AndroidCliTool(string ExecutablePath, bool IsAndroidCli);

public enum SdkOperation
{
    Install,
    Uninstall,
    UpdateAll,
    Licenses
}

public sealed record SdkToolOptions
{
    public JdkInfo? Jdk { get; init; }
    public int Channel { get; init; }
    public bool IncludeObsolete { get; init; }
    public string ProxyType { get; init; } = "none";
    public string ProxyHost { get; init; } = string.Empty;
    public int ProxyPort { get; init; }

    public bool HasProxy => ProxyType != "none";

    public static bool IsValidProxyHost(string? host) =>
        !string.IsNullOrWhiteSpace(host) && !host.Contains('%') && Uri.CheckHostName(host) != UriHostNameType.Unknown;

    public static string? ProxyError(string? host, int port)
    {
        if (!IsValidProxyHost(host))
            return "Enter a proxy host name or IP address without a scheme, port or credentials.";
        return port is > 0 and <= 65535 ? null : "Enter a proxy port from 1 to 65535.";
    }

    public void ValidateProxy()
    {
        if (!HasProxy) return;
        if (ProxyType is not ("http" or "socks")) throw new ArgumentException("Select an HTTP or SOCKS proxy.");
        if (ProxyError(ProxyHost, ProxyPort) is { } error) throw new ArgumentException(error);
    }
}

public sealed record SdkListResult(
    List<SdkPackage> Installed,
    List<SdkPackage> Available,
    List<SdkPackage> Updates,
    string? ErrorMessage);

public sealed record SdkCommandResult(bool Success, bool Cancelled, bool CrashedOnExit, string? ErrorMessage);

public partial class SdkManagerService(Func<AndroidCliTool, CancellationToken, Task> approveTool)
{
    /// <summary>
    /// Installed by the setup screen. sdkmanager stays the preferred tool because Unity treats the
    /// warnings Android CLI based tools print to stderr as build errors.
    /// </summary>
    public static string SetupCmdlineToolsVersion => UnityCompatService.NewestCmdlineToolsVersion;

    public static string SetupCmdlineToolsPackage => $"cmdline-tools;{SetupCmdlineToolsVersion}";

    // STATUS_STACK_BUFFER_OVERRUN: android.exe has been seen dying with this while shutting down
    private const int AndroidCliShutdownCrashCode = -1073740791;

    private const int FailureOutputLines = 15;

    [GeneratedRegex(@"^License [^\r\n]*:\s*$", RegexOptions.Multiline)]
    private static partial Regex LicenseHeaderRegex();

    public static AndroidCliTool? FindCliTool(string sdkPath)
    {
        if (string.IsNullOrWhiteSpace(sdkPath) || !Directory.Exists(sdkPath))
            return null;

        var cmdlineToolsDir = Path.Combine(sdkPath, "cmdline-tools");
        if (Directory.Exists(cmdlineToolsDir))
        {
            try
            {
                var directories = Directory.GetDirectories(cmdlineToolsDir)
                    .OrderByDescending(dir => Path.GetFileName(dir), SdkVersionComparer.VersionOrder)
                    .Append(cmdlineToolsDir)
                    .ToList();

                // Prefer a versioned sdkmanager over latest, then try the native CLI.
                var javaTools = directories.Where(dir => dir != cmdlineToolsDir &&
                        !Path.GetFileName(dir).Equals("latest", StringComparison.OrdinalIgnoreCase))
                    .Append(Path.Combine(cmdlineToolsDir, "latest"))
                    .Append(cmdlineToolsDir);
                var manager = javaTools.Select(dir => Path.Combine(dir, "bin", "sdkmanager.bat")).FirstOrDefault(File.Exists);
                if (manager != null) return new AndroidCliTool(manager, false);

                var native = directories.Select(dir => Path.Combine(dir, "bin", "android.exe")).FirstOrDefault(File.Exists);
                if (native != null) return new AndroidCliTool(native, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Treated as "no tool found"
            }
        }

        // Legacy tools path
        var legacyBat = Path.Combine(sdkPath, "tools", "bin", "sdkmanager.bat");
        return File.Exists(legacyBat) ? new AndroidCliTool(legacyBat, false) : null;
    }

    public async Task<SdkListResult> LoadPackagesAsync(
        string sdkPath,
        SdkToolOptions options,
        Action<string>? logCallback,
        CancellationToken cancellationToken = default)
    {
        var installed = new List<SdkPackage>();
        var available = new List<SdkPackage>();
        var updates = new List<SdkPackage>();

        var tool = FindCliTool(sdkPath);
        if (tool == null)
        {
            return new SdkListResult(installed, available, updates, "Android CLI / sdkmanager not found in the specified path.");
        }

        var listArgs = BuildListArguments(tool, sdkPath, options);
        await approveTool(tool, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        logCallback?.Invoke($"Executing: {tool.ExecutablePath} {listArgs}\n");

        var output = new StringBuilder();

        // Java and launcher errors arrive on stderr, so the failure description needs them too
        var errors = new StringBuilder();
        var result = await ProcessRunner.RunAsync(
            tool.ExecutablePath,
            listArgs,
            sdkPath,
            BuildEnvironment(sdkPath, options),
            line => output.AppendLine(line), // Package lines stay out of the log to avoid flooding it
            line => LogStderr(line, logCallback, text => errors.AppendLine(text)),
            null,
            cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        if (result.StartError != null)
        {
            return new SdkListResult(installed, available, updates, $"Could not start the SDK tool: {result.StartError}");
        }

        var text = output.ToString();

        // The crash happens after the list is printed, so a complete list can still be used
        var crashedAfterOutput = tool.IsAndroidCli && result.ExitCode == AndroidCliShutdownCrashCode &&
                                 text.Contains("Available packages:", StringComparison.OrdinalIgnoreCase);

        if (result.ExitCode != 0 && !crashedAfterOutput)
        {
            var tail = GetLastLines(text);
            logCallback?.Invoke($"SDK tool returned exit code {result.ExitCode}\n{tail}\n");
            return new SdkListResult(installed, available, updates, DescribeFailure($"{tail}\n{errors}", result.ExitCode));
        }

        if (!SdkOutputParser.Parse(text, installed, available, updates))
        {
            logCallback?.Invoke($"{GetLastLines(text)}\n");
            return new SdkListResult(installed, available, updates, "The SDK tool returned output this app could not read. See Terminal Logs.");
        }

        var installedPaths = new HashSet<string>(installed.Select(i => i.Path), StringComparer.OrdinalIgnoreCase);
        foreach (var pkg in available)
        {
            pkg.IsInstalled = installedPaths.Contains(pkg.Path);
        }

        return new SdkListResult(installed, available, updates, null);
    }

    public async Task<SdkCommandResult> RunCommandAsync(
        string sdkPath,
        SdkOperation operation,
        IReadOnlyList<string> packages,
        SdkToolOptions options,
        Action<string>? logCallback,
        Func<ToolPrompt, CancellationToken, Task<bool>>? licenseCallback,
        bool updatesCmdlineTools = false,
        CancellationToken cancellationToken = default)
    {
        var tool = FindCliTool(sdkPath);
        if (tool == null)
        {
            return new SdkCommandResult(false, false, false, "Android CLI / sdkmanager not found.");
        }

        if (operation == SdkOperation.Licenses && tool.IsAndroidCli)
        {
            return new SdkCommandResult(false, false, false, "Android CLI has no license command. Install a cmdline-tools version that includes sdkmanager.");
        }

        var commandArgs = BuildArguments(tool, operation, packages, sdkPath, options);
        await approveTool(tool, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        string? tempParentDir = null;
        var executable = tool.ExecutablePath;

        // A running tool can't replace itself on Windows, so anything touching cmdline-tools runs from a copy
        var touchesTools = updatesCmdlineTools || packages.Any(IsToolPath);
        if (touchesTools)
        {
            (executable, tempParentDir) = PrepareTemporaryTool(tool.ExecutablePath, logCallback);
        }

        var promptDeclined = false;
        var outputTail = new Queue<string>();
        void AddToTail(string line)
        {
            lock (outputTail)
            {
                outputTail.Enqueue(line);
                if (outputTail.Count > FailureOutputLines) outputTail.Dequeue();
            }
        }

        void OnStdout(string line)
        {
            logCallback?.Invoke(line);
            AddToTail(line);
        }

        try
        {
            logCallback?.Invoke($"Executing: {executable} {commandArgs}\n");
            var result = await ProcessRunner.RunAsync(
                executable,
                commandArgs,
                sdkPath,
                BuildEnvironment(sdkPath, options),
                OnStdout,
                line => LogStderr(line, logCallback, AddToTail),
                async (prompt, token) =>
                {
                    var accepted = await HandlePromptAsync(prompt, licenseCallback, token);
                    promptDeclined |= !accepted;
                    return accepted;
                },
                cancellationToken);

            logCallback?.Invoke($"Process finished with exit code {result.ExitCode}\n");

            if (result.StartError != null)
            {
                return new SdkCommandResult(false, false, false, $"Could not start the SDK tool: {result.StartError}");
            }

            if (result.Cancelled)
            {
                return new SdkCommandResult(false, true, false, null);
            }

            // sdkmanager exits with 0 after a declined license, even though nothing was installed
            if (promptDeclined && operation != SdkOperation.Licenses)
            {
                return new SdkCommandResult(false, false, false, "An SDK prompt was not accepted. Reload packages to check for partial changes.");
            }

            if (result.ExitCode == 0)
            {
                return new SdkCommandResult(true, false, false, null);
            }

            if (tool.IsAndroidCli && result.ExitCode == AndroidCliShutdownCrashCode)
            {
                return new SdkCommandResult(false, false, true, null);
            }

            string tail;
            lock (outputTail)
            {
                tail = string.Join('\n', outputTail);
            }

            return new SdkCommandResult(false, false, false, DescribeFailure(tail, result.ExitCode));
        }
        finally
        {
            await DeleteTemporaryToolAsync(tempParentDir, logCallback);
        }
    }

    public static string BuildListArguments(AndroidCliTool tool, string sdkPath, SdkToolOptions options)
    {
        if (tool.IsAndroidCli)
        {
            return $"--sdk={Quote(sdkPath)} sdk list --all{AndroidChannelFlags(options)}";
        }

        var obsolete = options.IncludeObsolete ? " --include_obsolete" : string.Empty;
        return $"--list{obsolete} {CommonSdkManagerArguments(sdkPath, options)}";
    }

    public static string BuildArguments(
        AndroidCliTool tool,
        SdkOperation operation,
        IReadOnlyList<string> packages,
        string sdkPath,
        SdkToolOptions options)
    {
        if (tool.IsAndroidCli)
        {
            var names = string.Join(' ', packages.Select(p => Quote(p.Replace(';', '/'))));
            var sdk = $"--sdk={Quote(sdkPath)}";
            return operation switch
            {
                SdkOperation.Install => $"{sdk} sdk install{AndroidChannelFlags(options)} {names}",
                SdkOperation.Uninstall => $"{sdk} sdk remove {names}",
                SdkOperation.UpdateAll => $"{sdk} sdk update{AndroidChannelFlags(options)}",
                _ => throw new NotSupportedException($"Android CLI does not support {operation}.")
            };
        }

        var common = CommonSdkManagerArguments(sdkPath, options);
        var quoted = string.Join(' ', packages.Select(Quote));
        return operation switch
        {
            SdkOperation.Install => $"{quoted} {common}",
            SdkOperation.Uninstall => $"--uninstall {quoted} {common}",
            SdkOperation.UpdateAll => $"--update{(options.IncludeObsolete ? " --include_obsolete" : string.Empty)} {common}",
            SdkOperation.Licenses => $"--licenses {common}",
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
    }

    // An update can leave the package installed at its old version even if the command exits successfully.
    public static bool PackageChangesApplied(SdkOperation operation, IReadOnlyList<string> expected,
        IReadOnlyList<SdkPackage> installed, IReadOnlyList<SdkPackage> updates,
        IReadOnlyList<SdkPackage> requestedUpdates)
    {
        var installedPaths = installed.Select(p => p.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (operation == SdkOperation.Uninstall) return !installedPaths.Overlaps(expected);
        if (operation == SdkOperation.UpdateAll && (requestedUpdates.Count == 0 || updates.Count > 0)) return false;
        if (operation is not (SdkOperation.Install or SdkOperation.UpdateAll)) return false;
        installedPaths.ExceptWith(updates.Select(p => p.Path));
        if (!installedPaths.IsSupersetOf(expected)) return false;

        // A missing updates section can also mean the repository could not be reached.
        foreach (var update in requestedUpdates)
        {
            var version = installed.FirstOrDefault(p => p.Path.Equals(update.Path, StringComparison.OrdinalIgnoreCase))?.Version;
            if (string.IsNullOrWhiteSpace(version) ||
                SdkVersionComparer.CompareVersionStrings(version, update.InstalledVersion) <= 0 ||
                SdkVersionComparer.CompareVersionStrings(version, update.AvailableVersion) < 0)
                return false;
        }
        return true;
    }

    public static bool IsToolPath(string path) => path.Equals("tools", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("cmdline-tools;", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when removing these packages leaves no command-line tools to run this app with.</summary>
    public static bool WouldRemoveLastCliTool(IEnumerable<SdkPackage> installed, IReadOnlyCollection<string> toRemove,
        string? sdkPath = null)
    {
        if (!toRemove.Any(IsToolPath)) return false;
        foreach (var package in installed)
        {
            if (!IsToolPath(package.Path) || toRemove.Contains(package.Path, StringComparer.OrdinalIgnoreCase)) continue;
            if (sdkPath == null) return false;

            var bin = Path.Combine(sdkPath, package.Path.Replace(';', Path.DirectorySeparatorChar), "bin");
            if (File.Exists(Path.Combine(bin, "sdkmanager.bat")) ||
                (package.IsCmdlineTools && File.Exists(Path.Combine(bin, "android.exe")))) return false;
        }
        return true;
    }

    public static string? FindBinDirectory(string path, int depth = 0)
    {
        if (depth > 3) return null;

        if (File.Exists(Path.Combine(path, "bin", "sdkmanager.bat")) ||
            File.Exists(Path.Combine(path, "bin", "android.exe")))
        {
            return path;
        }

        foreach (var dir in Directory.GetDirectories(path))
        {
            var found = FindBinDirectory(dir, depth + 1);
            if (found != null) return found;
        }

        return null;
    }

    public static void CopyDirectory(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);

        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var destFile = Path.Combine(destinationDir, Path.GetFileName(file));
            File.Copy(file, destFile, true);
        }

        foreach (var subDir in Directory.GetDirectories(sourceDir))
        {
            if (File.GetAttributes(subDir).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"Cannot copy a linked tool directory: {subDir}");
            var destSubDir = Path.Combine(destinationDir, Path.GetFileName(subDir));
            CopyDirectory(subDir, destSubDir);
        }
    }

    public static bool IsLicensePrompt(ToolPrompt prompt) =>
        prompt.Question.Trim().Equals("Accept? (y/N):", StringComparison.OrdinalIgnoreCase) &&
        LicenseHeaderRegex().IsMatch(prompt.Context);

    /// <summary>The license section of everything the tool printed before asking, without progress noise.</summary>
    public static string ExtractLicenseText(string context)
    {
        var headers = LicenseHeaderRegex().Matches(context);
        return headers.Count > 0 ? context[headers[^1].Index..].Trim() : context.Trim();
    }

    public static string DescribeFailure(string output, int exitCode)
    {
        if (output.Contains("JAVA_HOME is not set", StringComparison.OrdinalIgnoreCase) ||
            output.Contains("JAVA_HOME is set to an invalid", StringComparison.OrdinalIgnoreCase))
        {
            return "Java was not found. Select a JDK in Settings.";
        }

        if (output.Contains("UnsupportedClassVersionError", StringComparison.OrdinalIgnoreCase))
        {
            return "The selected Java is too old for these command-line tools. Select a newer JDK in Settings.";
        }

        if (output.Contains("Licences have not been accepted", StringComparison.OrdinalIgnoreCase) ||
            output.Contains("Licenses have not been accepted", StringComparison.OrdinalIgnoreCase))
        {
            return "The package license was not accepted, so nothing was installed.";
        }

        if (output.Contains("Access is denied", StringComparison.OrdinalIgnoreCase) ||
            output.Contains("Failed to create", StringComparison.OrdinalIgnoreCase))
        {
            return "The SDK folder can't be written to. Choose a different folder or run as Administrator.";
        }

        var lastError = output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault(l => l.Contains("error", StringComparison.OrdinalIgnoreCase));

        return lastError ?? $"The SDK tool failed with exit code {exitCode}. See Terminal Logs.";
    }

    private static Dictionary<string, string> BuildEnvironment(string sdkPath, SdkToolOptions options)
    {
        // Inject SDK path variables to ensure it executes targeting the selected directory
        var environment = new Dictionary<string, string>
        {
            ["ANDROID_HOME"] = sdkPath,
            ["ANDROID_SDK_ROOT"] = sdkPath
        };

        if (options.Jdk != null)
            environment["JAVA_HOME"] = options.Jdk.HomePath;

        return environment;
    }

    private static string CommonSdkManagerArguments(string sdkPath, SdkToolOptions options)
    {
        // --sdk_root is required when the tool runs from a temporary copy outside the SDK
        var args = new StringBuilder($"--sdk_root={Quote(sdkPath)}");

        if (options.Channel > 0)
            args.Append($" --channel={options.Channel}");
        options.ValidateProxy();
        if (options.HasProxy)
        {
            args.Append($" --proxy={options.ProxyType} --proxy_host={Quote(options.ProxyHost)} --proxy_port={options.ProxyPort}");
        }

        return args.ToString();
    }

    private static string AndroidChannelFlags(SdkToolOptions options) => options.Channel switch
    {
        0 => string.Empty,
        3 => " --canary",
        _ => " --beta"
    };

    // A trailing backslash would escape the closing quote
    private static string Quote(string value)
    {
        if (value.IndexOfAny(['"', '\r', '\n', '%']) >= 0)
            throw new ArgumentException("SDK arguments cannot contain quotes, line breaks or percent signs.");
        return $"\"{value.TrimEnd('\\', '/')}\"";
    }

    private static async Task<bool> HandlePromptAsync(
        ToolPrompt prompt,
        Func<ToolPrompt, CancellationToken, Task<bool>>? licenseCallback,
        CancellationToken cancellationToken)
    {
        // Agreeing to review licenses accepts nothing: each license is still its own question
        if (prompt.Question.Trim().Equals("Review licenses that have not been accepted (y/N)?", StringComparison.OrdinalIgnoreCase))
            return true;

        return licenseCallback != null && await licenseCallback(prompt, cancellationToken);
    }

    private static void LogStderr(string line, Action<string>? logCallback, Action<string> tail)
    {
        var text = line.Trim();
        if (string.IsNullOrWhiteSpace(text)) return;

        tail(text);

        // The log adds its own severity prefix
        if (text.StartsWith("WARNING:", StringComparison.OrdinalIgnoreCase))
        {
            logCallback?.Invoke($"[WARN] {text["WARNING:".Length..].Trim()}\n");
            return;
        }

        // Check if stderr contains warnings or deprecation notices
        if (text.StartsWith("Info:", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("is deprecated", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Android CLI", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("'android' binary", StringComparison.OrdinalIgnoreCase))
        {
            logCallback?.Invoke($"[WARN] {text}\n");
        }
        else
        {
            logCallback?.Invoke($"[ERROR] {text}\n");
        }
    }

    private static string GetLastLines(string text)
    {
        var lines = text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        return string.Join('\n', lines.TakeLast(FailureOutputLines));
    }

    private static (string Executable, string? TempParentDir) PrepareTemporaryTool(string executable, Action<string>? logCallback)
    {
        string? tempParentDir = null;
        try
        {
            var toolDir = Path.GetDirectoryName(Path.GetDirectoryName(executable));
            if (toolDir == null || !Directory.Exists(toolDir))
                return (executable, null);

            tempParentDir = Path.Combine(Path.GetTempPath(), SdkCleanupService.TempToolPrefix + Guid.NewGuid().ToString("N"));
            var tempToolDir = Path.Combine(tempParentDir, Path.GetFileName(toolDir));

            logCallback?.Invoke($"Preparing temporary tools directory to avoid file locking: {tempToolDir}\n");
            CopyDirectory(toolDir, tempToolDir);

            return (Path.Combine(tempToolDir, "bin", Path.GetFileName(executable)), tempParentDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logCallback?.Invoke($"Warning: Could not create temporary copy of tools, running from original path. Error: {ex.Message}\n");
            if (tempParentDir != null && Directory.Exists(tempParentDir))
                Directory.Delete(tempParentDir, true);
            return (executable, null);
        }
    }

    private static async Task DeleteTemporaryToolAsync(string? tempParentDir, Action<string>? logCallback)
    {
        if (tempParentDir == null || !Directory.Exists(tempParentDir)) return;

        // Give OS a moment to release handles if needed, and retry delete
        for (var i = 0; i < 5; i++)
        {
            try
            {
                Directory.Delete(tempParentDir, true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (i < 4) await Task.Delay(100);
            }
        }

        logCallback?.Invoke($"Warning: Could not delete temporary directory: {tempParentDir}\n");
    }
}
