# Forge

Windows desktop toolkit for reviewing apps, tweaks, devices and system information. The WPF application runs with the current user's permissions. Some actions need administrator rights. Review the [verification checklist](VERIFICATION.md) before use.

## Build and check

Use Windows x64, the .NET SDK specified in global.json and App Installer for WinGet. From a reviewed checkout, run these commands in PowerShell.

```powershell
dotnet run --project tests -c Release
./tests/Preview.ps1
dotnet publish Forge/Forge.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:RestoreLockedMode=true -warnaserror -o publish
./publish/Forge.exe
```

On Linux add `-p:EnableWindowsTargeting=true` to publish. The executable requires Windows. Keep Config beside Forge.exe.

## Optional per-user installation

Close Forge. Preview with `./install.ps1 -WhatIf`, then run `./install.ps1` and review the prompt. The installer builds this checkout and retains the previous directory alongside the new installation. Launch from the Start menu.

Preview removal with `./uninstall.ps1 -WhatIf`. Running `./uninstall.ps1` moves the folder aside and removes matching startup and shortcut entries. Backups remain on disk. To roll back, close Forge, move the current installation aside and restore the saved directory to `%LOCALAPPDATA%\Forge`. Restore any desired shortcut and startup settings separately. Restoring Forge does not undo Windows changes.

## Scope

- Apps and Updates use WinGet with exact IDs. Review the package list and license terms first. Steam and GitHub-only entries require manual action. Choose defaults in Windows Settings.
- Tweaks include system-wide changes. Back up first. Undo can apply catalog defaults and cannot recover every prior value. A cancelled operation can leave partial changes.
- Drivers lists present devices. Review updates in Windows Settings. Removing a device can interrupt hardware access.
- Verify ISO compares a file with a publisher-provided SHA-256 digest. It cannot create installation media or establish publisher identity.

## License

MIT

## Windows delivery

Pull requests and branch pushes run checks and navigation tests, then build Forge-Setup.exe, Forge-Windows.zip, Forge-Source.zip and SHA256SUMS.txt. The per-user installer uses LocalAppData/Programs/Forge. Use one installation method to avoid duplicate shortcuts. The source archive omits bundled installers and editor settings.

Only an existing published stable release tagged vMAJOR.MINOR.PATCH matching the project version can receive assets. The release event or a manual run on that tag rebuilds and checks the package. Upload runs in a separate job with no source checkout and refuses to overwrite assets. No workflow creates tags or releases. Builds are unsigned.

## Reuse an app selection

Export selection saves catalog IDs as JSON. Import selection matches IDs against the current catalog and asks before replacing the selection. Review it in Apps before starting a WinGet operation. The file carries no commands, tweak settings, or installer URLs.

## WinUtil reference

[Chris Titus Tech WinUtil](https://github.com/ChrisTitusTech/winutil) informed selection reuse and preset review. Forge uses its own catalog, code, and WPF design. Its selection format only stages apps. Forge compares an existing ISO against a SHA-256 digest, while WinUtil offers an ISO customization workflow. Desktop screenshots are excluded from release archives.
