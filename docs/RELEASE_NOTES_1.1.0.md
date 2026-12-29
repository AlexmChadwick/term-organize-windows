**Term Organize for Windows 1.1.0 is unofficial and is not affiliated with Northeastern University or Sandbox.**

## What's in 1.1.0

- Search Fall 2026 and Spring 2027 courses offline. Narrow the results by meeting time, campus, credits and more. Refresh from Banner to check seats and waitlists.
- Compare schedules, pin sections, spot conflicts and export a week to your calendar.
- Plan future terms with variable credits, prerequisites and repeat attempts. A printed plan omits student details. PDF export includes them only if you opt in.

Confirm requirements and registration with the university. This app cannot enroll you in a course.

## Install on Windows

Use Windows 10 build 19041 or later, including Windows 11. Choose `x64` or `arm64` under **Settings > System > About > System type**. For a previous test build, export a private backup from Settings before switching packages. Test builds can have the same Windows version number or a different signer. Uninstalling may remove local data.

1. Download `SHA256SUMS` and the files for one option below. In PowerShell, compare each download's `Get-FileHash -Algorithm SHA256 .\filename` result with the matching line before opening it.
2. **Portable ZIP**. Extract all of `TermOrganize-v1.1.0-win-x64.zip` or `TermOrganize-v1.1.0-win-arm64.zip` to a new folder. Run `TermOrganize.App.exe` there. Both runtimes are included. The executable inside the ZIP is signed.
3. **MSIX**. If Windows allows sideloading, save the app MSIX and the matching Microsoft Windows App Runtime MSIX together. Open Windows PowerShell in that folder. Use the following command for x64, changing both occurrences of `x64` to `arm64` on ARM64.

```powershell
Add-AppxPackage -Path .\TermOrganize-v1.1.0-win-x64.msix -DependencyPath .\Microsoft.WindowsAppRuntime.1.8-win-x64.msix
```

The app MSIX includes .NET. No test certificate or administrator install script is part of this release. Stop if a hash or signature fails. Portable and packaged installs can use different data folders. Keep any full data backup private.

## Source and credits

[Corresponding Windows source for v1.1.0](https://github.com/AlexmChadwick/term-organize-windows/tree/v1.1.0) is available under [AGPL-3.0-only](https://github.com/AlexmChadwick/term-organize-windows/blob/v1.1.0/LICENSE), without warranty. See [NOTICE.md](https://github.com/AlexmChadwick/term-organize-windows/blob/v1.1.0/NOTICE.md) for SearchNEU, Sandbox and third-party credits. Course information is copyright Northeastern University and is separate from the software license.
