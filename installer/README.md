# Desktop City — Windows installer

Build requirements: Windows x64, .NET 10 SDK, official WiX Toolset CLI 4.0.6. No global installation is required if the standalone CLI is already present. From the repository root:

```powershell
.\installer\Build-Installer.ps1 -WixPath 'D:\path\to\wix.exe'
```

Without a path, the script checks the repo-local Work\ReleaseToolchain\wix\wix.exe and then PATH. It publishes the version declared in DesktopCity.csproj as a self-contained win-x64 app and creates a single embedded-cabinet MSI in a fresh Work\ReleasePackaging\<version>\build-* folder. The generated WiX source and SHA-256 payload manifest remain local build evidence; publish only the MSI, not the work folder.

The MSI installs for the current Windows user under %LOCALAPPDATA%\Programs\Desktop City, with a Start menu shortcut and the normal Windows Installed Apps/uninstall entry. A stable upgrade code and deterministic per-path components support later 3-part version upgrades; the package does not create autorun entries or execute the program. Runtime files and the bundled wallpaper export template are included. The installed licenses folder includes the original Microsoft .NET Core license and third-party notices and Windows Desktop license (plus its separate notices when present), taken from the exact published runtime versions in the restored NuGet package folders. The build fails if required original license documents cannot be located. MSI-specific HKCU markers are restricted to Software\DesktopCity\Installer (required for per-user component keypaths); no app preferences are modified. Uninstall removes only MSI-owned files/markers and empty app directories, not unrelated files or the shared Programs directory. The city data directory %LOCALAPPDATA%\DesktopCity is outside the installation path and is not included in the MSI.

This script builds only. Do not execute the installer on a development machine as part of packaging. Confirm contents and MSI database locally (or extract into a disposable isolated directory), then use a disposable Windows VM for actual first install, upgrade, and uninstall testing. Packages are unsigned unless a separate publisher-signing step is completed; Windows may show an unknown-publisher warning.