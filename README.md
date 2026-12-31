# Term Organize for Windows

> **Unofficial.** Term Organize is not affiliated with, endorsed by, or sponsored by Northeastern University or Sandbox.

A Windows desktop app for searching Northeastern University courses, building a class schedule, planning a degree, and watching seats. This repository is the C# and WinUI port of the [Mac and iPhone app](https://github.com/AlexmChadwick/Northeastern-Term-Organize). Course information is copyright Northeastern University and is not covered by the license below.

The window has one sidebar: Search, Subjects, Saved, Professors, Free Rooms, Schedules, Degree Plans, and Watchlist. The term picker is in the title bar. The unofficial-status line stays along the bottom. Closing the window leaves the app in the tray. Exit on the tray menu quits. The tray flyout is Up Next. Light and dark themes use Fluent styling, and a Mica backdrop when Windows provides one.

## Install on Windows

Use Windows 10 version 2004 (build 19041) or later, including Windows 11. Check **Settings > System > About > System type** to choose x64 or ARM64. Both downloads include .NET. No SDK is needed to run them.

**While 1.1.0 is in review**, use the portable build from a successful [Windows Actions run](https://github.com/AlexmChadwick/term-organize-windows/actions/workflows/windows.yml) if you want to test it. Sign in to GitHub, download `term-organize-windows` (x64) or `term-organize-windows-arm64`, extract the artifact and then extract the inner `TermOrganize-ci-win-<arch>.zip` in full. Run `TermOrganize.App.exe` from that folder. These builds use a temporary test signer. Windows can warn about an unknown publisher. CI omits the test certificate, so the test MSIX is unsuitable for normal installation.

**For a published build**, use [Releases](https://github.com/AlexmChadwick/term-organize-windows/releases). The following names are for 1.1.0 once published. Download `SHA256SUMS` and check each file with `Get-FileHash -Algorithm SHA256 .\filename` before installing. Stop on a mismatch. Replace `x64` with `arm64` throughout for ARM64.

- **Portable**. Extract all of `TermOrganize-v1.1.0-win-x64.zip` to a new folder and run `TermOrganize.App.exe`. The ZIP includes the Windows App Runtime.
- **MSIX**. If Windows allows sideloading, put `TermOrganize-v1.1.0-win-x64.msix` and `Microsoft.WindowsAppRuntime.1.8-win-x64.msix` from the same release together. In Windows PowerShell in that folder, run the command below. No test certificate or administrator script is required.

```powershell
Add-AppxPackage -Path .\TermOrganize-v1.1.0-win-x64.msix -DependencyPath .\Microsoft.WindowsAppRuntime.1.8-win-x64.msix
```

Back up data privately in Settings before changing installation types or removing a test build. Portable and MSIX data folders can differ. For signing, unsigned fallback builds and distribution drafts, see the [release checklist](docs/RELEASE_CHECKLIST.md) and [changelog](CHANGELOG.md).

## What it does

**Search.** The box takes a course, a professor, or a 5-digit CRN. The filter is All, Undergrad, or Grad, and the choice is saved with your settings. Undergrad is a course number below 5000. Grad is 5000 and up. The filter row also has open seats, honors, no prerequisites, no corequisites, subject, NUpath, level, and campus. All filters adds credits, instruction, class type, meeting days, and start and end times.

**CPS restriction.** When every loaded section of a course is limited to College of Professional Studies students, the course is marked "Restricted to CPS (College of Professional Studies) students". A mix of CPS-only and open sections says "Some sections are CPS only". The note shows on search results and on degree-plan and schedule rows.

**Seats.** A section with anyone on the waitlist is not open: a freed seat goes to the waitlist first, so the open count is zero while the waitlist count is above zero. The seat line is "Full" when no seats remain and a capacity is listed, "N seats" when no capacity is listed, and otherwise "N of M open". When a waitlist exists it adds the size, "Waitlist 7/10", or "Waitlist 7" when Banner sends a count and no capacity. The spoken seat line says "N of M seats open" with a listed capacity or "N seats open" (singular "1 seat open") when capacity is unknown. With unknown capacity, no remaining seats, and no queue, it says "No seat limit listed". A queue takes priority when seats remain or capacity is unknown, yielding "Waitlist, N of M spots taken" or "Waitlist, N waiting". With a listed capacity and no remaining seats, it says "Full", adding open waitlist spots when the waitlist capacity is listed or the number waiting when only the count is available.

A watch row's detail says "N of M open" or "N open" for Open status, "Full" for Full status, "No longer listed" for Missing status, and "Not checked" for a synced watch this PC has not checked yet. The first check of a synced watch records its counts and sends no alert. For Waitlist status it shows the number of waitlist spots open, prefixed with "Full · " if no seats remain, or "Waitlist full" if there are no waitlist spots.

**Schedules.** Generate a week from the courses on a plan, with filters for full sections, honors, online, minimum seats, campus, and a free day. The page can copy CRNs, print, export an image, write an `.ics` file to the desktop, or add the meetings to a Windows calendar named Term Organize. If Calendar refuses the events, the app writes the `.ics` file instead. A variable-credit course has a credit box. The value has to be a whole number inside Banner's range. A blank choice uses the catalog default when that default is inside the range, otherwise the low end.

**Degree plans.** Add terms and courses, import a degree-audit PDF, and audit the plan against the requirements for a catalog year, program, and concentration. The requirements pane covers the requirement tree, substitutions, petitions, and waivers. Ctrl+E on this page writes `degree-plan.pdf` to the desktop. Variable-credit rows use the same credit box as schedules. If the plan has a student name or ID, the export asks whether to include them. That box starts unchecked. Printing always leaves them out.

**Watchlist.** Each section has "Watch seats". The watchlist can notify this PC when a seat opens, and, if you turn it on, when a waitlist spot opens. A scheduled check can keep running after you quit. No account is involved.

**Lists.** Search, professor, and watchlist results are single-selection tables. Arrow keys stay in the list and move the selection. Press Enter to open the selected row, or double-click a row to open it. On Search and the watchlist, selecting a row also fills the detail pane.

**MCP server.** `src/TermOrganize.Mcp` is a local stdio server (protocol `2025-06-18`) for the bundled catalogs and the degree plans in `UserData.json`. It does not open a network connection. `search_courses` takes the same All / Undergrad / Grad split (`all`, `undergrad`, `grad`). Tool names, JSON shapes, and editor snippets are in [docs/MCP.md](docs/MCP.md).

## Instructor emails and privacy

Instructor emails are kept only when the domain is exactly `northeastern.edu` or `neu.edu`. The check is case-insensitive, and the value has to be one whole ASCII address. Anything else is dropped, not trimmed into a different address.

That drops subdomains (`husky.neu.edu`, `coe.neu.edu`, `ece.northeastern.edu`), lookalikes (`northeastern.edu.example.org`, `neu.edu.evil.com`, a fullwidth character, a trailing dot), and obfuscated or malformed text (`mailto:`, a zero-width character, a string that is not an address). The same filter runs when a live Banner response is read, when a catalog file is loaded or saved, and when the MCP server returns an instructor.

The app does not collect student personal data. There is no account, no analytics, and no tracking. It requests public course data from Northeastern's Banner class search at `nubanner.neu.edu`, and degree requirements from the public catalog at `catalog.northeastern.edu`. A degree-audit PDF you choose to import can contain a student name and ID. Those two fields stay in the local data file on this PC. A synced copy of the plan leaves them out, the MCP server does not return them, a degree-plan PDF includes them only when you check that box during the export, and printing leaves them out. Exporting your data from Settings writes the whole data file, including those two fields.

## Your data

Plans, the watchlist, saved courses, and settings are in `%LOCALAPPDATA%\TermOrganize\UserData.json`. An MSIX install virtualizes `LocalApplicationData`. See [docs/MCP.md](docs/MCP.md) for the path the MCP server uses.

Importing a file from Settings replaces your data. The app asks first if it would skip entries, reset unreadable settings to their defaults, or remove a section you use because it's missing from the file.

To keep a copy of your current data, export it from Settings before importing. An import backs up the existing file as `UserData.json.bak`. This is one rolling backup. The next save replaces it, even if you just view a course or run a search.

Bundled catalogs are Fall 2026 (`term-202710`, gzip and the Mac LZFSE `.catalog`) and Spring 2027 (`term-202730.json.gz`). The loader reads gzip before `.catalog`. A fresh launch opens the newest bundled term. Live sections come from `nubanner.neu.edu`.

## Keyboard

The menus show these shortcuts. Shortcuts work in the main window and pause while a dialog is open.

Ctrl+1 through Ctrl+8 switch the sidebar, in the order listed above. Ctrl+N new schedule, Ctrl+Shift+N new degree plan, Ctrl+O import a degree-audit PDF, Ctrl+E export, Ctrl+P print, Ctrl+R reload the term, Ctrl+, settings, Ctrl+Alt+0 show or hide the sidebar.

## Build, test, and run

You need the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0).

### Tests

Both projects target `net9.0` and do not need Windows:

```bash
dotnet test tests/TermOrganize.Core.Tests/TermOrganize.Core.Tests.csproj
dotnet test tests/TermOrganize.Mcp.Tests/TermOrganize.Mcp.Tests.csproj
```

[Windows CI](.github/workflows/windows.yml) runs both projects with the live Banner test enabled. It also builds the app on Linux against the Windows references. Pull requests run Ruff, mypy, ShellCheck and actionlint.

### Dash check

```bash
python3 scripts/check_dashes.py
```

Tracked text files must not gain an en dash (U+2013), an em dash (U+2014), or a minus sign (U+2212). Use a plain hyphen, a comma, or the word "to". When the app has to show or parse one of these characters, write it as an escape such as `\u2013` in C#. Lines that already had one are counted per file in `scripts/dash-baseline.txt`. Lower a count when you remove one, and do not raise it.

### MCP server

```bash
dotnet run --project src/TermOrganize.Mcp/TermOrganize.Mcp.csproj -- --help
```

`--help` prints usage and exits. Leave it off to serve MCP on stdin and stdout. Pass `--data-file` or `--read-only` as described in [docs/MCP.md](docs/MCP.md).

### Windows app

The window runs on Windows 10 version 2004 (build 19041) or later. It does not run on Linux.

On Windows, this is the unpackaged publish from `.github/workflows/windows.yml`:

```powershell
dotnet publish src/TermOrganize.App/TermOrganize.App.csproj -c Release -p:Platform=x64 -p:RuntimeIdentifier=win-x64 -p:SelfContained=true -p:WindowsAppSDKSelfContained=true -p:WindowsAppSdkBootstrapInitialize=false -p:WindowsPackageType=None -p:GenerateAppxPackageOnBuild=false -p:AppxPackageSigningEnabled=false -p:EnableMsixTooling=true -o artifacts/unpackaged
```

Run `artifacts\unpackaged\TermOrganize.App.exe`. An unpackaged launch registers `termorganize://`, `neuclasssearch://`, and PDF Open With for the current user.

[Windows CI](.github/workflows/windows.yml) runs the Python checks, dash guard, both .NET test projects, and an x64 compile check on Linux. Both architectures go through unsigned and test-signed package checks. The x64 runner also installs the test MSIX, checks package registration and runs a screenshot sweep and live Banner self-test on the unpackaged app. ARM64 is compiled and inspected without running it.

The separate `.github/workflows/smoke.yml` checks that the unpackaged x64 publish contains `Catalog/term-202730.json.gz`. It copies the publish to the runner's temporary directory and runs the offline smoke suite there, outside the checkout. The `release-smoke` artifact includes only `smoke.log`, `stdout.txt` and `stderr.txt` from the explicit-directory run.

Download `term-organize-windows` for x64 or `term-organize-windows-arm64` for ARM64. Each artifact includes an app MSIX, a matching Windows App Runtime MSIX and a portable ZIP. Extract the ZIP and run `TermOrganize.App.exe`. Both formats include .NET. The portable build also includes the Windows App Runtime.

The [tag workflow](.github/workflows/release.yml) reuses those jobs. It prepares a GitHub draft only after production signing and verification succeed. An unsigned tag build stays in Actions. It does not produce an installable signed app MSIX.

To run app checks locally on Windows, pass one of these options to `TermOrganize.App.exe`.

- `--smoke <dir>` runs the offline suite with bundled course data and a synthetic plan. It checks first launch, cache selection, search, adding a course, schedule generation, ICS and JSON export, and local folder sync. Each run creates a fresh GUID subdirectory for its data and replaces `smoke.log` at the root. Omitting the directory or passing an empty value uses `%TEMP%\term-organize-smoke`. A successful run ends the log with `SMOKE OK` and exits with code 0.
- `--selftest <dir>` runs the live self-test. It needs network access to Banner class search and writes `selftest.log`.
- `--screenshot-sweep <dir>` captures UI screenshots.

### Verify a Windows build

Extract the CI artifact into `artifacts/installer`, leaving the portable ZIP intact. From the same source revision, use a Python 3.12 virtual environment and run the following commands. Substitute `arm64` for an ARM64 download.

```bash
python -m pip install --only-binary=:all: -r scripts/packaging-requirements.txt
python -B -m unittest discover -s scripts -p "test_*.py"
python -B scripts/check_package.py x64 artifacts/installer
```

The checker reads both archives without installing anything. It compares the generated MSIX and executable identities, architecture, framework dependency, icon resources, license files and unofficial notice. The package name `TermOrganize` and publisher `CN=Term Organize` determine the [data path used by the MCP server](docs/MCP.md). Keep the version in `TermOrganize.App.csproj`, `Package.appxmanifest` and `app.manifest` in sync.

Both formats include `LICENSE`, `NOTICE.md` and the `Licenses` folder. MSBuild copies notices from the selected .NET, Windows App SDK, WebView2 and System.Drawing.Common packages. When updating PdfPig or H.NotifyIcon, refresh the checked-in notices from the source revision recorded in the NuGet package. When the Windows SDK projection changes, check the [SDK terms](https://aka.ms/WinSDKLicenseURL) and the MIT license from the Microsoft.Windows.CsWinRT package matching `WinRT.Runtime.dll`.

The Windows icons use the original schedule and lens drawing in `Assets/TermOrganize.svg`. To rebuild the PNGs and ICO, run `scripts/render-icons.sh` with FFmpeg and librsvg.

### Compile check on Linux

```bash
dotnet build src/TermOrganize.App/TermOrganize.App.csproj -p:EnableWindowsTargeting=true -p:Platform=x64
```

This compiles the shell's C# against the Windows App SDK reference assemblies. The XAML compiler does not run, and the output is not a program you can start. Without `-p:EnableWindowsTargeting=true`, a build of the app project on Linux or macOS is an empty stub and does not compile the window.

## License

Term Organize is free software under the GNU Affero General Public License v3.0 only (`AGPL-3.0-only`). You can redistribute it and change it. There is no warranty. The full text is [LICENSE](LICENSE).

Portions of the Banner client, requisite parsing, and schedule generation are derived from [SearchNEU](https://github.com/sandboxnu/searchneu), Copyright (C) Sandbox at Northeastern University and the SearchNEU contributors, also under the AGPL-3.0. Copyright, the upstream revision, and third-party notices are in [NOTICE.md](NOTICE.md).

How each Swift area was carried over is in [PARITY.md](PARITY.md). The logic is `src/TermOrganize.Core` (.NET 9). The WinUI 3 shell is `src/TermOrganize.App`. The MCP server is `src/TermOrganize.Mcp`.
