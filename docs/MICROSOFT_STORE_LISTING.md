# Microsoft Store listing draft for Windows 1.1.0

## Product name

Term Organize

## Short description

Search courses and plan a week on Windows. Term Organize is unofficial and is not affiliated with Northeastern University or Sandbox.

## Description

Term Organize is an unofficial course planner. It is not affiliated with, endorsed by, or sponsored by Northeastern University or Sandbox.

Find a course by number, professor or CRN. Compare meeting times and locations, pin the sections you want and see which combinations fit. Save schedules and export meetings to your calendar.

Plan a degree one term at a time. Review prerequisites, check credit ranges and see how courses fit your requirements. You can import a degree audit PDF on your PC or start with an empty plan.

The Fall 2026 and Spring 2027 catalogs work offline. Live availability, seat checks and public degree requirements need internet access. A watchlist can notify you about changes, but a notification does not reserve a seat. Confirm your plan and register through the university.

No account, analytics or tracking. Plans and settings are stored on this device. Imported audits can contain personal details. Keep backups private and review what you export or sync.

Course information is copyright Northeastern University. The software is available under AGPL-3.0-only.

## Feature bullets

- Filter sections by days, times, campus, credits and open seats.
- Compare schedules and see conflicts before you register.
- Watch for open seats and waitlist places.
- Review degree plans and export a PDF or calendar file.

## What's new

Version 1.1.0 adds more search filters, clarifies waitlist availability and improves schedule conflict explanations. Printed degree plans omit student details. PDF exports leave them out by default.

## Listing fields for review

| Field | Proposed value |
| --- | --- |
| Language | English (United States) |
| Category | Education |
| Keywords | course search, class schedule, degree planner, prerequisites, calendar, watchlist |
| System | Windows desktop, build 19041 or later, x64 and ARM64 |
| Support | https://github.com/AlexmChadwick/term-organize-windows/issues |
| Source | https://github.com/AlexmChadwick/term-organize-windows |
| Privacy | Alex must approve a public policy URL. Start with the [repository privacy summary](../README.md#instructor-emails-and-privacy). |

## Certification notes for Alex

The desktop app uses WinUI 3 and requests `runFullTrust` for the desktop process, tray integration, file handling and local data access. It uses `internetClient` for public Banner listings and degree requirements. A user can enable scheduled seat checks. The package registers PDF handling, app links, a background task and a widget provider.

No sign-in is required. Launch the app, search the bundled catalog, save a course, open Schedules and create a plan. Check the unofficial notice at the bottom of the window. For screenshots use a clean profile, public catalog examples and empty plans. Review every image for personal information.

Keep this draft separate from the direct-download MSIX. Check the [Store readiness checklist](https://learn.microsoft.com/windows/apps/publish/store-readiness-checklist) and the [release checklist](RELEASE_CHECKLIST.md) before preparing a Store package.
