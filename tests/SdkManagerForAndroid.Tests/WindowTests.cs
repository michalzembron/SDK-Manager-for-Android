using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SdkManagerForAndroid.Models;
using SdkManagerForAndroid.ViewModels;
using SdkManagerForAndroid.Views;
using SdkManagerForAndroid.Views.Tabs;
using Xunit;

namespace SdkManagerForAndroid.Tests;

public class WindowTests
{
    private static async Task WaitUntilAsync(Func<bool> ready)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!ready()) await Task.Delay(20, timeout.Token);
    }

    [AvaloniaFact]
    public async Task DetectedToolRequiresConsentAndChangesInvalidateApproval()
    {
        using var sdk = new TempDirectory();
        var tool = Path.Combine(sdk.CreateDirectory("tools", "bin"), "sdkmanager.bat");
        var marker = Path.Combine(sdk.Path, "ran.txt");
        File.WriteAllText(tool, "@echo off\r\necho ran>>ran.txt\r\nexit /b 1\r\n");
        var vm = new MainWindowViewModel(new StubDesktopServices()) { SdkPath = sdk.Path };
        try
        {
            await WaitUntilAsync(() => vm.IsConfirmDialogVisible);
            Assert.Contains(tool, vm.ConfirmMessage);
            Assert.False(File.Exists(marker));
            vm.HandleEscape();
            await WaitUntilAsync(() => !vm.IsLoading);
            Assert.False(File.Exists(marker));

            var reload = vm.LoadPackagesAsync();
            await WaitUntilAsync(() => vm.IsConfirmDialogVisible);
            vm.ConfirmYes();
            await reload.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Single(File.ReadAllLines(marker));
            await vm.ReviewLicensesAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(2, File.ReadAllLines(marker).Length);

            File.AppendAllText(tool, "rem changed\r\n");
            var changed = vm.ReviewLicensesAsync();
            await WaitUntilAsync(() => vm.IsConfirmDialogVisible);
            vm.ConfirmNo();
            await changed.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(2, File.ReadAllLines(marker).Length);
        }
        finally
        {
            vm.Close();
        }
    }

    [AvaloniaFact]
    public async Task AcceptRemainingDoesNotAnswerAnUnrelatedQuestion()
    {
        using var sdk = new TempDirectory();
        var tool = Path.Combine(sdk.CreateDirectory("tools", "bin"), "sdkmanager.bat");
        File.WriteAllText(tool, "@echo off\r\n" +
            "echo License test-one:\r\necho First terms\r\n<nul set /p =Accept? (y/N): \r\nset /p A=\r\n" +
            "echo License test-two:\r\necho Second terms\r\n<nul set /p =Accept? (y/N): \r\nset /p B=\r\n" +
            "<nul set /p =Continue? (y/N): \r\nset /p C=\r\necho %A%%B%%C%>answers.txt\r\n");
        var vm = new MainWindowViewModel(new StubDesktopServices()) { SdkPath = sdk.Path, IsValidSdk = true };
        try
        {
            var review = vm.ReviewLicensesAsync();
            await WaitUntilAsync(() => vm.IsConfirmDialogVisible);
            vm.ConfirmYes();
            await WaitUntilAsync(() => vm.IsLicenseDialogVisible);
            Assert.Contains("First terms", vm.LicenseDialogText);
            Assert.Contains("Accept? (y/N):", vm.LicenseDialogText);
            vm.AcceptRemainingLicenses();
            await WaitUntilAsync(() => vm.IsConfirmDialogVisible);
            Assert.Contains("Continue? (y/N):", vm.ConfirmMessage);
            vm.ConfirmNo();
            await review.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("yyn", File.ReadAllText(Path.Combine(sdk.Path, "answers.txt")).Trim());
        }
        finally
        {
            vm.Close();
        }
    }

    [AvaloniaFact]
    public async Task InvalidProxyInputBlocksCommandsInsteadOfUsingAnOldPort()
    {
        var vm = new MainWindowViewModel(new StubDesktopServices())
        {
            ProxyTypeIndex = 1, ProxyHost = "localhost", ProxyPort = "3128"
        };
        Assert.Null(vm.ProxyValidationError);
        vm.ProxyPort = "99999";
        Assert.NotNull(vm.ProxyValidationError);
        await vm.ReviewLicensesAsync();
        Assert.Equal(vm.ProxyValidationError, vm.ErrorMessage);
        vm.ProxyPort = "3128";
        vm.ProxyHost = "user:secret@example.com";
        Assert.NotNull(vm.ProxyValidationError);
        Assert.DoesNotContain("secret", vm.ProxyValidationError);
        vm.ProxyTypeIndex = 0;
        Assert.Null(vm.ProxyValidationError);
        vm.Close();
    }

    [AvaloniaTheory]
    [InlineData("# comment\n", "No valid package IDs")]
    [InlineData("# comment\nNot a package ID", "line 2")]
    [InlineData("platform-tools\n\ninvalid package", "line 3")]
    public async Task RejectedListDoesNotDeclareAllPackagesInstalled(string contents, string error)
    {
        using var dir = new TempDirectory();
        var file = Path.Combine(dir.Path, "list.txt");
        File.WriteAllText(file, contents);
        var vm = new MainWindowViewModel(new StubDesktopServices { OpenFile = file });
        await vm.ImportPackageListAsync();
        Assert.Null(vm.ToastMessage);
        Assert.Contains(error, vm.ErrorMessage);
        vm.Close();
    }

    [AvaloniaFact]
    public async Task CopyLogHandlesClipboardFailure()
    {
        var vm = new MainWindowViewModel(new StubDesktopServices { ClipboardUnavailable = true });
        await vm.CopyLogAsync();
        Assert.Contains("Clipboard unavailable", vm.ErrorMessage);
        Assert.Null(vm.ToastMessage);
        vm.Close();
    }

    [AvaloniaFact]
    public async Task UnityCardCopiesOnlyItsOwnNdkAndReportsAMissingVersion()
    {
        using var sdk = new TempDirectory();
        var expected = sdk.CreateDirectory("ndk", "23.1.7779620");
        var newer = sdk.CreateDirectory("ndk", "27.2.12479018");
        var desktop = new StubDesktopServices();
        var vm = new MainWindowViewModel(desktop) { SdkPath = sdk.Path };
        var versions = new UnityCompatService().CheckCompatibility([]);
        await vm.CopyUnityPathsAsync(versions.Single(s => s.UnityVersion == "Unity 2021.3 LTS"));
        Assert.Null(desktop.ClipboardText);
        Assert.Contains("21.3.6528147", vm.ErrorMessage);
        await vm.CopyUnityPathsAsync(versions.Single(s => s.UnityVersion == "Unity 2022.3 LTS"));
        Assert.Contains(expected, desktop.ClipboardText);
        Assert.DoesNotContain(newer, desktop.ClipboardText);
        vm.Close();
    }

    [AvaloniaFact]
    public async Task ClosingTheWindowDeclinesPendingChangesAndBlocksAnotherDialog()
    {
        var vm = new MainWindowViewModel(new StubDesktopServices()) { IsValidSdk = true };
        var window = new MainWindow { DataContext = vm };
        window.Show();
        var first = vm.UninstallPackageAsync(new SdkPackage { Path = "ndk;1" });
        Assert.Contains(vm.SdkPath, vm.ConfirmMessage);
        var title = vm.ConfirmTitle;
        Assert.False(vm.CanStartOperation);
        vm.SelectTab("settings");
        Assert.Equal("installed", vm.ActiveTab);
        await vm.UninstallPackageAsync(new SdkPackage { Path = "ndk;2" }).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(title, vm.ConfirmTitle);
        window.Close();
        await first.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(vm.IsDialogOpen);
        Assert.False(vm.CanStartOperation);
        Assert.False(vm.IsLoading);
    }

    [AvaloniaFact]
    public void TabSwitchAppliesThePendingSearchBeforeTheNextOneStarts()
    {
        var vm = new MainWindowViewModel(new StubDesktopServices()) { IsValidSdk = true };
        var before = vm.InstalledEntries;
        vm.SearchText = "ndk";
        vm.SelectTab("available");
        vm.SearchText = "build";
        Assert.NotSame(before, vm.InstalledEntries);
        Assert.Equal("No installed packages match your search.", vm.InstalledEmptyText);
        vm.SelectTab("installed");
        Assert.Equal("ndk", vm.SearchText);
        vm.Close();
    }

    [AvaloniaFact]
    public void ConfiguredSdkPathAppearsInSettingsOnly()
    {
        var vm = new MainWindowViewModel(new StubDesktopServices()) { IsValidSdk = true };
        var window = new MainWindow { DataContext = vm, Width = 980, Height = 620 };
        window.Show();
        try
        {
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == vm.SdkPath);
            vm.SelectTab("settings");
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var field = Assert.Single(window.GetVisualDescendants().OfType<TextBox>(), t => t.IsEffectivelyVisible && t.Text == vm.SdkPath);
            Assert.NotNull(field.FindAncestorOfType<SettingsTab>());
        }
        finally
        {
            window.Close();
        }
    }

    [Theory]
    [InlineData(null, "Android")]
    [InlineData("unknown", "Android")]
    [InlineData("lagoon", "Lagoon")]
    public void StoredPaletteResolvesByName(string? name, string expected)
    {
        Assert.Equal(expected, ThemePalette.Resolve(name).Name);
    }

    [AvaloniaFact]
    public void SettingsDropdownsMatchTheSdkField()
    {
        var vm = new MainWindowViewModel(new StubDesktopServices());
        vm.SelectTab("settings");
        var window = new MainWindow { DataContext = vm };
        window.Show();
        try
        {
            var settings = window.GetVisualDescendants().OfType<SettingsTab>().Single();
            var sdk = settings.GetVisualDescendants().OfType<TextBox>().Single(box => box.Text == vm.SdkPath);
            var dropdowns = settings.GetVisualDescendants().OfType<ComboBox>().ToList();
            Assert.Equal(3, dropdowns.Count);
            Assert.All(dropdowns, dropdown =>
            {
                Assert.Equal(sdk.CornerRadius, dropdown.CornerRadius);
                Assert.Equal(sdk.BorderBrush, dropdown.BorderBrush);
                Assert.Equal(sdk.Background, dropdown.Background);

                dropdown.IsDropDownOpen = true;
                Dispatcher.UIThread.RunJobs();
                var popup = dropdown.GetVisualDescendants().OfType<Popup>().Single();
                var menu = Assert.IsType<Border>(popup.Child);
                Assert.Equal(sdk.CornerRadius, menu.CornerRadius);
                Assert.Equal(sdk.BorderBrush, menu.BorderBrush);
                dropdown.IsDropDownOpen = false;
            });
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ThemeSelectionUpdatesTheOpenWindow()
    {
        var vm = new MainWindowViewModel(new StubDesktopServices());
        Assert.Equal("Android", vm.SelectedPalette.Name);
        vm.SelectedPalette = ThemePalette.Resolve("Violet");
        vm.SelectTab("settings");
        var window = new MainWindow { DataContext = vm };
        window.Show();
        try
        {
            var picker = window.GetVisualDescendants().OfType<ListBox>().Single(b => b.Name == "ThemeColors");
            Assert.Equal("Violet", Assert.IsType<ThemePalette>(picker.SelectedItem).Name);
            Assert.Equal(14, picker.ItemCount);
            foreach (var palette in ThemePalette.All)
            {
                picker.SelectedItem = palette;
                Dispatcher.UIThread.RunJobs();
                Assert.Same(palette, vm.SelectedPalette);
                var tile = Assert.Single(picker.GetVisualDescendants().OfType<ListBoxItem>(), item => item.IsSelected);
                var surface = Assert.Single(tile.GetVisualDescendants().OfType<ContentPresenter>(),
                    presenter => presenter.Name == "PART_ContentPresenter");
                Assert.True(surface.CornerRadius.TopLeft > 0);
                Assert.Equal(tile.Bounds.Size, surface.Bounds.Size);
                var brush = Assert.IsType<SolidColorBrush>(Application.Current!.Resources["AccentBrush"]);
                Assert.Equal(Color.Parse(palette.Accent), brush.Color);
                var background = Assert.IsType<LinearGradientBrush>(window.Background);
                Assert.NotEqual(background.GradientStops[0].Color, background.GradientStops[1].Color);
            }
        }
        finally
        {
            vm.SelectedPalette = ThemePalette.All[0];
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ChangingSdkInvalidatesThePreviousListImmediately()
    {
        using var sdk = new TempDirectory();
        var viewModel = new MainWindowViewModel(new StubDesktopServices())
        {
            IsValidSdk = true,
            Leftovers = [new LeftoverItem("previous", 42)]
        };

        viewModel.SdkPath = sdk.Path;

        Assert.False(viewModel.IsValidSdk);
        Assert.Empty(viewModel.Leftovers);
        Assert.Equal("Reload packages to check for updates.", viewModel.UpdatesEmptyText);
    }

    [AvaloniaFact]
    public async Task SetupLeavesExistingToolsUntouched()
    {
        using var sdk = new TempDirectory();
        var existing = sdk.CreateDirectory("cmdline-tools", SdkManagerService.SetupCmdlineToolsVersion);
        var marker = Path.Combine(existing, "keep.txt");
        File.WriteAllText(marker, "keep");
        var viewModel = new MainWindowViewModel(new StubDesktopServices()) { SdkPath = sdk.Path };

        await viewModel.SetupSdkToolsAsync();

        Assert.Contains("already exists", viewModel.ErrorMessage);
        Assert.Equal("keep", File.ReadAllText(marker));
    }

    [AvaloniaTheory]
    [InlineData("installed")]
    [InlineData("available")]
    [InlineData("updates")]
    [InlineData("unity")]
    [InlineData("storage")]
    [InlineData("logs")]
    [InlineData("settings")]
    public void EveryTabOpens(string tab)
    {
        var viewModel = new MainWindowViewModel(new StubDesktopServices());
        var window = new MainWindow { DataContext = viewModel };

        window.Show();
        viewModel.SelectTab(tab);

        Assert.Equal(tab, viewModel.ActiveTab);
        window.Close();
    }

    [AvaloniaFact]
    public void EscapeDeclinesTheOpenDialogSafely()
    {
        var viewModel = new MainWindowViewModel(new StubDesktopServices());
        var window = new MainWindow { DataContext = viewModel };
        window.Show();

        var uninstall = viewModel.UninstallPackageAsync(new SdkPackage { Path = "ndk;1" });
        Assert.True(viewModel.IsConfirmDialogVisible);
        Assert.False(viewModel.IsMainUiEnabled);

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.True(uninstall.IsCompleted);
        Assert.False(viewModel.IsConfirmDialogVisible);
        Assert.True(viewModel.IsMainUiEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public void TabShortcutsSwitchTabs()
    {
        var viewModel = new MainWindowViewModel(new StubDesktopServices());
        var window = new MainWindow { DataContext = viewModel };
        window.Show();

        window.KeyPressQwerty(PhysicalKey.Digit7, RawInputModifiers.Control);

        Assert.True(viewModel.IsSettingsTabActive);
        window.Close();
    }

    [AvaloniaFact]
    public void SearchTextBelongsToItsTab()
    {
        var viewModel = new MainWindowViewModel(new StubDesktopServices());

        viewModel.SelectTab("installed");
        viewModel.SearchText = "ndk";
        viewModel.SelectTab("available");
        Assert.Equal(string.Empty, viewModel.SearchText);

        viewModel.SearchText = "cmake";
        viewModel.SelectTab("installed");
        Assert.Equal("ndk", viewModel.SearchText);
    }

    [AvaloniaFact]
    public void ActionsAreDisabledWhileAnOperationRuns()
    {
        var viewModel = new MainWindowViewModel(new StubDesktopServices());

        viewModel.IsLoading = true;

        Assert.False(viewModel.InstallPackageCommand.CanExecute(null));
        Assert.False(viewModel.UninstallPackageCommand.CanExecute(null));
        Assert.False(viewModel.UpdateAllCommand.CanExecute(null));
        Assert.True(viewModel.SelectTabCommand.CanExecute("logs"));
    }

    [AvaloniaFact]
    public void UnityTabButtonsReachTheWindowCommands()
    {
        var viewModel = new MainWindowViewModel(new StubDesktopServices())
        {
            UnityVersionStatuses = new UnityCompatService().CheckCompatibility([])
        };
        var window = new Window { Width = 1000, Height = 2000, Content = new UnityTab { DataContext = viewModel } };
        window.Show();

        var buttons = window.GetVisualDescendants().OfType<Button>().ToList();

        Assert.Contains(buttons, b => ReferenceEquals(b.Command, viewModel.InstallAllUnityToolsCommand));
        Assert.Contains(buttons, b => ReferenceEquals(b.Command, viewModel.CopyUnityPathsCommand)
                                      && b.CommandParameter is UnityVersionStatus);
        Assert.Contains(buttons, b => ReferenceEquals(b.Command, viewModel.ConfigureUnityExternalToolsCommand));
        Assert.Contains(buttons, b => ReferenceEquals(b.Command, viewModel.InstallUnityToolCommand));
        window.Close();
    }

    [AvaloniaFact]
    public void PackageListsOnlyCreateVisibleRows()
    {
        // The virtual-list class alone must bring the virtualizing panel
        var list = new ItemsControl { ItemsSource = Enumerable.Range(0, 1000).Select(i => $"Row {i}").ToList() };
        list.Classes.Add("virtual-list");

        var window = new Window { Width = 400, Height = 300, Content = list };
        window.Show();

        Assert.IsType<VirtualizingStackPanel>(list.ItemsPanelRoot);
        Assert.InRange(list.GetRealizedContainers().Count(), 1, 100);
        window.Close();
    }
}
