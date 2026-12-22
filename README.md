<img src="SdkManagerForAndroid/Assets/app-icon.png" width="84" align="right" alt="">

# SDK Manager for Android™

A standalone Android SDK manager for Windows with a graphical interface, Unity compatibility checks and storage cleanup. Install and update packages without opening Android Studio.

**[Download for Windows x64](../../releases)** · [Getting started](#getting-started) · [Build from source](#build-from-source)

![Installed SDK platforms, build tools and command-line tools with their versions and disk usage](docs/images/installed.png)

## Installation

The app runs on **Windows 10 and 11 x64**. Both downloads include the .NET runtime. You also need a JDK to run `sdkmanager`. If you use Unity, you can select the JDK bundled with your editor.

| Download | How to use it |
| --- | --- |
| `SDK-Manager-for-Android-v*-Setup.exe` | Install the app for your Windows account with a Start menu shortcut. On the final screen, choose whether to launch the app and create a desktop shortcut. |
| `*-win-x64.zip` | Extract the archive and run `SDK Manager for Android.exe`. |
| `*-SHA256.txt` | Compare the checksum for your download with the output of `Get-FileHash` in PowerShell. |

The executables are unsigned. Windows may show a warning the first time you run them.

## Getting started

1. **Choose an SDK folder.** If you already have an SDK, go to **Settings → Auto-Detect** or use **Browse…** to select its root folder. Before the app runs a tool, check the full path and select **Trust and Run** only if you trust the folder and everyone who can modify it. The app asks again after a restart or a change to the SDK path or executable.
2. **Starting from scratch?** Pick an empty folder you can write to and select **Download & Install SDK Tools**. The app downloads command-line tools 21.0 from Google, verifies the archive checksum and extracts the tools into `cmdline-tools/21.0`. It leaves an existing folder for that version untouched.
3. **Check Java.** Open **Settings → Java (JDK)** to review the detected JDK or select one manually.
4. **Install packages.** Open **Available Packages**, select the packages you need and start the installation. **Accept All Remaining** applies only to recognized license prompts in the current operation. Other questions still require your answer.

## Unity compatibility

Compare the Build Tools, Platform Tools, Command-line Tools, NDK, CMake and JDK on your computer with the requirements for each detected Unity editor. **Install All Missing** installs missing packages and required versions for a specific editor line.

![Unity 6000.3 and 2022.3 LTS with different Android tool requirements](docs/images/unity.png)

Requirements can vary between Unity patches. Review the [built-in version table](SdkManagerForAndroid/Models/UnityCompatService.cs) before changing a shared SDK.

- **Copy Paths** on a Unity version card copies the SDK path and the exact NDK path required by that editor. Install the required NDK first.
- **Set Active** changes Unity preferences across all projects and updates your user environment variables `ANDROID_HOME`, `ANDROID_SDK_ROOT`, `ANDROID_NDK_ROOT` and `ANDROID_NDK_HOME` after confirmation. Close the editor first, then reopen it to pick up the changes.

## Storage cleanup

See disk usage by category and review older versions installed side by side. Cleanup excludes the active command-line tool, the legacy NDK bundle and the packages required by detected Unity editors. If no editor is found or any editor is unrecognized, cleanup protects the versions in the full compatibility table. Check your other projects before removing packages and let ongoing SDK installations finish before clearing temporary files.

![SDK disk usage and older package versions available for removal](docs/images/storage.png)

## Settings and themes

Choose from **14 color palettes** in **Settings → Theme color**. The default is **Android** green. Selecting a color updates the background, glass panels and controls immediately. The app remembers your choice between sessions.

![Theme color picker showing all 14 palettes with Android selected](docs/images/settings.png)

You can also choose a release channel, include obsolete packages and configure an HTTP or SOCKS proxy. Enter a host name or IP address and a port from 1 to 65535. Proxy credentials are not supported. SDK downloads use HTTPS. Both the installed and portable versions save preferences in `%APPDATA%\SdkManagerForAndroid\settings.json`.

The installer uses `%LOCALAPPDATA%\Programs\SdkManagerForAndroid`. Uninstalling the app leaves your Android SDK, app settings, Unity preferences and environment variables in place.

## Working with packages

- **Export List…** saves the installed package IDs to a text file. Use **Import List…** on another computer to install missing packages. Use one ID per line. Blank lines and lines starting with `#` are ignored. Invalid IDs stop the import and the error shows the line number. An ID without a version can resolve to a different revision.
- **Updates** lets you update individual packages or the entire list.
- **Terminal Logs** shows output from the SDK tools. Remove private paths and network details before sharing logs.

| Shortcut | Action |
| --- | --- |
| Ctrl+F | Focus the search field on the current tab |
| F5 | Reload packages |
| Ctrl+1 through Ctrl+7 | Switch tabs |
| Esc | Cancel the open dialog |

The screenshots show the app running with sample data.

## Build from source

On Windows with the .NET 10 SDK installed, run these commands from the repository root.

```powershell
dotnet build SdkManagerForAndroid.sln -c Release
dotnet test SdkManagerForAndroid.sln -c Release --no-build
dotnet run --project SdkManagerForAndroid -c Release
```

### Package a release

Install NSIS 3. The packaging script looks for `makensis.exe` in `Program Files (x86)\NSIS` by default. Use `-MakeNSIS` to specify another path.

```powershell
.\installer\package.ps1 -Version 1.0.0
```

The installer, portable ZIP and SHA-256 checksums appear in `artifacts`. On a Windows account without an existing installation, run `.\installer\test-package.ps1 -Version 1.0.0` to install into a temporary directory, compare the installed files with the ZIP and run the uninstaller.

Pushing a tag such as `v1.0.0` starts the [release workflow](.github/workflows/release.yml). It runs the tests, builds and checks both packages, then publishes them on GitHub Releases.

## License

SDK Manager for Android is available under the [MIT License](LICENSE). It uses [Avalonia](https://avaloniaui.net/), [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) and the [Inter typeface](installer/Inter-LICENSE.txt). Both downloads include `THIRD-PARTY-NOTICES.txt`.

Android SDK packages are downloaded separately from Google and are subject to the [Android SDK license agreement](https://developer.android.com/studio/terms).

Android is a trademark of Google LLC. This independent project is not affiliated with or endorsed by Google.
