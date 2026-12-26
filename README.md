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

In Settings choose **Check for updates**. Confirm the verified download to close Forge and open Setup. From a reviewed checkout, ./install.ps1 runs verified stable Setup. Portable copies remain separate from the installed app.

Close Forge before building from source. Preview with `./install.ps1 -Source -WhatIf`, then run `./install.ps1 -Source` and review the prompt. The installer builds this checkout and retains the previous directory alongside the new installation. Launch from the Start menu.

Preview removal with `./uninstall.ps1 -WhatIf`. Running `./uninstall.ps1` moves the folder aside and removes matching startup and shortcut entries. Backups remain on disk. To roll back, close Forge, move the current installation aside and restore the saved directory to `%LOCALAPPDATA%\Forge`. Restore any desired shortcut and startup settings separately. Restoring Forge does not undo Windows changes.

## Scope

- Apps and Updates use WinGet with exact IDs. Review the package list and license terms first. Steam and GitHub-only entries require manual action. Choose defaults in Windows Settings.
- Tweaks include system-wide changes. Back up first. Undo can apply catalog defaults and cannot recover every prior value. A cancelled operation can leave partial changes.
- Drivers lists present devices. Review updates in Windows Settings. Removing a device can interrupt hardware access.
- ISO Workshop creates an ISO from a local Windows installation folder you have permission to use, including the setup files, install image, and BIOS/UEFI boot images. It can also compare an existing ISO against a publisher-provided SHA-256 digest.

## License

MIT

## Windows delivery

Pull requests and branch pushes run checks and navigation tests, then build Forge-Setup.exe, Forge-Windows.zip, Forge-Source.zip and SHA256SUMS.txt. The per-user installer uses LocalAppData/Programs/Forge. Use one installation method to avoid duplicate shortcuts. The source archive omits bundled installers and editor settings.

Only an existing published stable release tagged vMAJOR.MINOR.PATCH matching the project version can receive assets. The release event or a manual run on that tag rebuilds and checks the package. Upload runs in a separate job with no source checkout and refuses to overwrite assets. No workflow creates tags or releases. Builds are unsigned.

## Reuse an app selection

Export selection saves catalog IDs as JSON. Import selection matches IDs against the current catalog and asks before replacing the selection. Review it in Apps before starting a WinGet operation. The file carries no commands, tweak settings, or installer URLs.

## WinUtil reference

[Chris Titus Tech WinUtil](https://github.com/ChrisTitusTech/winutil) informed selection reuse and preset review. Forge uses its own catalog, code, and WPF design. Its selection format only stages apps. Forge stages and packages existing installation media. WinUtil also offers an ISO customization workflow. Desktop screenshots are excluded from release archives.

## ISO Workshop

Install Microsoft’s [Windows ADK Deployment Tools](https://learn.microsoft.com/windows-hardware/get-started/adk-install) in the standard location. Choose the root of a local setup folder or mounted ISO, and choose a new ISO filename outside that folder on a fixed drive. Allow space for a temporary copy and the output. Forge verifies the Microsoft signature on Oscdimg, previews the input and destination, and then requests BIOS and UEFI boot entries using the source’s own boot images. Forge publishes the new file and its SHA-256 only after validation. The CI fixture uses synthetic files and checks for an El Torito boot record. Booting Windows in a VM is a separate validation step.

## Gaming

Use the Gaming page to open the supported Windows settings for Game Mode, capture, per-game GPU settings and display features. [Windows graphics options](https://support.microsoft.com/en-us/windows/hardware/display-graphics/optimizations-for-windowed-games-in-windows-11) depend on your Windows version and hardware.

The power controls can preview, apply and restore an existing Balanced, High performance or Power saver plan using the Windows PowerCfg interface. Import/export only selects one of those known profiles. Forge records the exact active plan before applying and stops a rollback if a different plan was selected separately. The per-user record is in LocalAppData/Forge/power-recovery.json. The [read-only baseline script](tools/forge-gaming-baseline.ps1) displays active power plan, adapters and current memory workloads. It makes no settings changes.

Other tweak recovery buttons explain catalog defaults and incomplete recovery recipes. A catalog default is separate from the exact prior Windows setting.
