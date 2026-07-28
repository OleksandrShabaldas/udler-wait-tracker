# Changelog

All notable changes to this package are documented here.
This project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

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

[1.0.0]: https://github.com/OleksandrShabaldas/udler-wait-tracker/releases/tag/v1.0.0
