# Changelog

All notable changes to this package are documented here.
This project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.1.0] - 2026-07-28
### Added
- **Automatic update checks.** The package asks the GitHub releases API whether a newer version
  exists (once every 24 h by default, machine-wide rather than per project) and, when it finds one,
  downloads it into a staging folder next to the stats file. A banner in the window — plus a badge
  in its toolbar and a one-off console message — offers to install it.
- **One-click install** for embedded, local and drop-in copies: the files being replaced are backed
  up first, then Unity recompiles. Git/registry installs are handed to the Package Manager instead
  of being overwritten, since it owns those files.
- New settings: *Check for updates automatically*, *Download updates automatically*, and the check
  interval. A **Check now** button and `Window ▸ Udler ▸ Check for Wait Tracker Updates` cover
  manual checks; **Skip** silences a version until a newer one appears.
- The window footer now shows the running version and how this copy was installed.

### Fixed
- The Editor assembly failed to compile: `GetAllRecordsLive` captured its `out` parameter inside a
  `List.FindIndex` lambda, which C# forbids (CS1628).

## [1.0.0] - 2026-07-28
Initial public release.

### Added
- Event-driven tracking of script compilation (`CompilationPipeline`) and domain reloads
  (`AssemblyReloadEvents`).
- Generic main-thread stall detection for asset imports, shader compiles, and other freezes.
- Active dev-time tracking with idle cutoff and optional focus gating.
- Per-project and global (cross-project) totals, plus "% of dev time spent waiting".
- **Daily breakdown**: wait/dev time is also recorded per local calendar day, per project. The
  window shows the most recent 30 days with an inline breakdown bar. The "today" record is cached
  and only re-resolved when the day rolls over, so the per-frame hot path stays allocation-free.
- **CSV export**: two buttons in the window — *Projects summary* (one row per project) and *Daily
  breakdown* (one row per project per day). Numbers are written in seconds using invariant culture
  so the files open cleanly regardless of the machine's locale.
- Single user-global JSON store with stable per-project GUID identity; multi-instance safe.
- Editor dashboard window (`Window ▸ Udler ▸ Wait Tracker`) with live counters, a stacked breakdown
  bar, a per-project table, and settings.

[1.1.0]: https://github.com/OleksandrShabaldas/udler-wait-tracker/releases/tag/v1.1.0
[1.0.0]: https://github.com/OleksandrShabaldas/udler-wait-tracker/releases/tag/v1.0.0
