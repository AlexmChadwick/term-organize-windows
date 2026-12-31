# Term Organize for Windows

> **Unofficial.** Term Organize is not affiliated with, endorsed by, or sponsored by Northeastern University or Sandbox.

A Windows desktop app for searching Northeastern University courses, building a class schedule, planning a degree, and watching seats. This repository is the C# and WinUI port of the [Mac and iPhone app](https://github.com/AlexmChadwick/Northeastern-Term-Organize). Course information is copyright Northeastern University and is not covered by the license below.

The window has one sidebar: Search, Subjects, Saved, Professors, Free Rooms, Schedules, Degree Plans, and Watchlist. The term picker is in the title bar. The unofficial-status line stays along the bottom. Closing the window leaves the app in the tray. Exit on the tray menu quits. The tray flyout is Up Next. Light and dark themes use Fluent styling, and a Mica backdrop when Windows provides one.

## What it does

**Search.** The box takes a course, a professor, or a 5-digit CRN. The filter is All, Undergrad, or Grad, and the choice is saved with your settings. Undergrad is a course number below 5000. Grad is 5000 and up. The filter row also has open seats, honors, no prerequisites, no corequisites, subject, NUpath, level, and campus. All filters adds credits, instruction, class type, meeting days, and start and end times.

**CPS restriction.** When every loaded section of a course is limited to College of Professional Studies students, the course is marked "Restricted to CPS (College of Professional Studies) students". A mix of CPS-only and open sections says "Some sections are CPS only". The note shows on search results and on degree-plan and schedule rows.

**Seats.** A section with anyone on the waitlist is not open: a freed seat goes to the waitlist first, so the open count is zero while the waitlist count is above zero. The seat line is "Full" when no seats remain and a capacity is listed, "N seats" when no capacity is listed, and otherwise "N of M open". When a waitlist exists it adds the size, "Waitlist 7/10", or "Waitlist 7" when Banner sends a count and no capacity. The spoken seat line says "N of M seats open" with a listed capacity or "N seats open" (singular "1 seat open") when capacity is unknown. With unknown capacity, no remaining seats, and no queue, it says "No seat limit listed". A queue takes priority when seats remain or capacity is unknown, yielding "Waitlist, N of M spots taken" or "Waitlist, N waiting". With a listed capacity and no remaining seats, it says "Full", adding open waitlist spots when the waitlist capacity is listed or the number waiting when only the count is available.

A watch row's detail says "N of M open" or "N open" for Open status, "Full" for Full status, and "No longer listed" for Missing status. For Waitlist status it shows the number of waitlist spots open, prefixed with "Full · " if no seats remain, or "Waitlist full" if there are no waitlist spots.

**Schedules.** Generate a week from the courses on a plan, with filters for full sections, honors, online, minimum seats, campus, and a free day. The page can copy CRNs, print, export an image, write an `.ics` file to the desktop, or add the meetings to a Windows calendar named Term Organize. If Calendar refuses the events, the app writes the `.ics` file instead. A variable-credit course has a credit box. The value has to be a whole number inside Banner's range. A blank choice uses the catalog default when that default is inside the range, otherwise the low end.

**Degree plans.** Add terms and courses, import a degree-audit PDF, and audit the plan against the requirements for a catalog year, program, and concentration. The requirements pane covers the requirement tree, substitutions, petitions, and waivers. Ctrl+E on this page writes `degree-plan.pdf` to the desktop. Variable-credit rows use the same credit box as schedules. If the plan has a student name or ID, the export asks whether to include them. That box starts unchecked. Printing always leaves them out.

**Watchlist.** Each section has "Watch seats". The watchlist can notify this PC when a seat opens, and, if you turn it on, when a waitlist spot opens. A scheduled check can keep running after you quit. No account is involved.

**Lists.** Search, professor, and watchlist results are single-selection tables. Arrow keys stay in the list and move the selection. Double-click opens the row. On Search and the watchlist, selecting a row also fills the detail pane.

**MCP server.** `src/TermOrganize.Mcp` is a local stdio server (protocol `2025-06-18`) for the bundled catalogs and the degree plans in `UserData.json`. It does not open a network connection. `search_courses` takes the same All / Undergrad / Grad split (`all`, `undergrad`, `grad`). Tool names, JSON shapes, and editor snippets are in [docs/MCP.md](docs/MCP.md).

## Instructor emails and privacy

Instructor emails are kept only when the domain is exactly `northeastern.edu` or `neu.edu`. The check is case-insensitive, and the value has to be one whole ASCII address. Anything else is dropped, not trimmed into a different address.

That drops subdomains (`husky.neu.edu`, `coe.neu.edu`, `ece.northeastern.edu`), lookalikes (`northeastern.edu.example.org`, `neu.edu.evil.com`, a fullwidth character, a trailing dot), and obfuscated or malformed text (`mailto:`, a zero-width character, a string that is not an address). The same filter runs when a live Banner response is read, when a catalog file is loaded or saved, and when the MCP server returns an instructor.

The app does not collect student personal data. There is no account, no analytics, and no tracking. It requests public course data from Northeastern's Banner class search at `nubanner.neu.edu`, and degree requirements from the public catalog at `catalog.northeastern.edu`. A degree-audit PDF you choose to import can contain a student name and ID. Those two fields stay in the local data file on this PC. A synced copy of the plan leaves them out, the MCP server does not return them, a degree-plan PDF includes them only when you check that box during the export, and printing leaves them out. Exporting your data from Settings writes the whole data file, including those two fields.

## Your data

Plans, the watchlist, saved courses, and settings are `%LOCALAPPDATA%\TermOrganize\UserData.json`. Settings can export and import that file. An MSIX install virtualizes `LocalApplicationData`; the path the MCP server uses is described in [docs/MCP.md](docs/MCP.md).

Bundled catalogs are Fall 2026 (`term-202710`, gzip and the Mac LZFSE `.catalog`) and Spring 2027 (`term-202730.json.gz`). The loader reads gzip before `.catalog`. A fresh launch opens the newest bundled term. Live sections come from `nubanner.neu.edu`.

## Keyboard

Ctrl+1 through Ctrl+8 switch the sidebar, in the order listed above. Ctrl+N new schedule, Ctrl+Shift+N new degree plan, Ctrl+O import a degree-audit PDF, Ctrl+E export, Ctrl+P print, Ctrl+R reload the term, Ctrl+, settings, Alt+Ctrl+0 show or hide the sidebar.

Free Rooms uses buttons for room rows and day-view classes. Use Tab to move between controls and Enter to select a room or open a course. Use the left and right arrow keys on a focused pane divider to resize the panes. Reordering courses inside a degree plan is still drag only.

## Accessibility

The shell uses Windows scheme colors in high contrast. WinUI text scaling is enabled for common controls. Calendar blocks, room tracks and hour labels keep fixed text sizes to fit their canvas positions.

The Windows screenshot sweep requests 1440x900 and 800x900 windows in light and dark themes. The PNG dimensions depend on the rendered client area. Each Free Rooms capture must contain a room row and both pane dividers. The audit checks automation peer names and `IsTabStop` on marked controls, including day blocks when present. These checks alone cannot establish whether a control is enabled, receives focus or responds to a key.

Core tests check fallback color ratios, composited time markers and selected XAML settings. The sweep checks navigation, caption and room colors with simulated schemes. A separate Free Rooms check uses programmatic focus, automation invocation and simulated minute ticks. It focuses an early class, an evening class and then the early class again, checking vertical scrolling in both directions and the course requested by the evening button. Live Narrator speech, physical keyboard traversal, Windows contrast scheme rendering and large text layout still need manual checks.

## Build, test, and run

You need the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0).

### Tests

Both projects target `net9.0` and do not need Windows:

```bash
dotnet test tests/TermOrganize.Core.Tests/TermOrganize.Core.Tests.csproj
dotnet test tests/TermOrganize.Mcp.Tests/TermOrganize.Mcp.Tests.csproj
```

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

No release has been published yet.

On branch pushes and pull requests, `.github/workflows/windows.yml` runs the dash check, the Core tests (excluding `LiveBanner`) and the MCP tests, uploads the x64 MSIX and portable zip in the `term-organize-windows` artifact, captures UI screenshots, and runs the app self-test against live class search. For the portable build, extract `TermOrganize-win-x64.zip` and run `TermOrganize.App.exe`. CI signs the MSIX with a generated self-signed certificate. The artifact does not include a separate certificate to install. To sideload the CI MSIX, Windows must allow sideloading and trust that run's signing certificate.

On `v*` tag pushes, `.github/workflows/release.yml` creates a draft release. Verify the files you receive against the SHA-256 hashes in `SHA256SUMS`. The draft zip is unsigned. The `TermOrganize.App.exe` inside it is signed with the test certificate. Extract the zip and run the executable. Windows SmartScreen may warn when you run it.

To sideload the draft MSIX, Windows must allow sideloading and trust the test certificate. Put `TermOrganize-Test.cer`, the matching Windows App Runtime and app MSIX packages, and `install-test-cert.ps1` in one folder. Run the script in PowerShell as Administrator to trust the test certificate and install both packages.

To run the app checks locally on Windows, pass `--selftest <dir>` to `TermOrganize.App.exe` for the smoke test or `--screenshot-sweep <dir>` to capture UI screenshots.

### Compile check on Linux

```bash
dotnet build src/TermOrganize.App/TermOrganize.App.csproj -p:EnableWindowsTargeting=true -p:Platform=x64
```

This compiles the shell's C# against the Windows App SDK reference assemblies. The XAML compiler does not run, and the output is not a program you can start. Without `-p:EnableWindowsTargeting=true`, a build of the app project on Linux or macOS is an empty stub and does not compile the window.

## License

Term Organize is free software under the GNU Affero General Public License v3.0 only (`AGPL-3.0-only`). You can redistribute it and change it. There is no warranty. The full text is [LICENSE](LICENSE).

Portions of the Banner client, requisite parsing, and schedule generation are derived from [SearchNEU](https://github.com/sandboxnu/searchneu), Copyright (C) Sandbox at Northeastern University and the SearchNEU contributors, also under the AGPL-3.0. Copyright, the upstream revision, and third-party notices are in [NOTICE.md](NOTICE.md).

How each Swift area was carried over is in [PARITY.md](PARITY.md). The logic is `src/TermOrganize.Core` (.NET 9). The WinUI 3 shell is `src/TermOrganize.App`. The MCP server is `src/TermOrganize.Mcp`.
