using SdkManagerForAndroid.Models;
using SdkManagerForAndroid.ViewModels;
using Xunit;

namespace SdkManagerForAndroid.Tests;

public class AppSettingsTests
{
    [Fact]
    public void RemovesProxyCredentialsFromCurrentSettingsAndPreservesOtherChoices()
    {
        using var root = new TempDirectory();
        var path = Path.Combine(root.CreateDirectory("SdkManagerForAndroid"), "settings.json");
        File.WriteAllText(path, """{"ThemeColor":"Sage","ProxyHost":"user:secret@example.com","NoHttps":true}""");

        var settings = AppSettingsService.LoadSettings(root.Path);
        Assert.Equal("Sage", settings.ThemeColor);
        Assert.Empty(settings.ProxyHost);
        Assert.DoesNotContain("secret", File.ReadAllText(path));
        settings.ProxyHost = "http://user:secret@example.com";
        Assert.Empty(settings.ProxyHost);
        settings.ProxyHost = "proxy.local";
        Assert.Equal("proxy.local", settings.ProxyHost);
    }

    [Fact]
    public void CurrentPreferencesTakePriorityOverPreRenameSettings()
    {
        using var root = new TempDirectory();
        var oldFile = Path.Combine(root.CreateDirectory("CleanAndroidSDKManager"), "settings.json");
        File.WriteAllText(oldFile, """{"ThemeColor":"Sage","SdkPath":"C:/sdk"}""");

        var previous = AppSettingsService.LoadSettings(root.Path);
        Assert.Equal("C:/sdk", previous.SdkPath);
        Assert.Equal("Sage", previous.ThemeColor);

        var currentFile = Path.Combine(root.CreateDirectory("SdkManagerForAndroid"), "settings.json");
        File.WriteAllText(currentFile, """{"ThemeColor":"Glass"}""");
        Assert.Equal("Glass", AppSettingsService.LoadSettings(root.Path).ThemeColor);
        Assert.True(File.Exists(oldFile));
    }
}

public class VersionComparerTests
{
    [Theory]
    [InlineData("35.0.0-rc1", "35.0.0")]
    [InlineData("35.0.0 rc1", "35.0.0")]
    [InlineData("16.0-alpha01", "16.0")]
    [InlineData("35.0.0-rc1", "35.0.0-rc2")]
    [InlineData("13.0-beta02", "13.0-rc01")]
    [InlineData("34.0.0", "35.0.0-rc1")]
    [InlineData("9.0", "10.0")]
    public void FirstVersionIsOlder(string older, string newer)
    {
        Assert.True(SdkVersionComparer.CompareVersionStrings(older, newer) < 0);
        Assert.True(SdkVersionComparer.CompareVersionStrings(newer, older) > 0);
    }

    [Fact]
    public void ExtensionLevelsSortAfterTheirBaseVersion()
    {
        Assert.True(SdkVersionComparer.CompareVersionStrings("35-ext15", "35") > 0);
    }

    [Fact]
    public void LatestIsNewestOfAll()
    {
        Assert.True(SdkVersionComparer.CompareVersionStrings("latest", "99.0") > 0);
    }

    [Fact]
    public void DisplaySortMatchesTheComparer()
    {
        var packages = new[]
        {
            "build-tools;34.0.0", "build-tools;36.0.0-rc1", "build-tools;36.0.0", "platforms;android-35", "platforms;android-35-ext15",
            "platforms;android-9", "system-images;android-34;google_apis;x86_64", "system-images;android-35;google_apis;x86_64",
            "add-ons;addon-google_apis-google-19", "add-ons;addon-google_apis-google-24", "cmdline-tools;latest", "cmdline-tools;9.0",
            "cmdline-tools;16.0", "ndk;27.2.12479018", "ndk-bundle", "platform-tools", "emulator"
        }.Select(path => new SdkPackage { Path = path, Version = "1" }).ToList();

        var expected = packages.ToList();
        expected.Sort(SdkVersionComparer.Compare);

        Assert.Equal(expected.Select(p => p.Path), SdkVersionComparer.SortForDisplay(packages).Select(p => p.Path));
    }
}

public class SdkOutputParserTests
{
    [Fact]
    public void HandlesPathsStartingWithHeaderNamesAndSkipsBrokenRows()
    {
        const string output = """
            Installed packages:
            ID    Version    Description
            id-tools/1   1.0   ID Tools
            path-tools;2 | 2 | Tools | path-tools\2
            broken | | Incomplete | broken
            ndk/../test  1  Invalid
            Available packages:
            tools | 2
            """;

        List<SdkPackage> installed = [], available = [];
        Assert.True(SdkOutputParser.Parse(output, installed, available, []));
        Assert.Equal(["id-tools;1", "path-tools;2"], installed.Select(p => p.Path));
        Assert.Empty(available);
    }

    private const string RealOutput = """
        [=======================================] 100% Computing updates...
        Installed packages:
          Path                 | Version | Description                | Location
          -------              | ------- | -------                    | -------
          build-tools;34.0.0   | 34.0.0  | Android SDK Build-Tools 34 | build-tools\34.0.0
          platform-tools       | 37.0.1  | Android SDK Platform-Tools | platform-tools

        Available Packages:
          Path                 | Version | Description
          -------              | ------- | -------
          ndk;27.2.12479018    | 27.2.12479018 | NDK (Side by side) 27.2.12479018

        Available Updates:
          ID                   | Installed | Available
          -------              | -------   | -------
          platform-tools       | 36.0.0    | 37.0.1
        """;

    [Fact]
    public void ReadsAllThreeSections()
    {
        List<SdkPackage> installed = [], available = [], updates = [];

        Assert.True(SdkOutputParser.Parse(RealOutput, installed, available, updates));

        Assert.Equal(["build-tools;34.0.0", "platform-tools"], installed.Select(p => p.Path));
        Assert.Equal(@"build-tools\34.0.0", installed[0].Location);
        Assert.Equal("ndk;27.2.12479018", Assert.Single(available).Path);
        var update = Assert.Single(updates);
        Assert.Equal("36.0.0", update.InstalledVersion);
        Assert.Equal("37.0.1", update.AvailableVersion);
    }

    [Fact]
    public void WarningsInsideASectionDoNotBecomePackages()
    {
        List<SdkPackage> installed = [], available = [], updates = [];
        const string output = """
            Installed packages:
              ndk;1 | 1 | N | ndk\1
            [WARN] Some warning  with double space
            Warning: failed  to fetch
            """;

        SdkOutputParser.Parse(output, installed, available, updates);

        Assert.Equal("ndk;1", Assert.Single(installed).Path);
    }

    [Fact]
    public void ReadsColoredAndroidCliRows()
    {
        List<SdkPackage> installed = [], available = [], updates = [];
        var output = "Installed packages:\n" +
                     "\u001b[32m  build-tools/34.0.0          34.0.0     Android SDK Build-Tools 34     \u001b[39m\u001b[0m\n" +
                     "Available packages:\n" +
                     "  ndk/27.2.12479018     27.2.12479018     NDK (Side by side)\n";

        SdkOutputParser.Parse(output, installed, available, updates);

        var package = Assert.Single(installed);
        Assert.Equal("build-tools;34.0.0", package.Path);
        Assert.Equal("34.0.0", package.Version);
        Assert.Equal(Path.Combine("build-tools", "34.0.0"), package.Location);
        Assert.Equal("ndk;27.2.12479018", Assert.Single(available).Path);
    }

    [Fact]
    public void ReportsOutputWithoutAnySection()
    {
        Assert.False(SdkOutputParser.Parse("ERROR: JAVA_HOME is not set", [], [], []));
    }
}

public class SdkArgumentTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(65536)]
    public void InvalidProxyPortsCannotReachEitherNetworkClient(int port)
    {
        var options = new SdkToolOptions { ProxyType = "http", ProxyHost = "localhost", ProxyPort = port };
        Assert.Throws<ArgumentException>(() => SdkManagerService.BuildListArguments(SdkManager, "C:/sdk", options));
        Assert.Throws<ArgumentException>(() => SdkCatalogService.CreateHttpClient(options));
    }

    private static readonly AndroidCliTool SdkManager = new(@"C:\sdk\sdkmanager.bat", false);
    private static readonly AndroidCliTool AndroidCli = new(@"C:\sdk\android.exe", true);

    [Fact]
    public void EveryCommandNamesTheSdkRoot()
    {
        var args = SdkManagerService.BuildArguments(SdkManager, SdkOperation.Install, ["cmdline-tools;16.0"], @"C:\Android", new SdkToolOptions());

        Assert.Equal(@"""cmdline-tools;16.0"" --sdk_root=""C:\Android""", args);
    }

    [Fact]
    public void TrailingBackslashCanNotEscapeTheQuote()
    {
        var args = SdkManagerService.BuildArguments(SdkManager, SdkOperation.UpdateAll, [], @"C:\Android\", new SdkToolOptions());

        Assert.Contains(@"--sdk_root=""C:\Android""", args);
    }

    [Fact]
    public void SeveralPackagesGoIntoOneCommand()
    {
        var args = SdkManagerService.BuildArguments(SdkManager, SdkOperation.Uninstall, ["a;1", "b;2"], "C:/sdk", new SdkToolOptions());

        Assert.StartsWith(@"--uninstall ""a;1"" ""b;2""", args);
    }

    [Theory]
    [InlineData("proxy host")]
    [InlineData("proxy:8080")]
    [InlineData("user@proxy")]
    [InlineData("proxy\"")]
    public void RejectsMalformedProxyHosts(string host)
    {
        var options = new SdkToolOptions { ProxyType = "http", ProxyHost = host, ProxyPort = 3128 };
        Assert.Throws<ArgumentException>(() => SdkManagerService.BuildListArguments(SdkManager, "C:/sdk", options));
    }

    [Fact]
    public void ChannelAndProxyArePassed()
    {
        var options = new SdkToolOptions { Channel = 3, ProxyType = "http", ProxyHost = "proxy.local", ProxyPort = 3128 };

        var args = SdkManagerService.BuildListArguments(SdkManager, "C:/sdk", options);

        Assert.Contains("--channel=3", args);
        Assert.DoesNotContain("--no_https", args);
        Assert.Contains(@"--proxy=http --proxy_host=""proxy.local"" --proxy_port=3128", args);
    }

    [Fact]
    public void AndroidCliUsesItsOwnSyntax()
    {
        var args = SdkManagerService.BuildArguments(AndroidCli, SdkOperation.Install, ["platforms;android-34"], "C:/sdk", new SdkToolOptions { Channel = 1 });

        Assert.Equal(@"--sdk=""C:/sdk"" sdk install --beta ""platforms/android-34""", args);
    }

    [Fact]
    public void AndroidCliHasNoLicenseCommand()
    {
        Assert.Throws<NotSupportedException>(() =>
            SdkManagerService.BuildArguments(AndroidCli, SdkOperation.Licenses, [], "C:/sdk", new SdkToolOptions()));
    }
}

public class SdkManagerServiceTests
{
    [Fact]
    public void LegacyToolRequiresAWorkingReplacementBeforeRemoval()
    {
        using var sdk = new TempDirectory();
        var folder = sdk.CreateDirectory("tools", "bin");
        File.WriteAllText(Path.Combine(folder, "sdkmanager.bat"), "");
        var legacy = new SdkPackage { Path = "tools" };
        var modern = new SdkPackage { Path = "cmdline-tools;21.0" };
        Assert.NotNull(SdkManagerService.FindCliTool(sdk.Path));
        Assert.True(SdkManagerService.WouldRemoveLastCliTool([legacy], ["tools"]));
        Assert.True(SdkManagerService.WouldRemoveLastCliTool([legacy, modern], ["tools"], sdk.Path));
        var bin = sdk.CreateDirectory("cmdline-tools", "21.0", "bin");
        File.WriteAllText(Path.Combine(bin, "sdkmanager.bat"), "");
        Assert.False(SdkManagerService.WouldRemoveLastCliTool([legacy, modern], ["tools"], sdk.Path));
        Assert.True(SdkManagerService.WouldRemoveLastCliTool([legacy, modern], ["tools", modern.Path], sdk.Path));
    }

    [Theory]
    [InlineData(SdkOperation.Install)]
    [InlineData(SdkOperation.UpdateAll)]
    public void MissingUpdateRowsCannotProveAnUpgrade(SdkOperation operation)
    {
        var expected = new SdkPackage { Path = "platform-tools", InstalledVersion = "36.0.0", AvailableVersion = "37.0.1" };
        string[] paths = operation == SdkOperation.UpdateAll ? [] : [expected.Path];
        bool Applied(string version)
        {
            List<SdkPackage> installed = [], updates = [];
            var output = $"Installed packages:\nplatform-tools | {version} | Tools | platform-tools\nAvailable packages:\n";
            Assert.True(SdkOutputParser.Parse(output, installed, [], updates));
            return SdkManagerService.PackageChangesApplied(operation, paths, installed, updates, [expected]);
        }

        Assert.False(Applied("36.0.0"));
        Assert.False(Applied("37.0.0"));
        Assert.True(Applied("37.0.1"));
        Assert.True(Applied("38.0.0"));
        Assert.False(SdkManagerService.PackageChangesApplied(operation, paths, [], [], [expected]));
    }

    [Theory]
    [InlineData("Accept? (y/N):", "License android-sdk-license:\nTerms", true)]
    [InlineData("Accept? (y/N):", "No license here", false)]
    [InlineData("Continue? (y/N):", "License android-sdk-license:\nTerms", false)]
    public void BulkApprovalRequiresBothTheLicenseHeaderAndQuestion(string question, string context, bool expected)
    {
        Assert.Equal(expected, SdkManagerService.IsLicensePrompt(new ToolPrompt(question, context)));
    }

    [Fact]
    public void FindsNativeCliInFlatLayoutAndPrefersSdkManager()
    {
        using var sdk = new TempDirectory();
        var bin = sdk.CreateDirectory("cmdline-tools", "bin");
        var native = Path.Combine(bin, "android.exe");
        File.WriteAllText(native, "");
        Assert.Equal(new AndroidCliTool(native, true), SdkManagerService.FindCliTool(sdk.Path));

        var manager = Path.Combine(sdk.CreateDirectory("cmdline-tools", "latest", "bin"), "sdkmanager.bat");
        File.WriteAllText(manager, "");
        Assert.Equal(new AndroidCliTool(manager, false), SdkManagerService.FindCliTool(sdk.Path));
    }

    [Theory]
    [InlineData(SdkOperation.Install)]
    [InlineData(SdkOperation.UpdateAll)]
    public void UpdatesMustBeInstalledAndNoLongerPending(SdkOperation operation)
    {
        var tools = new SdkPackage { Path = "platform-tools", Version = "37" };
        var update = new SdkPackage { Path = "platform-tools", InstalledVersion = "36", AvailableVersion = "37" };
        string[] paths = ["PLATFORM-TOOLS"];
        Assert.False(SdkManagerService.PackageChangesApplied(operation, paths, [tools], [tools], [update]));
        Assert.False(SdkManagerService.PackageChangesApplied(operation, paths, [], [], [update]));
        Assert.True(SdkManagerService.PackageChangesApplied(operation, paths, [tools], [], [update]));
    }

    [Fact]
    public void PartialUninstallIsNotASuccess()
    {
        string[] requested = ["cmake;3", "ndk;1"];
        var remaining = new SdkPackage { Path = "NDK;1" };
        Assert.False(SdkManagerService.PackageChangesApplied(SdkOperation.Uninstall, requested, [remaining], [], []));
        Assert.True(SdkManagerService.PackageChangesApplied(SdkOperation.Uninstall, requested, [], [], []));
    }

    [Theory]
    [InlineData("ERROR: JAVA_HOME is not set and no 'java' command could be found", "Java was not found")]
    [InlineData("java.lang.UnsupportedClassVersionError: bad", "too old")]
    [InlineData("Licences have not been accepted", "not accepted")]
    public void CommonFailuresGetAClearMessage(string output, string expected)
    {
        Assert.Contains(expected, SdkManagerService.DescribeFailure(output, 1));
    }

    [Fact]
    public void UnknownFailureNamesTheExitCode()
    {
        Assert.Contains("exit code 7", SdkManagerService.DescribeFailure("nothing useful", 7));
    }

    [Fact]
    public void LicenseTextStartsAtTheLastLicenseHeader()
    {
        const string context = "1 of 2\nLicense first:\n---\nOld text\nLicense second:\n---\nTerms\n---";

        Assert.Equal("License second:\n---\nTerms\n---", SdkManagerService.ExtractLicenseText(context));
    }

    [Fact]
    public void BlocksRemovingTheOnlyCommandLineTools()
    {
        var installed = new[] { new SdkPackage { Path = "cmdline-tools;22.0" }, new SdkPackage { Path = "ndk;1" } };

        Assert.True(SdkManagerService.WouldRemoveLastCliTool(installed, ["cmdline-tools;22.0"]));
        Assert.False(SdkManagerService.WouldRemoveLastCliTool(installed, ["ndk;1"]));
    }

    [Fact]
    public void AllowsRemovingOneOfSeveralCommandLineTools()
    {
        var installed = new[] { new SdkPackage { Path = "cmdline-tools;22.0" }, new SdkPackage { Path = "cmdline-tools;16.0" } };

        Assert.False(SdkManagerService.WouldRemoveLastCliTool(installed, ["cmdline-tools;22.0"]));
    }

    [Fact]
    public void PrefersSdkManagerOverAndroidCliInTheSameFolder()
    {
        using var sdk = new TempDirectory();
        var bin = sdk.CreateDirectory("cmdline-tools", "latest", "bin");
        File.WriteAllText(Path.Combine(bin, "android.exe"), "");
        File.WriteAllText(Path.Combine(bin, "sdkmanager.bat"), "");

        var tool = SdkManagerService.FindCliTool(sdk.Path);

        Assert.NotNull(tool);
        Assert.False(tool.IsAndroidCli);
    }

    [Fact]
    public void AnEmptyFolderHasNoTool()
    {
        using var sdk = new TempDirectory();

        Assert.Null(SdkManagerService.FindCliTool(sdk.Path));
    }
}

public class SdkPackageTests
{
    [Theory]
    [InlineData("Canary 4 Preview", SdkReleaseChannel.Canary, "Canary 4")]
    [InlineData("Release Candidate 2", SdkReleaseChannel.ReleaseCandidate, "RC 2")]
    [InlineData("36.0.0-rc1", SdkReleaseChannel.ReleaseCandidate, "RC 1")]
    [InlineData("Beta 2", SdkReleaseChannel.Beta, "Beta 2")]
    [InlineData("alpha01", SdkReleaseChannel.Alpha, "Alpha 01")]
    [InlineData("Preview 3", SdkReleaseChannel.Preview, "Preview 3")]
    [InlineData("Baklava", SdkReleaseChannel.Preview, "Preview (Baklava)")]
    [InlineData("Production", SdkReleaseChannel.Stable, "")]
    public void ReleaseLabelsMatchTheStableFilter(string text, SdkReleaseChannel channel, string label)
    {
        var package = new SdkPackage { Description = text };
        Assert.Equal(label, package.ReleaseTagText);
        Assert.Equal(channel, package.ReleaseChannel);
        Assert.Equal(channel != SdkReleaseChannel.Stable, package.HasReleaseTag);
    }

    [Theory]
    [InlineData("extras;google;test", "Google APIs & Libraries")]
    [InlineData("extras;test", "Support & Extras")]
    [InlineData("NDK-BUNDLE", "NDK (Side by side)")]
    [InlineData("unknown", "Other Tools")]
    public void CategoryUsesTheMostSpecificPrefix(string path, string category)
    {
        Assert.Equal(category, new SdkPackage { Path = path }.Category);
    }

    [Theory]
    [InlineData("platforms;android-36", "Android 16 (API 36)")]
    [InlineData("platforms;android-36.1", "Android 16 (API 36.1)")]
    [InlineData("platforms;android-35-ext15", "Android 15 (API 35-ext15)")]
    [InlineData("platforms;android-37.0", "Android 17 (API 37.0)")]
    [InlineData("platforms;android-32", "Android 12L (API 32)")]
    public void PlatformsShowTheirPublicName(string path, string expected)
    {
        Assert.Equal(expected, new SdkPackage { Path = path, Description = "Android SDK Platform" }.DisplayName);
    }

    [Theory]
    [InlineData("platforms;android-37.2-beta3")]
    [InlineData("platforms;android-canary-20261104")]
    [InlineData("platforms;android-99")]
    public void PreReleaseAndUnknownPlatformsKeepTheirName(string path)
    {
        Assert.Equal("From the tool", new SdkPackage { Path = path, Description = "From the tool" }.DisplayName);
    }

    [Fact]
    public void PlatformVersionIsCalledARevision()
    {
        Assert.Equal("Revision", new SdkPackage { Path = "platforms;android-36" }.VersionLabel);
        Assert.Equal("Version", new SdkPackage { Path = "ndk;27.2.12479018" }.VersionLabel);
    }

    [Fact]
    public void LatestAliasIsJudgedByItsRealVersion()
    {
        Assert.False(new SdkPackage { Path = "cmdline-tools;latest", Version = "16.0" }.IsUnityProblematic);
        Assert.True(new SdkPackage { Path = "cmdline-tools;latest", Version = "16.0" }.IsUnityRecommended);
        Assert.True(new SdkPackage { Path = "cmdline-tools;latest", Version = "23.0" }.IsUnityProblematic);
        Assert.True(new SdkPackage { Path = "cmdline-tools;21.0", Version = "21.0" }.IsUnityRecommended);
    }

    [Fact]
    public void OtherPackagesGetNoUnityTag()
    {
        Assert.False(new SdkPackage { Path = "ndk;27.2.12479018", Version = "27.2.12479018" }.HasUnityTag);
    }
}

public class UnityCompatTests
{
    [Fact]
    public void UnknownEditorKeepsKnownVersionsProtectedEvenAlongsideRecognizedEditors()
    {
        var service = new UnityCompatService();
        var unknown = new UnityEditorInstall("2020.3.48f1", "C:/Unity/2020");
        var known = new UnityEditorInstall("6000.3.12f1", "C:/Unity/6000");
        var all = service.GetProtectedPackagePaths([], []);
        Assert.True(all.SetEquals(service.GetProtectedPackagePaths([unknown], [])));
        Assert.True(all.SetEquals(service.GetProtectedPackagePaths([unknown, known], [])));
    }

    private static SdkPackage Package(string path, string version) => new() { Path = path, Version = version, IsInstalled = true };

    private static UnityVersionStatus Unity6(params SdkPackage[] installed) =>
        new UnityCompatService().CheckCompatibility([.. installed])[0];

    private static UnityToolStatus Tool(UnityVersionStatus status, string name) => status.Tools.Single(t => t.ToolName == name);

    [Fact]
    public void ShowsTheNewestInstalledVersionWhenNoneMatches()
    {
        var status = Unity6(Package("ndk;21.0.0", "21.0.0"), Package("ndk;29.0.0", "29.0.0"));

        Assert.Equal("29.0.0", Tool(status, "NDK").InstalledVersion);
    }

    [Fact]
    public void NewerBuildToolsAreAccepted()
    {
        Assert.True(Tool(Unity6(Package("build-tools;37.0.0", "37.0.0")), "Build Tools").IsReady);
    }

    [Fact]
    public void OlderBuildToolsAreNot()
    {
        Assert.False(Tool(Unity6(Package("build-tools;34.0.0", "34.0.0")), "Build Tools").IsReady);
    }

    [Fact]
    public void NdkMustMatchExactly()
    {
        Assert.False(Tool(Unity6(Package("ndk;28.0.0", "28.0.0")), "NDK").IsReady);
        Assert.True(Tool(Unity6(Package("ndk;27.2.12479018", "27.2.12479018")), "NDK").IsReady);
    }

    [Theory]
    [InlineData("cmdline-tools;16.0", "16.0", true)]
    [InlineData("cmdline-tools;22.0", "22.0", true)]
    [InlineData("cmdline-tools;23.0", "23.0", false)]
    [InlineData("cmdline-tools;latest", "23.0", false)]
    [InlineData("cmdline-tools;12.0", "12.0", false)]
    public void CommandLineToolsMustBeInTheSafeRange(string path, string version, bool ready)
    {
        Assert.Equal(ready, Tool(Unity6(Package(path, version)), "Command-line Tools").IsReady);
    }

    [Fact]
    public void InstallsTheCommandLineToolsUnityBundles()
    {
        Assert.Equal("cmdline-tools;21.0", Tool(Unity6(), "Command-line Tools").PackagePath);
    }

    [Fact]
    public void OlderPlatformToolsAreNotEnoughForCurrentUnity6()
    {
        Assert.False(Tool(Unity6(Package("platform-tools", "36.0.0")), "Platform Tools").IsReady);
        Assert.True(Tool(Unity6(Package("platform-tools", "37.0.4")), "Platform Tools").IsReady);
    }

    [Fact]
    public void MissingJdkDoesNotFailTheCheck()
    {
        var status = Unity6(
            Package("build-tools;36.0.0", "36.0.0"),
            Package("platform-tools", "37.0.1"),
            Package("cmdline-tools;16.0", "16.0"),
            Package("ndk;27.2.12479018", "27.2.12479018"),
            Package("cmake;3.22.1", "3.22.1"));

        Assert.False(Tool(status, "JDK").IsReady);
        Assert.True(status.AllInstalled);
    }

    [Fact]
    public void MatchingJdkIsReported()
    {
        var jdks = new[] { new JdkInfo("C:/jdk", "17.0.9", 17, "PATH") };

        var status = new UnityCompatService().CheckCompatibility([], jdks)[0];

        Assert.True(Tool(status, "JDK").IsReady);
    }

    [Theory]
    [InlineData("6000.7.0f1", "Unity 6000.3+")]
    [InlineData("6000.6.8f1", "Unity 6000.3+")]
    [InlineData("6000.3.28f1", "Unity 6000.3+")]
    [InlineData("6000.2.0f1", "Unity 6000.2")]
    [InlineData("6000.1.3f1", "Unity 6000.1")]
    [InlineData("6000.0.40f1", "Unity 6000.0")]
    [InlineData("2022.3.10f1", "Unity 2022.3 LTS")]
    public void EditorsLandOnTheirRequirement(string editor, string expected)
    {
        var statuses = new UnityCompatService().CheckCompatibility([], [], [new UnityEditorInstall(editor, "C:/Unity")]);

        Assert.Equal(expected, statuses.Single(s => s.HasInstalledEditors).UnityVersion);
    }

    [Fact]
    public void ProtectsOnlyWhatDetectedEditorsNeed()
    {
        var paths = new UnityCompatService().GetProtectedPackagePaths([new UnityEditorInstall("6000.3.28f1", "C:/Unity")], []);

        Assert.Contains("ndk;27.2.12479018", paths);
        Assert.Contains("cmdline-tools;21.0", paths);
        Assert.DoesNotContain("ndk;21.3.6528147", paths);
    }

    [Fact]
    public void ProtectsEverythingWhenNoEditorIsDetected()
    {
        Assert.Contains("ndk;21.3.6528147", new UnityCompatService().GetProtectedPackagePaths([], []));
    }
}

public class UnityEditorPrefsTests
{
    // Value names read from a real Unity install
    [Theory]
    [InlineData("AndroidSdkRoot", "AndroidSdkRoot_h2651068356")]
    [InlineData("SdkUseEmbedded", "SdkUseEmbedded_h968012308")]
    [InlineData("NdkUseEmbedded", "NdkUseEmbedded_h2501497897")]
    [InlineData("AndroidNdkRootR27C", "AndroidNdkRootR27C_h1677875693")]
    [InlineData("AndroidNdkRootR21D", "AndroidNdkRootR21D_h1677875372")]
    public void ProducesTheNamesUnityReads(string key, string expected)
    {
        Assert.Equal(expected, UnityEditorPrefs.ValueName(key));
    }

    [Fact]
    public void StringsAreNulTerminatedUtf8()
    {
        Assert.Equal(new byte[] { 0x43, 0x3A, 0xC5, 0x82, 0 }, UnityEditorPrefs.EncodeString("C:ł"));
    }
}

public class UnityEditorToolsTests
{
    [Fact]
    public void RefusesAMissingNdkAndChangesNothing()
    {
        using var sdk = new TempDirectory();
        var key = $@"Software\SdkManagerForAndroidTests\{Guid.NewGuid():N}";

        var (success, message) = UnityEditorToolsService.ConfigureUnityExternalTools(sdk.Path, "27.2.12479018", "AndroidNdkRootR27C", key, setEnvironmentVariables: false);

        Assert.False(success);
        Assert.Contains("27.2.12479018", message);
        Assert.Null(Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key));
    }

    [Fact]
    public void WritesValuesInUnitysFormat()
    {
        using var sdk = new TempDirectory();
        var ndk = sdk.CreateDirectory("ndk", "27.2.12479018");
        var key = $@"Software\SdkManagerForAndroidTests\{Guid.NewGuid():N}";

        try
        {
            var (success, _) = UnityEditorToolsService.ConfigureUnityExternalTools(sdk.Path, "27.2.12479018", "AndroidNdkRootR27C", key, setEnvironmentVariables: false);
            Assert.True(success);

            using var written = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key)!;
            Assert.Equal(UnityEditorPrefs.EncodeString(sdk.Path), written.GetValue("AndroidSdkRoot_h2651068356"));
            Assert.Equal(UnityEditorPrefs.EncodeString(ndk), written.GetValue("AndroidNdkRootR27C_h1677875693"));
            Assert.Equal(0, written.GetValue("SdkUseEmbedded_h968012308"));
            Assert.Equal(0, written.GetValue("NdkUseEmbedded_h2501497897"));
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, false);
        }
    }

    [Fact]
    public void ReportsTheActiveConfiguration()
    {
        using var sdk = new TempDirectory();
        sdk.CreateDirectory("ndk", "27.2.12479018");
        var key = $@"Software\SdkManagerForAndroidTests\{Guid.NewGuid():N}";

        try
        {
            Assert.False(UnityEditorToolsService.IsActive(sdk.Path, "27.2.12479018", "AndroidNdkRootR27C", key));

            UnityEditorToolsService.ConfigureUnityExternalTools(sdk.Path, "27.2.12479018", "AndroidNdkRootR27C", key, setEnvironmentVariables: false);

            Assert.True(UnityEditorToolsService.IsActive(sdk.Path, "27.2.12479018", "AndroidNdkRootR27C", key));
            Assert.False(UnityEditorToolsService.IsActive(sdk.Path + "-other", "27.2.12479018", "AndroidNdkRootR27C", key));
            Assert.False(UnityEditorToolsService.IsActive(sdk.Path, "27.2.12479018", "AndroidNdkRootR23B", key));
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, false);
        }
    }

    [Fact]
    public void ClipboardTextRequiresAnExactNdkVersion()
    {
        using var sdk = new TempDirectory();
        sdk.CreateDirectory("ndk", "21.3.6528147");
        sdk.CreateDirectory("ndk", "27.2.12479018");

        Assert.Throws<DirectoryNotFoundException>(() =>
            UnityEditorToolsService.GetFormattedPathsForClipboard(sdk.Path, "23.1.7779620"));
    }
}

public class LogLineTests
{
    [Theory]
    [InlineData("[ERROR] Something broke", LogLineKind.Error)]
    [InlineData("Error: Failed to find package", LogLineKind.Error)]
    [InlineData("[WARN] Deprecated", LogLineKind.Warning)]
    [InlineData("=== Loading Package List ===", LogLineKind.Heading)]
    [InlineData("Package list loaded successfully.", LogLineKind.Success)]
    [InlineData("Executing: sdkmanager.bat --list", LogLineKind.Normal)]
    public void ClassifiesLines(string text, LogLineKind expected)
    {
        Assert.Equal(expected, LogLine.From(text).Kind);
    }
}

public class LogBufferTests
{
    [Fact]
    public void ProgressLinesReplaceEachOtherAndReportTheirPercent()
    {
        var log = new LogBuffer();
        log.Append("Downloading\n");
        log.Append("[=====     ] 50% Downloading x.zip\n");
        log.Append("[==========] 100% Downloading x.zip\n");

        var changes = log.TakeChanges(0)!;

        Assert.Equal(["Downloading", "[==========] 100% Downloading x.zip"], changes.Lines);
        Assert.Equal("100% Downloading x.zip", changes.ProgressStatus);
        Assert.Equal(100, changes.ProgressPercent);
        Assert.Null(log.TakeChanges(2));
    }

    [Fact]
    public void SendsOnlyTheLinesTheUiDoesNotHave()
    {
        var log = new LogBuffer();
        log.Append("one\ntwo\n");
        log.TakeChanges(0);
        log.Append("three\n");

        var changes = log.TakeChanges(2)!;

        Assert.False(changes.Rebuild);
        Assert.Equal(1, changes.Start);
        Assert.Equal(["two", "three"], changes.Lines);
    }

    [Fact]
    public void TrimsWellBelowTheCap()
    {
        var log = new LogBuffer();
        for (var i = 0; i <= LogBuffer.MaxLines; i++)
            log.Append($"line {i}\n");

        var changes = log.TakeChanges(LogBuffer.MaxLines)!;

        Assert.True(changes.Rebuild);
        Assert.Equal(LogBuffer.TrimmedLines, changes.Lines.Count);
        Assert.Equal($"line {LogBuffer.MaxLines}", changes.Lines[^1]);
    }
}

public class SdkCleanupTests
{
    [Fact]
    public void LegacyNdkIsNeverTreatedAsASideBySideVersion()
    {
        var installed = new[] { Package("ndk-bundle", "21.4.7075529"), Package("ndk;27.2.12479018", "27.2.12479018") };
        Assert.Empty(SdkCleanupService.FindCandidates(installed, new HashSet<string>()));
    }

    [Fact]
    public void CancelledMeasurementsStopEvenForAnEmptySdk()
    {
        using var sdk = new TempDirectory();
        var token = new CancellationToken(canceled: true);
        Assert.Throws<OperationCanceledException>(() => SdkCleanupService.MeasureSdk(sdk.Path, [], token));
        Assert.Throws<OperationCanceledException>(() => SdkCleanupService.FindLeftovers(sdk.Path, token));
        Assert.Throws<OperationCanceledException>(() => SdkCleanupService.GetPathSize(sdk.Path, token));
    }

    private static SdkPackage Package(string path, string version) => new() { Path = path, Version = version };

    [Fact]
    public void KeepsTheNewestOfEachFamily()
    {
        var installed = new[] { Package("build-tools;34.0.0", "34.0.0"), Package("build-tools;36.0.0", "36.0.0") };

        var candidate = Assert.Single(SdkCleanupService.FindCandidates(installed, new HashSet<string>()));

        Assert.Equal("build-tools;34.0.0", candidate.Package.Path);
        Assert.Contains("36.0.0", candidate.Reason);
    }

    [Fact]
    public void NeverOffersProtectedPackages()
    {
        var installed = new[] { Package("ndk;21.3.6528147", "21.3.6528147"), Package("ndk;27.2.12479018", "27.2.12479018") };

        Assert.Empty(SdkCleanupService.FindCandidates(installed, new HashSet<string> { "ndk;21.3.6528147" }));
    }

    [Fact]
    public void NeverOffersPlatforms()
    {
        var installed = new[] { Package("platforms;android-34", "3"), Package("platforms;android-35", "2") };

        Assert.Empty(SdkCleanupService.FindCandidates(installed, new HashSet<string>()));
    }

    [Fact]
    public void FreshToolCopiesAreNotOfferedForCleanup()
    {
        using var sdk = new TempDirectory();
        var active = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), SdkCleanupService.TempToolPrefix + Guid.NewGuid().ToString("N")));
        try
        {
            File.WriteAllText(Path.Combine(active.FullName, "tool.txt"), "active");
            Assert.DoesNotContain(SdkCleanupService.FindLeftovers(sdk.Path), item => item.Path == active.FullName);
        }
        finally
        {
            active.Delete(true);
        }
    }

    [Fact]
    public void FindsAndDeletesLeftovers()
    {
        using var sdk = new TempDirectory();
        File.WriteAllText(Path.Combine(sdk.CreateDirectory(".temp"), "partial.zip"), "12345");
        File.WriteAllText(Path.Combine(sdk.Path, "keep.txt"), "keep");

        var leftover = Assert.Single(SdkCleanupService.FindLeftovers(sdk.Path), l => l.Path.StartsWith(sdk.Path));
        Assert.Equal(5, leftover.SizeBytes);

        SdkCleanupService.DeleteLeftover(leftover);

        Assert.False(Directory.Exists(leftover.Path));
        Assert.True(File.Exists(Path.Combine(sdk.Path, "keep.txt")));
    }

    [Fact]
    public void MeasuresTheSdkAndEachPackageInOnePass()
    {
        using var sdk = new TempDirectory();
        File.WriteAllText(Path.Combine(sdk.CreateDirectory("build-tools", "34.0.0"), "aapt.exe"), "123");
        File.WriteAllText(Path.Combine(sdk.CreateDirectory("build-tools", "34.0.0", "lib"), "a.jar"), "45");
        File.WriteAllText(Path.Combine(sdk.CreateDirectory("platform-tools"), "adb.exe"), "6789");
        File.WriteAllText(Path.Combine(sdk.Path, "loose.txt"), "0");

        var sizes = SdkCleanupService.MeasureSdk(sdk.Path, [@"build-tools\34.0.0", "platform-tools", "ndk/missing"]);

        Assert.Equal(10, sizes.TotalBytes);
        Assert.Equal(5, sizes.BytesByLocation[@"build-tools\34.0.0"]);
        Assert.Equal(4, sizes.BytesByLocation["platform-tools"]);
        Assert.Equal(0, sizes.BytesByLocation["ndk/missing"]);
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1073741824, "1 GB")]
    public void FormatsSizes(long bytes, string expected)
    {
        Assert.Equal(expected, SdkCleanupService.FormatSize(bytes));
    }
}

public class PackageListFileTests
{
    [Fact]
    public void IgnoresBlankLinesCommentsAndDuplicates()
    {
        var packages = PackageListFile.Parse(["# team list", "", "  ndk;1  ", "ndk;1", "platform-tools"]);

        Assert.Equal(["ndk;1", "platform-tools"], packages);
    }

    [Fact]
    public void RoundTripsThroughAFile()
    {
        using var folder = new TempDirectory();
        var file = Path.Combine(folder.Path, "list.txt");

        PackageListFile.Write(file, ["platform-tools", "cmake;3.22.1"]);

        Assert.Equal(["cmake;3.22.1", "platform-tools"], PackageListFile.Read(file));
    }
}

public class JdkServiceTests
{
    [Theory]
    [InlineData("17.0.9", 17)]
    [InlineData("1.8.0_292", 8)]
    [InlineData("25.0.5", 25)]
    [InlineData(null, 0)]
    [InlineData("unknown", 0)]
    public void ReadsTheMajorVersion(string? version, int expected)
    {
        Assert.Equal(expected, JdkService.ParseMajorVersion(version));
    }

    [Fact]
    public void InspectsAJdkFolder()
    {
        using var jdk = new TempDirectory();
        File.WriteAllText(Path.Combine(jdk.CreateDirectory("bin"), "java.exe"), "");
        File.WriteAllText(Path.Combine(jdk.Path, "release"), "IMPLEMENTOR=\"X\"\nJAVA_VERSION=\"17.0.9\"\n");

        var info = JdkService.Inspect(jdk.Path, "Test");

        Assert.NotNull(info);
        Assert.Equal(17, info.MajorVersion);
    }

    [Fact]
    public void RejectsAFolderWithoutJava()
    {
        using var folder = new TempDirectory();

        Assert.Null(JdkService.Inspect(folder.Path, "Test"));
    }

    [Fact]
    public void FallsBackWhenTheSelectedJdkIsGone()
    {
        var installed = new[] { new JdkInfo("C:/jdk", "17", 17, "Android Studio") };

        Assert.Same(installed[0], JdkService.Resolve(@"Z:\missing", installed));
    }
}

public class SdkCatalogTests
{
    [Fact]
    public async Task SetupRejectsInsecureDownloadsBeforeOpeningAFile()
    {
        using var dir = new TempDirectory();
        var archive = new SdkArchiveInfo("tools", "http://example.invalid/tools.zip", 10, "abc");
        var file = Path.Combine(dir.Path, "test.zip");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            SdkCatalogService.DownloadVerifiedAsync(archive, file, new SdkToolOptions(), null, CancellationToken.None));
        Assert.False(File.Exists(file));
    }

    private const string Xml = """
        <sdk:sdk-repository xmlns:sdk="http://schemas.android.com/sdk/android/repo/repository2/03">
          <remotePackage path="cmdline-tools;16.0">
            <archives>
              <archive><complete><size>1</size><checksum type="sha1">aaa</checksum><url>linux.zip</url></complete><host-os>linux</host-os></archive>
              <archive><complete><size>143481958</size><checksum type="sha1">bbb</checksum><url>win.zip</url></complete><host-os>windows</host-os></archive>
            </archives>
          </remotePackage>
          <remotePackage path="platforms;android-34">
            <archives>
              <archive><complete><size>5</size><checksum type="sha1">ccc</checksum><url>https://example.com/any.zip</url></complete></archive>
            </archives>
          </remotePackage>
          <remotePackage path="linux-only">
            <archives>
              <archive><complete><size>1</size><url>l.zip</url></complete><host-os>linux</host-os></archive>
            </archives>
          </remotePackage>
        </sdk:sdk-repository>
        """;

    [Fact]
    public void PicksTheWindowsArchive()
    {
        var archive = SdkCatalogService.ParseArchives(Xml, "windows")["cmdline-tools;16.0"];

        Assert.Equal("https://dl.google.com/android/repository/win.zip", archive.Url);
        Assert.Equal(143481958, archive.SizeBytes);
        Assert.Equal("bbb", archive.Sha1);
    }

    [Fact]
    public void AcceptsPlatformIndependentArchives()
    {
        Assert.Equal("https://example.com/any.zip", SdkCatalogService.ParseArchives(Xml, "windows")["platforms;android-34"].Url);
    }

    [Fact]
    public void SkipsPackagesForOtherSystems()
    {
        Assert.DoesNotContain("linux-only", SdkCatalogService.ParseArchives(Xml, "windows").Keys);
    }
}
