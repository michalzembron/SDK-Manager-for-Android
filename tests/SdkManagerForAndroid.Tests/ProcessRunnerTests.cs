using System.Diagnostics;
using SdkManagerForAndroid.Models;
using Xunit;

namespace SdkManagerForAndroid.Tests;

public class ConsoleTextSplitterTests
{
    [Fact]
    public void KeepsAnUnterminatedPromptPending()
    {
        var lines = new List<string>();
        var splitter = new ConsoleTextSplitter();

        splitter.Feed("License text\r\nAccept? (y/N): ", lines.Add);

        Assert.Equal(["License text"], lines);
        Assert.True(ConsoleTextSplitter.IsPrompt(splitter.Pending));
    }

    [Fact]
    public void CarriageReturnProgressLinesAreSeparate()
    {
        var lines = new List<string>();

        new ConsoleTextSplitter().Feed("[=] 10%\r[==] 20%\r", lines.Add);

        Assert.Equal(["[=] 10%", "[==] 20%"], lines);
    }

    [Fact]
    public void CrLfSplitAcrossBuffersIsOneLineEnding()
    {
        var lines = new List<string>();
        var splitter = new ConsoleTextSplitter();

        splitter.Feed("a\r", lines.Add);
        splitter.Feed("\nb\n", lines.Add);

        Assert.Equal(["a", "b"], lines);
    }

    [Theory]
    [InlineData("Accept? (y/N): ", true)]
    [InlineData("Review licenses that have not been accepted (y/N)? ", true)]
    [InlineData("Downloading (y/N) is a phrase", false)]
    [InlineData("", false)]
    public void RecognizesPrompts(string text, bool expected)
    {
        Assert.Equal(expected, ConsoleTextSplitter.IsPrompt(text));
    }
}

public class ProcessRunnerTests
{
    private static readonly Dictionary<string, string> NoEnvironment = [];

    private static string WriteScript(TempDirectory folder, string body)
    {
        var script = Path.Combine(folder.Path, "tool.bat");
        File.WriteAllText(script, "@echo off\r\n" + body);
        return script;
    }

    // sdkmanager prints its question without a line ending and then blocks on stdin
    private const string PromptScript = "echo License text\r\n<nul set /p =Accept? (y/N): \r\nset /p A=\r\necho answer=%A%\r\n";

    [Fact]
    public async Task AnswersAPromptWithoutALineEnding()
    {
        using var folder = new TempDirectory();
        var lines = new List<string>();
        ToolPrompt? seen = null;

        var result = await ProcessRunner.RunAsync(
            WriteScript(folder, PromptScript), "", folder.Path, NoEnvironment,
            lines.Add, null,
            (prompt, _) =>
            {
                seen = prompt;
                return Task.FromResult(true);
            },
            CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("Accept? (y/N):", seen?.Question);
        Assert.Contains("License text", seen?.Context);
        Assert.Contains("answer=y", lines);
    }

    [Fact]
    public async Task DecliningSendsNo()
    {
        using var folder = new TempDirectory();
        var lines = new List<string>();

        await ProcessRunner.RunAsync(
            WriteScript(folder, PromptScript), "", folder.Path, NoEnvironment,
            lines.Add, null, (_, _) => Task.FromResult(false),
            CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Contains("answer=n", lines);
    }

    [Fact]
    public async Task CancellingStopsAToolWaitingForever()
    {
        using var folder = new TempDirectory();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));

        var result = await ProcessRunner.RunAsync(
            WriteScript(folder, "set /p A=\r\n"), "", folder.Path, NoEnvironment,
            null, null, null, cts.Token).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(result.Cancelled);
    }

    [Fact]
    public async Task CancellingWhileThePromptIsOpenStopsTheTool()
    {
        using var folder = new TempDirectory();
        using var cts = new CancellationTokenSource();

        var result = await ProcessRunner.RunAsync(
            WriteScript(folder, PromptScript), "", folder.Path, NoEnvironment,
            null, null,
            async (_, token) =>
            {
                cts.CancelAfter(100);
                await Task.Delay(Timeout.Infinite, token);
                return true;
            },
            cts.Token).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(result.Cancelled);
    }

    [Fact]
    public async Task SeparatesStdoutAndStderr()
    {
        using var folder = new TempDirectory();
        var stdout = new List<string>();
        var stderr = new List<string>();

        await ProcessRunner.RunAsync(
            WriteScript(folder, "echo out\r\necho err 1>&2\r\n"), "", folder.Path, NoEnvironment,
            stdout.Add, stderr.Add, null, CancellationToken.None);

        Assert.Equal(["out"], stdout);
        Assert.Equal("err", Assert.Single(stderr).Trim());
    }

    [Fact]
    public async Task ReportsAMissingExecutable()
    {
        using var folder = new TempDirectory();

        var result = await ProcessRunner.RunAsync(
            Path.Combine(folder.Path, "missing.exe"), "", folder.Path, NoEnvironment,
            null, null, null, CancellationToken.None);

        Assert.NotNull(result.StartError);
    }

    [Fact]
    public async Task PassesEnvironmentVariables()
    {
        using var folder = new TempDirectory();
        var lines = new List<string>();

        await ProcessRunner.RunAsync(
            WriteScript(folder, "echo %JAVA_HOME%\r\n"), "", folder.Path,
            new Dictionary<string, string> { ["JAVA_HOME"] = "C:/jdk" },
            lines.Add, null, null, CancellationToken.None);

        Assert.Equal(["C:/jdk"], lines);
    }
}

public class SdkCommandTests
{
    // Only the scripts created in this test fixture run without a UI prompt.
    private readonly SdkManagerService _service = new((_, _) => Task.CompletedTask);

    private static TempDirectory CreateSdk(string script)
    {
        var sdk = new TempDirectory();
        var bin = sdk.CreateDirectory("cmdline-tools", "16.0", "bin");
        File.WriteAllText(Path.Combine(bin, "sdkmanager.bat"), "@echo off\r\n" + script);
        return sdk;
    }

    [Fact]
    public async Task JavaFailureBecomesAReadableError()
    {
        using var sdk = CreateSdk("echo ERROR: JAVA_HOME is not set and no 'java' command could be found\r\nexit /b 1\r\n");

        var result = await _service.LoadPackagesAsync(sdk.Path, new SdkToolOptions(), null);

        Assert.Contains("Java was not found", result.ErrorMessage);
    }

    [Fact]
    public async Task ReviewPromptIsAnsweredWithoutAskingTheUser()
    {
        using var sdk = CreateSdk("<nul set /p =Review licenses that have not been accepted (y/N)? \r\nset /p A=\r\necho reviewed=%A%\r\n");
        var log = new List<string>();
        var asked = false;

        var result = await _service.RunCommandAsync(
            sdk.Path, SdkOperation.Licenses, [], new SdkToolOptions(), log.Add,
            (_, _) =>
            {
                asked = true;
                return Task.FromResult(false);
            }).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(result.Success);
        Assert.False(asked);
        Assert.Contains("reviewed=y", log);
    }

    [Fact]
    public async Task LicensesAreNeverAcceptedWithoutAnAnswer()
    {
        using var sdk = CreateSdk("<nul set /p =Accept? (y/N): \r\nset /p A=\r\necho answer=%A%\r\n");
        var log = new List<string>();

        await _service.RunCommandAsync(
            sdk.Path, SdkOperation.Install, ["ndk;1"], new SdkToolOptions(), log.Add, null).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Contains("answer=n", log);
    }

    [Fact]
    public async Task DecliningALicenseIsNotASuccessEvenWithExitCodeZero()
    {
        using var sdk = CreateSdk("<nul set /p =Accept? (y/N): \r\nset /p A=\r\nexit /b 0\r\n");

        var result = await _service.RunCommandAsync(
            sdk.Path, SdkOperation.Install, ["ndk;1"], new SdkToolOptions(), null,
            (_, _) => Task.FromResult(false)).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.False(result.Success);
        Assert.Contains("not accepted", result.ErrorMessage);
    }

    [Fact]
    public async Task DecliningDuringLicenseReviewIsAllowed()
    {
        using var sdk = CreateSdk("<nul set /p =Accept? (y/N): \r\nset /p A=\r\nexit /b 0\r\n");

        var result = await _service.RunCommandAsync(
            sdk.Path, SdkOperation.Licenses, [], new SdkToolOptions(), null,
            (_, _) => Task.FromResult(false)).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(result.Success);
    }

    [Fact]
    public async Task CommandLineToolsPackagesRunFromACopyOutsideTheSdk()
    {
        using var sdk = CreateSdk("echo running=%~dp0\r\n");
        var log = new List<string>();

        var result = await _service.RunCommandAsync(
            sdk.Path, SdkOperation.Install, ["cmdline-tools;22.0"], new SdkToolOptions(), log.Add, null);

        Assert.True(result.Success);
        var running = Assert.Single(log, l => l.StartsWith("running="));
        Assert.DoesNotContain(sdk.Path, running);
    }

    [Fact]
    public async Task SeverityPrefixIsNotDoubled()
    {
        using var sdk = CreateSdk("echo WARNING: Deprecated 1>&2\r\n");
        var log = new List<string>();

        await _service.RunCommandAsync(
            sdk.Path, SdkOperation.Install, ["ndk;1"], new SdkToolOptions(), log.Add, null);

        Assert.Contains(log, l => l.StartsWith("[WARN] Deprecated"));
    }

    [Fact]
    public async Task FailureCarriesTheToolsError()
    {
        using var sdk = CreateSdk("echo Error: Failed to find package 'x'\r\nexit /b 1\r\n");

        var result = await _service.RunCommandAsync(
            sdk.Path, SdkOperation.Install, ["x"], new SdkToolOptions(), null, null);

        Assert.False(result.Success);
        Assert.Contains("Failed to find package", result.ErrorMessage);
    }
}
