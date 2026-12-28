# Notice

**Term Organize** is an unofficial iPhone, iPad, Mac, and Windows app for searching Northeastern
University courses, building class schedules, planning degrees, and getting seat alerts.

Copyright (C) 2026 Term Organize contributors. Source code:
<https://github.com/AlexmChadwick/Northeastern-Term-Organize>.

This program is free software: you can redistribute it and/or modify it under the terms
of the GNU Affero General Public License as published by the Free Software Foundation,
version 3 (SPDX: `AGPL-3.0-only`).

This program is distributed in the hope that it will be useful, but **WITHOUT ANY
WARRANTY**; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A
PARTICULAR PURPOSE. See the GNU Affero General Public License for more details. The full
license text is in [`LICENSE`](LICENSE); the same text ships inside the app and can be read
under **Settings › Acknowledgements & Licenses** (on Windows, the License and Third-party
notices sections of Settings).

If you distribute this app (for example through TestFlight or the App Store) you must make
its complete corresponding source code available to recipients under the same license
(AGPL-3.0 §6). Before distributing, set `LegalText.sourceCodeURL`
(`NEUClassSearch/Logic/Settings/LegalText.swift`) to where the source can be downloaded;
the app's About and Licenses screens then show that link in their source-code offer. Note
that app-store terms may impose restrictions that conflict with the AGPL; only the
copyright holders (including SearchNEU's) can grant an exception for their code.

## Based on SearchNEU

This app is a modified work based on **SearchNEU**, <https://github.com/sandboxnu/searchneu>,
Copyright (C) Sandbox at Northeastern University and the SearchNEU contributors, licensed
under the GNU Affero General Public License v3. Upstream revision consulted:
`3ffa0f2402054ffe1115178b92bb3b99da1bdcba` (2026-09-30).

The following parts were ported from SearchNEU's TypeScript sources to Swift and modified
on 2026-10-02 to 2026-10-05. Each file carries a notice naming its upstream source files, the upstream
copyright holder, the license, and the date and nature of the modification.

| This project | Derived from (SearchNEU) | Modifications |
| --- | --- | --- |
| `NEUClassSearch/Core/Banner/BannerParsers.swift` | `packages/scraper/src/generate/steps/reqs.ts` (`parsePrereqs`, `parseCoreqs`), `packages/scraper/src/generate/steps/courseNames.ts` | Ported to Swift; tolerant of unknown subjects and score-less tests; college/department parsing added |
| `NEUClassSearch/Core/Banner/CatalogBuilder.swift` | `packages/scraper/src/generate/marshall.ts` (`arrangeCourses`) | Ported to Swift; merge logic for on-device refreshes added |
| `NEUClassSearch/Core/Banner/BannerClient.swift` | `packages/scraper/src/generate/endpoints.ts`, `packages/scraper/src/generate/fetch.ts`, `packages/scraper/src/generate/steps/sections.ts`, `packages/scraper/src/generate/steps/terms.ts`, `packages/scraper/src/generate/steps/campuses.ts` | Endpoint usage, cookie-pool and retry approach re-implemented with URLSession (smaller session pool); per-course live refresh, attribute lookups and course-detail merging added |
| `NEUClassSearch/Core/Banner/BannerModels.swift` | `packages/scraper/src/schemas/banner/*.ts`, `packages/scraper/src/generate/marshall.ts` (`parseMeetingTimes`) | Lenient Decodable models; meeting times converted to minutes after midnight and dates to ISO format |
| `NEUClassSearch/Core/Models/Requisite.swift` | `packages/scraper/src/types.ts`, `packages/scraper/src/generate/steps/reqs.ts` (`getAllPrereqsForSingleCourse`, `mergeSameConditionTypes`) | Requisite tree as a Swift enum; satisfaction checks, summary and compact Codable encoding added |
| `NEUClassSearch/Core/Models/TermCatalog.swift` | `packages/scraper/src/generate/steps/reqs.ts` (`populatePostReqs`) | `recomputePostreqs()` ported to Swift; postrequisites stored as a sorted course list |
| `Tools/CatalogSnapshot/main.swift` | `packages/scraper/src/generate/main.ts` | Same scrape flow, lower request concurrency, writes the app's catalog format |
| `NEUClassSearchiOS/Features/Course/RequisiteTreeView.swift` | `apps/searchneu/components/catalog/Requisites.tsx` | Reimplemented natively in SwiftUI |
| `NEUClassSearchMac/Catalog/MacRequisiteTreeView.swift` | `apps/searchneu/components/catalog/Requisites.tsx` | Reimplemented natively in SwiftUI for the Mac: courses are buttons that open course windows, with hover states and context menus |
| `NEUClassSearch/Logic/Schedule/ScheduleScoring.swift` | `apps/searchneu/lib/scheduler/binaryMeetingTime.ts`, `apps/searchneu/lib/scheduler/filters.ts` | Interval and measurement code ported to Swift (split out of the generator); scores weighted by the student's preferences added |
| `NEUClassSearch/Logic/Schedule/ScheduleGenerator.swift` | `apps/searchneu/lib/scheduler/generateSchedules.ts`, `apps/searchneu/lib/scheduler/binaryMeetingTime.ts`, `apps/searchneu/lib/scheduler/filters.ts` | Ported to Swift; odometer replaced by a depth-first search with forward checking, maximal optional-course combinations, scoring and sort options, sampling of very large search spaces |
| `NEUClassSearch/Logic/Watchlist/WatchlistComparison.swift` | `packages/scraper/src/update/main.ts` (seat-change rules) | Reimplemented as a pure function feeding on-device notifications instead of SMS |

The rest of the app (SwiftUI interface, widgets, storage, notifications, rooms, calendar
export) is original work released under the same license. Some of it was designed after
SearchNEU's features (notably the on-device search in
`NEUClassSearch/Services/SearchEngine.swift`, cf.
`apps/searchneu/lib/catalog/use-catalog-search.ts`, the course page and the rooms page),
but these are independent implementations, not translations of SearchNEU's code.

"SearchNEU" and "Sandbox" are names of their respective owners. This project is **not
affiliated with, endorsed by, or sponsored by Sandbox or Northeastern University**.

## Course data

Course, section, seat and instructor information is retrieved from Northeastern
University's public class search (<https://nubanner.neu.edu/StudentRegistrationSsb>), the
same source SearchNEU uses. Course titles, descriptions and other catalog content are
© Northeastern University. The bundled Fall 2026 snapshot
(`NEUClassSearch/Resources/Catalog/term-202710.catalog`, and on Windows
`src/TermOrganize.Core/Catalog/term-202710.catalog` plus `term-202710.json.gz`) was generated
on 2026-10-03 with `Tools/build-catalog-snapshot.sh`. The Windows app also bundles a
Spring 2027 snapshot (`src/TermOrganize.Core/Catalog/term-202730.json.gz`), generated on
2026-10-20. The snapshots include the instructor names Northeastern's class search published for
those terms. In the snapshots in this repository, instructor email addresses are kept only when
the domain is exactly `northeastern.edu` or `neu.edu`. Other addresses were removed. This data
belongs to Northeastern University and the people named in it, and is **not** covered by this
project's AGPL license grant. "Northeastern University" and "NUpath" are used only
descriptively; no Northeastern logos or other marks are included.

SearchNEU's separate cache repository (`sandboxnu/searchneu-cache`) was **not** used or
redistributed, because it does not carry a license.

Degree requirements are read on the device from Northeastern's public academic catalog
(<https://catalog.northeastern.edu>) for the catalog year and program the user picks, and kept
on the device. Like the class search data, catalog content is © Northeastern University; none
of it is bundled with the app, and it is shown only to the user who looked it up.

### Degree audit plans

The degree plan importer reads, and the exporter reproduces, the text layout of the PDF that
Northeastern's degree audit planner creates with *View Plan* (header fields, “Completed
Courses”, semester headings and course lines, on A4 pages in Helvetica). The layout was
reimplemented from a sample export; no code, templates or other material from the degree
audit system are included, and the PDF library that system uses is not used here (exports
are drawn with Apple's UIKit). Imported plans stay on the device.

## Windows version (2026-10-13)

This tree is a modified work of Term Organize: the same program, reimplemented for Windows
in C# / .NET 9 (WinUI 3) on 2026-10-13. Under AGPL-3.0 §5, the modification is this Windows
desktop app. The Mac and iPhone sources it was ported from remain at
<https://github.com/AlexmChadwick/Northeastern-Term-Organize>. The complete corresponding
source for a Windows build is this repository,
<https://github.com/AlexmChadwick/term-organize-windows>.

The SearchNEU-derived logic listed above was ported again, from the Swift sources into
`src/TermOrganize.Core`, on 2026-10-13. The behavior of those ports is covered by the xUnit
tests. The Windows interface (`src/TermOrganize.App`) is original work under the same license.
It is **not affiliated with, endorsed by, or sponsored by Sandbox or Northeastern University**.

On Windows, degree-plan PDFs are drawn by this project's own PDF writer (the text layout of
Northeastern's *View Plan* export). [PdfPig](https://github.com/UglyToad/PdfPig) (Apache-2.0)
is used only to read text back out of imported and exported PDFs. The Windows App SDK and
[H.NotifyIcon.WinUI](https://github.com/HavenDV/H.NotifyIcon) (MIT) provide the window, toasts,
and tray icon. None of Northeastern's degree-audit code, templates, or PDF library is included.

The preference sentence is parsed on the device by a deterministic parser. Nothing typed into
it is sent to a model. iCloud is not used; schedules and plans stay in a local JSON file that
can be exported and imported.

Course data is still © Northeastern University and is **not** covered by the AGPL grant. The
bundled Fall 2026 snapshot is `src/TermOrganize.Core/Catalog/term-202710.catalog` (LZFSE, the
Mac format) and `term-202710.json.gz`. The bundled Spring 2027 snapshot is
`term-202730.json.gz`. `term-202730.catalog` is a test fixture and is not copied into the app.

## Third-party software

The Apple app uses only Apple system frameworks (such as SwiftUI, WidgetKit, EventKit,
UserNotifications, BackgroundTasks, AppIntents, CoreSpotlight, CloudKit, FoundationModels,
NaturalLanguage, PDFKit, UniformTypeIdentifiers and Foundation). Apple Intelligence
(FoundationModels) runs on the device; nothing typed into the schedule description is sent
anywhere. SF Symbols are used in the Apple interface under Apple's terms; the app icon is an
original vector drawing and does not use SF Symbols.

The Windows build adds the NuGet packages listed below, at the versions pinned in the
project files. The MSIX package and the portable zip bundle the app rows; the MCP server
rows ship when `src/TermOrganize.Mcp` is published. Full license texts are reproduced in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), which also ships inside the app package
next to the executable and can be read in the app under **Settings › Third-party notices**.

| Package | Version | License | Copyright | Where it ships |
| --- | --- | --- | --- | --- |
| [PdfPig](https://github.com/UglyToad/PdfPig) | 0.1.16 | Apache-2.0 | UglyToad and the PdfPig contributors | Windows app and MCP server (PDF text extraction) |
| [H.NotifyIcon.WinUI](https://github.com/HavenDV/H.NotifyIcon), H.NotifyIcon, H.GeneratedIcons.System.Drawing | 2.3.2 | MIT | Copyright (c) 2020 havendv | Windows app (tray icon and toasts; the last two are transitive) |
| [Microsoft.WindowsAppSDK](https://github.com/microsoft/WindowsAppSDK) and its Base, Foundation, WinUI, Runtime, DWrite, ML, AI, InteractiveExperiences and Widgets packages | 1.8.260921001 (satellite versions vary) | Microsoft Software License Terms; the terms declare the binplaced files distributable code | © Microsoft Corporation | Windows app (window, toasts, background tasks); the self-contained zip bundles the runtime |
| [Microsoft.Web.WebView2](https://aka.ms/webview) | 1.0.3179.45 | BSD-3-Clause | © Microsoft Corporation | Windows app (transitive through the Windows App SDK; its build targets copy the loader DLL into the output) |
| System.Drawing.Common, Microsoft.Win32.SystemEvents, System.Collections.Immutable, System.Reflection.Metadata | 9.0.1 | MIT | © Microsoft Corporation and .NET Foundation contributors | Windows app (transitive) |
| System.Numerics.Tensors | 9.0.0 | MIT | © Microsoft Corporation and .NET Foundation contributors | Windows app (transitive) |
| [ModelContextProtocol](https://github.com/modelcontextprotocol/csharp-sdk) and ModelContextProtocol.Core | 2.2.0 | Apache-2.0 | © Model Context Protocol, a Series of LF Projects, LLC | MCP server |
| [Microsoft.Extensions.Hosting](https://dot.net/) and its transitive Microsoft.Extensions and System packages (Caching, Configuration, DependencyInjection, Diagnostics, FileProviders, FileSystemGlobbing, Hosting.Abstractions, Logging, Options, Primitives and others, plus System.IO.Pipelines, System.Net.ServerSentEvents, System.Text.Json, System.Text.Encodings.Web, System.Diagnostics.DiagnosticSource, System.Diagnostics.EventLog) | 10.0.10, except Microsoft.Extensions.AI.Abstractions 10.8.3 | MIT | © Microsoft Corporation and .NET Foundation contributors | MCP server |
| [Microsoft.Windows.SDK.BuildTools](https://aka.ms/WinSDKProjectURL) and Microsoft.Windows.SDK.BuildTools.MSIX | 10.0.26100.7705 and 1.7.20250829.1 | Windows SDK license | © Microsoft Corporation | Build tooling only (makepri, makeappx); not shipped |

The test projects also reference xunit 2.9.3, xunit.runner.visualstudio 3.1.4 and
xunit.analyzers 1.18.0 (Apache-2.0, Copyright (c) .NET Foundation), Xunit.SkippableFact
1.5.85 and Validation 2.6.68 (MS-PL, © Andrew Arnott), Microsoft.NET.Test.Sdk 17.14.1 and
Microsoft.CodeCoverage 17.14.1 (MIT, © Microsoft Corporation), and Newtonsoft.Json 13.0.3
(MIT, Copyright © James Newton-King 2008). These are used only to build and run the tests;
they are not shipped in the app or the MCP server.

The SearchNEU-derived code listed above is the only SearchNEU code. The managed LZFSE
decoder in `src/TermOrganize.Core/Catalog/LzfseDecoder.cs` follows the block format of
[lzfse](https://github.com/lzfse/lzfse) (BSD-3-Clause, Copyright (c) 2015-2016, Apple Inc.);
its license text is reproduced in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
