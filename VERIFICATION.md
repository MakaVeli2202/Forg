# Forge verification checklist

Baseline GitHub main e85a03322cc7ff8eb7c39902277edd37267357c5. Compare the offline working tree before any merge. This is a review branch. Branch runs do not upload release assets. No signing step runs.

## Inventory and pending Windows acceptance

The baseline had seven navigation pages and an unhandled Home ISO link. The branch has eight pages. The portable checks validate event names, routes, static resource names and catalog references. They cannot validate WPF layout, binding execution, permission prompts or OS effects. All boxes below require Windows. Use disposable fixtures for mutation paths and never invoke destructive actions on a real host.

- [ ] Shell and loading window. Check title drag, maximize, minimize, close, active nav, busy guard, seven View menu switches, title automation names, focus indicators, logo, background and original hero.
- [ ] Home. Exercise all seven links, WMI failure and missing data, horizontal and vertical scrolling, large text and keyboard order.
- [ ] Apps. Check 90 catalog entries, search, categories, sort, installed filter, recommended selection, clear/select all, mouse and Space/Enter, detection and cache expiry. With a fake manager check install, upgrade, removal, manual entries, denied prompts, queue stop, timeout and rescan failures.
- [ ] Tweaks. Check 65 entries, search, groups, caution badges, Run, Apply, Undo, combos, DNS provider selection, preset summary and cancel. Use simulated registry and service state for changes. Four apply paths are blocked for security or download risk (DisableBitLocker, DisableWarningForUnsignedRdp, BlockAdobeNet and Telemetry). Review the other scripts before use. Verify service rights, policy failures, partial changes and recovery. No complete rollback exists.
- [ ] System. Confirm the six shortcuts resolve to Device Manager, Services, Registry Editor, Task Scheduler, Event Viewer and Control Panel. Check missing-tool feedback without changing settings.
- [ ] Updates. Check Windows Update link, WinGet scan failures, localized and truncated rows, duplicates, empty results, upgrade confirmation, progress and partial failures. Unknown output may omit packages.
- [ ] Drivers. Check simulated WMI empty/single/multiple devices, problem filters, OEM shortcuts, optional updates, Device Manager, restore-point failure and denied device removal. No unattended driver repair.
- [ ] Verify ISO. Try picker cancellation, invalid digest, mismatch, access denial, progress, switching pages and cancellation with synthetic data. No ISO writer existed in this checkout.
- [ ] Settings. Check version, elevation, startup checkbox recovery, configuration folder, catalog help and cache failure with disposable data.
- [ ] Visual checks. Verify all dialogs, hover, keyboard focus, disabled controls and empty states at 1366×768 and 1920×1080 with 100%, 125%, 150% and 200% scaling. Inspect overflow, alignment, contrast, screen-reader names and focus return. No localization resource catalogs were found. Test non-English Windows output.
- [ ] Packaging. Check signature policy, WinGet availability, per-user upgrade and rollback in an isolated VM. Confirm the SHA-256 of the CI archive. Reproducibility across different runners remains unverified.

## Automated coverage

Run the README commands. The dependency-free harness uses a child process fixture, fake package manager, catalog files and memory streams. Preview.ps1 sets temporary process-local data roots and uses WhatIf only. Windows CI invokes the published executable on a disposable runner and uses UI Automation for navigation only. It never clicks operation buttons or uploads screenshots. The package contains only the executable and Config. The legacy Chrome binary remains in source history and is excluded from distribution. The CI token has read-only repository access. Do not deploy unsigned test builds.
