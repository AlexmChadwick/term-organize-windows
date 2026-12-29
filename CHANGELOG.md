# Changelog

Term Organize for Windows is unofficial and is not affiliated with Northeastern University or Sandbox.

## 1.1.0 (unreleased)

Changes since the 1.1.0 release candidates.

### Course search and seats

- Filter sections by meeting days and times, credits, class type and instruction method. See CPS restrictions and course requisites alongside the results.
- Count a waitlisted section as full even when Banner reports a free seat. Show waitlist size and available places separately.
- Recover from an unreadable local catalog and keep a known course description if a live refresh fails.

### Schedules and degree plans

- Choose variable credits within the listed range. Keep pins on the correct schedule row after a sync and explain overlapping sections and tight walks.
- Show repeat attempts and reverse prerequisite links. Check degree credits, requirements and substitutions when planning future terms.
- Leave student details out of printed plans and omit them from PDF exports by default. Full data backups still include any locally saved details.
- Export recurring meetings to iCalendar. The local MCP server also supports course level filters and variable credits.

### Windows distribution

- Build x64 and ARM64 MSIX packages and portable ZIPs with .NET included. Ship the matching Windows App Runtime separately for MSIX installs and include it in the portable ZIP.
- Include the app artwork, license and dependency notices in both formats. Verify the package identity, runtime and executable metadata in CI.
- Separate disposable CI signing from release signing and generate SHA-256 checksums for downloads.

See the [release notes draft](docs/RELEASE_NOTES_1.1.0.md) for install instructions.
