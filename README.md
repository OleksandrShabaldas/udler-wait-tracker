# Udler Wait Tracker

[![Unity](https://img.shields.io/badge/Unity-6000.0%2B-black?logo=unity)](https://unity.com/releases/editor/whats-new/6000.0.0)
[![Release](https://img.shields.io/github/v/release/OleksandrShabaldas/udler-wait-tracker?label=release)](https://github.com/OleksandrShabaldas/udler-wait-tracker/releases)
[![License](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE.md)
[![Editor only](https://img.shields.io/badge/build%20impact-none%20(Editor%20only)-brightgreen)](#performance)

**How much of your day does Unity spend making you wait?**

Every script compile, every domain reload, every asset import freeze — a few seconds each, a
hundred times a day. It never feels like much. Udler Wait Tracker measures it precisely and puts a
number on it: **per project**, **summed across every project you open**, **per calendar day**, and
as a **percentage of your active development time**.

Then you can act on it — split that god-assembly into asmdefs, turn off Domain Reload for Play
Mode, swap a slow importer — and watch the percentage actually go down.

```
 24.7%  waiting
 4h 12m lost of 17h 03m active

 ███████████░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░░
 ■ Compilation      2h 48m   ×412   worst 41.2 s
 ■ Domain reload    1h 02m   ×388   worst 12.9 s
 ■ Imports / other     22m   ×97    worst  8.4 s
```

---

## Table of contents

- [Install](#install)
- [Quick start](#quick-start)
- [What it measures](#what-it-measures)
- [The dashboard](#the-dashboard)
- [Settings](#settings)
- [Staying up to date](#staying-up-to-date)
- [Where the data lives](#where-the-data-lives)
- [CSV export](#csv-export)
- [How it stays accurate](#how-it-stays-accurate)
- [Performance](#performance)
- [Reducing your wait time](#reducing-your-wait-time)
- [FAQ](#faq)
- [Troubleshooting](#troubleshooting)
- [Uninstalling](#uninstalling)
- [Contributing](#contributing)
- [License](#license)

---

## Install

Requires **Unity 6 (6000.0 or newer)**. The package is Editor-only — it never ships in a build.

### A. Package Manager, from Git URL *(recommended — supports one-click updates)*

`Window ▸ Package Manager ▸ + ▸ Install package from git URL…` and paste:

```
https://github.com/OleksandrShabaldas/udler-wait-tracker.git
```

To pin a specific version, append the tag:

```
https://github.com/OleksandrShabaldas/udler-wait-tracker.git#v1.1.0
```

> Requires Git to be installed and on your `PATH` — Unity shells out to it.

### B. Embedded package

Download the latest [release](https://github.com/OleksandrShabaldas/udler-wait-tracker/releases)
zip and extract it so you end up with:

```
<YourProject>/Packages/com.udler.waittracker/
├── package.json
├── Editor/
└── …
```

Unity picks it up automatically as an embedded package. This is the easiest layout to modify —
edits are picked up live.

### C. Local package from disk

Extract the release zip anywhere outside the project, then
`Window ▸ Package Manager ▸ + ▸ Install package from disk…` and select its `package.json`.

### D. Drop-in *(no Package Manager at all)*

Copy the **`Editor`** folder anywhere under your project's `Assets/`, e.g.
`Assets/UdlerWaitTracker/Editor/`. The scripts live in an `Editor`-only assembly definition, so
they are still excluded from every build.

Then open **`Window ▸ Udler ▸ Wait Tracker`**.

---

## Quick start

1. Open **`Window ▸ Udler ▸ Wait Tracker`**.
2. Keep working. Numbers start at zero and fill in as you compile, enter Play Mode, and import.
3. Come back in a few days for a number that actually means something.

There is nothing to configure to get started — tracking runs whether or not the window is open.

---

## What it measures

| Bucket | How it is timed | Typical cause |
|---|---|---|
| **Compilation** | `CompilationPipeline.compilationStarted` → `compilationFinished` | You saved a script |
| **Domain reload** | `AssemblyReloadEvents.beforeAssemblyReload` → `afterAssemblyReload` | Post-compile reload, or entering Play Mode with *Reload Domain* on |
| **Imports / other** | Any other main-thread stall, detected as a gap in the editor update loop that is not a known compile or reload | Asset imports, shader/variant compiles, large scene or inspector operations, library reimports |
| **Active dev time** | Wall-clock time you are actively working, accumulated from update-loop deltas. Includes all of the wait time above. | — |

**Wait % = total wait ÷ active dev time.**

Because active dev time is the denominator *and* includes the freezes, the percentage is a real
fraction in `[0, 100]`: "of every hour I spend in Unity, this many minutes are spent staring at a
progress bar."

Every bucket is recorded three ways at once:

- **All-time, per project** — keyed by a stable project GUID, so it survives moving or renaming the
  project folder.
- **All-time, across every project** on the machine — one shared store, so the global total is real.
- **Per local calendar day, per project** — for the daily breakdown and trend analysis.

Each bucket also tracks its **count** (how many times it happened) and **worst case** (the single
longest freeze), because "2 hours across 400 compiles" and "2 hours across 3 catastrophic imports"
are very different problems.

---

## The dashboard

`Window ▸ Udler ▸ Wait Tracker`

| Section | What it shows |
|---|---|
| **This project** | Headline wait %, a stacked bar of compile/reload/other against dev time, and a row per bucket with total, count and worst case. |
| **Daily (this project)** | The most recent 30 days: date, waited, dev, wait %, and an inline stacked mini-bar. Older days are still stored — export CSV for the full history. |
| **All projects** | Global wait % and totals summed across every project the tracker has ever seen on this machine. |
| **Per project** | Sortable-by-wait table of every known project, current one highlighted. Hover a name for its last known path. |
| **Export** | Two CSV exports — see [CSV export](#csv-export). |
| **Settings** | Toggled from the toolbar. See [Settings](#settings). |

Toolbar actions:

- **Refresh** — re-read the store from disk (useful when another Unity instance has been writing).
- **Save now** — force an immediate flush.
- **Data folder** — reveal the JSON store in Explorer/Finder.
- **PAUSED** — shown in orange whenever tracking is disabled, so you never mistake a flat graph for
  a fast project.

The window repaints on `OnInspectorUpdate` (a few times per second) so live counters tick up while
it is open, and costs nothing while it is closed.

---

## Settings

Settings live in `EditorPrefs`, so they are **shared across every project on the machine** and
persist across editor restarts.

| Setting | Default | Meaning |
|---|---|---|
| **Tracking enabled** | `on` | Master switch. When off, the hot path early-outs on the first line and nothing is recorded. |
| **Detect import / other freezes** | `on` | Enables the generic main-thread stall detector. Turn off if you only care about compile/reload. |
| **Count dev time only when focused** | `on` | Only accrue *normal editing* time while the Unity window is focused. Freezes are always counted, focused or not. |
| **Stall threshold (s)** | `1.0` | An update-loop gap at or above this counts as a freeze rather than normal editing. Lower it to catch small hitches; raise it to only log the painful ones. |
| **Idle cutoff (s)** | `90` | A gap longer than this means you went for coffee — it counts as neither wait nor dev time. |
| **Save interval (s)** | `20` | How often stats flush to disk during normal work. A flush also happens before every domain reload, on focus loss, and on quit. |

Update-related settings are documented under [Staying up to date](#staying-up-to-date).

Two reset buttons — **Reset this project** and **Reset ALL projects** — both behind a confirmation
dialog.

---

## Staying up to date

The package checks for new releases itself. There is nothing to install and nothing to configure.

### What happens, in order

1. **Check** — roughly six seconds after a domain reload, and at most once every 24 h (configurable,
   machine-wide, so five open projects still make one request), it asks
   `api.github.com/repos/OleksandrShabaldas/udler-wait-tracker/releases/latest` for the newest tag
   and compares it against the version you are running.
2. **Download** — if a newer version exists, its files are fetched from the repository at that tag
   into a **staging folder**, never straight over your install:

   ```
   %LOCALAPPDATA%\Udler\WaitTracker\updates\<version>\
   ```

   A half-finished download therefore cannot leave the package broken; the staged copy is only
   marked usable once every file has landed.
3. **Notify** — a green banner appears at the top of the Wait Tracker window (and a badge in its
   toolbar, so a scrolled-down window still shows it), together with a single console message. The
   banner has the release notes inline.
4. **Install** — one click. Every file about to be replaced is copied to
   `…\updates\backup-<version>-<timestamp>\` first, then the new files are written and Unity
   recompiles.

Installing is deliberately **not** automatic: it rewrites the very assembly that is running and
forces a domain reload, which is not something a tool should do to you mid-thought.

### Per install method

| Install method | What the updater does |
|---|---|
| Embedded package (`Packages/…`) | Installs in place, then `Client.Resolve()` + `AssetDatabase.Refresh()`. |
| Local package (`file:` path) | Same as embedded. |
| Git URL / registry | These live in Unity's read-only package cache, so the files are never touched. The banner offers **Update via Package Manager**, which re-adds the package pinned to the new tag. |
| Drop-in under `Assets/` | Installs in place, but only files under `Editor/` — nothing else is written into your `Assets` tree. |

### Settings

| Setting | Default | Meaning |
|---|---|---|
| **Check for updates automatically** | `on` | Turn off and nothing ever leaves your machine. |
| **Download updates automatically** | `on` | Off means the banner offers a **Download** button instead of fetching immediately. |
| **Check every (hours)** | `24` | Minimum interval between automatic checks (1–168 h). |

Also available: a **Check now** button next to those settings, and
**`Window ▸ Udler ▸ Check for Wait Tracker Updates`**. **Skip** on the banner silences a particular
version until a newer one appears.

### What is sent

Nothing. The check is an unauthenticated `GET` to the public GitHub API — no identifiers, no
telemetry, no stats. The only thing GitHub learns is that some machine asked for the latest release
number, which is exactly what happens when you open the releases page in a browser.

Checks are skipped entirely in batch mode, so CI builds never make network calls.

If GitHub rate-limits the request (60/hour per IP, unauthenticated) the updater says so and backs
off — it does not retry in a loop.

---

## Where the data lives

One JSON file, stored **outside any project**, which is what makes cross-project totals possible:

| Platform | Path |
|---|---|
| Windows | `%LOCALAPPDATA%\Udler\WaitTracker\projects.json` |
| macOS | `~/Library/Application Support/Udler/WaitTracker/projects.json` |
| Linux | `~/.local/share/Udler/WaitTracker/projects.json` |

If the platform's local-app-data folder cannot be resolved, it falls back to `~/.udler/…`.

The shape is stable and easy to parse yourself:

```jsonc
{
  "schema": 1,
  "projects": [
    {
      "projectId": "8f14e45fceea167a5a36dedd4bea2543",  // stable GUID
      "projectName": "MyGame",
      "projectPath": "D:/Work/MyGame",                  // last known location
      "firstSeenUnix": 1751750000,
      "lastSeenUnix":  1751840000,
      "sessionCount": 42,

      "compileSeconds": 10123.4, "compileCount": 412, "compileLongest": 41.2,
      "reloadSeconds":   3721.0, "reloadCount":  388, "reloadLongest":  12.9,
      "otherSeconds":    1320.5, "otherCount":    97, "otherLongest":    8.4,
      "devSeconds":     61380.0,

      "days": [
        { "date": "2026-07-05",
          "compileSeconds": 812.3, "compileCount": 31,
          "reloadSeconds":  240.1, "reloadCount":  29,
          "otherSeconds":    61.0, "otherCount":    4,
          "devSeconds":    9100.7 }
      ]
    }
  ]
}
```

### Project identity

Each project gets a small id file at:

```
<YourProject>/ProjectSettings/UdlerWaitTracker.projectid
```

It contains a single GUID. That is what keys the project's stats, so renaming or moving the project
folder does not orphan its history. Committing it or adding it to `.gitignore` are both reasonable:

- **Commit it** — the whole team shares one project identity. Note that stats are still per machine;
  this only means everyone's local stats are filed under the same project id.
- **Ignore it** — each machine invents its own id on first run.

If the file cannot be written (read-only checkout, permissions), the tracker falls back to a
path-derived id and logs a single warning.

### Multiple Unity instances

Safe. Every flush re-reads the file from disk, replaces **only the current project's record**, and
writes back through a temp file + move, so a second editor running a different project cannot clobber
the first one's data or leave a half-written file behind.

---

## CSV export

Both exports write **seconds** using **invariant culture**, so the decimal separator is always `.`
and the files open cleanly in any locale's spreadsheet app.

**Projects summary** — one row per project:

```
Project,Path,First seen,Last seen,Sessions,Dev seconds,Wait seconds,Wait %,
Compile seconds,Compile count,Reload seconds,Reload count,Other seconds,Other count
```

**Daily breakdown** — one row per project per day:

```
Project,Date,Dev seconds,Wait seconds,Wait %,
Compile seconds,Compile count,Reload seconds,Reload count,Other seconds,Other count
```

Fields containing commas, quotes or newlines are properly RFC-4180 quoted.

---

## How it stays accurate

A domain reload wipes every static field in the editor's C# domain. Naively, that means the tracker
loses its own timer exactly when the thing it is trying to time happens. Three mechanisms handle it:

1. **`[InitializeOnLoad]` + defensive re-subscription.** Every handler is unsubscribed before being
   subscribed, so a reload can never double-register an event and double-count a compile.

2. **`SessionState` for the handful of values that must cross the reload** — the compile start
   timestamp, the reload start timestamp, the "last active" timestamp, and an *expect-freeze* flag.
   `SessionState` survives domain reloads (unlike statics) but not editor restarts (unlike
   `EditorPrefs`), which is exactly the lifetime needed.

3. **Single-counting the freeze.** The "last active" timestamp marches straight across the reload.
   When the update loop resumes, the resulting large delta is consumed *once* — added to dev time,
   and explicitly **not** misread as an import stall, because the `expect-freeze` flag is set. The
   reload's own duration is recorded separately from the before/after timestamps. So a 9-second
   reload adds 9 seconds of wait *and* 9 seconds of dev time, and nothing is counted twice.

Additional guards:

- **Sanity cap (1 hour)** — a compile or reload span longer than this is discarded rather than
  recorded, so a suspended laptop cannot inject a bogus 14-hour "compile".
- **Freeze catch-up cap (10 minutes)** — bounds the dev time credited to a single post-freeze delta.
- **Idle cutoff** — any update-loop gap above the configured cutoff (default 90 s) is dropped
  entirely, so an editor left open overnight adds nothing to either number.
- **Compile-error case** — a compile that fails produces no domain reload. The expect-freeze flag is
  set on `compilationStarted` (not on reload), so the resulting stall is still attributed correctly.

---

## Performance

This tool exists to complain about Unity being slow, so it works hard not to be part of the problem.

- **Event handlers** fire only on compile and reload — effectively never in a tight loop.
- **The per-frame `EditorApplication.update` handler** does one `DateTime.UtcNow`, one subtraction,
  and a handful of comparisons and `double` additions on cached static fields. No allocations, no
  `new`, no strings, no boxing, no reflection, no `EditorPrefs` read, no disk access.
- **The "today" `DayRecord` lookup is cached** and only re-resolved when the local calendar day
  actually rolls over — so the daily breakdown costs nothing per frame either.
- **Disk is touched** at most once per *Save interval* (default 20 s), plus once before each domain
  reload, on focus loss, and on quit. The file is a few KB.
- **The window** is IMGUI and only runs while it is actually open.
- **Editor-only assembly** (`includePlatforms: ["Editor"]`) — zero bytes and zero cost in a player
  build.

---

## Reducing your wait time

Once you have a number, the usual suspects, roughly in order of payoff:

1. **Split monolithic code into assembly definitions.** Unity recompiles whole assemblies. One
   `Assembly-CSharp` containing everything means every one-line change recompiles everything.
2. **Turn off *Reload Domain* for Play Mode** — `Project Settings ▸ Editor ▸ Enter Play Mode
   Settings`. This is usually the single biggest win, at the cost of having to reset static state
   yourself.
3. **Watch the `otherLongest` column.** A single importer or shader-variant explosion is often
   responsible for most of the "imports / other" bucket.
4. **Keep an eye on the trend, not the total.** The daily breakdown is the honest measure of whether
   a change actually helped.

---

## FAQ

**Does this send anything anywhere?**
No stats, ever — they are a local JSON file on your machine. The one network call it makes is the
update check: an unauthenticated `GET` for the latest release number, described in full under
[Staying up to date](#staying-up-to-date). Turn it off and the package never touches the network.

**Does it slow the editor down?**
See [Performance](#performance) — the per-frame cost is a few arithmetic operations on cached fields.

**Will it end up in my build?**
No. The scripts are in an `Editor`-only assembly definition (install method D puts them in an
`Editor` folder as well, which is belt-and-braces).

**Why is my wait % higher than I expected?**
Because you have never actually measured it before. Most projects land somewhere between 10% and
30%; monolithic ones with Reload Domain on can exceed 40%.

**Why is dev time lower than the wall-clock time I had Unity open?**
Idle gaps above the cutoff (default 90 s) are dropped, and by default unfocused time does not count
toward normal editing. That is deliberate — it keeps the percentage meaningful.

**Can I track a team's numbers?**
Not out of the box; the store is per machine. The CSV export is the intended path — collect them and
aggregate however you like.

**Does it work in Unity 2022 / 2021?**
It targets Unity 6 (`6000.0`) and is only tested there. The APIs it uses are old and stable, so it
will very likely work further back — but that is unsupported.

---

## Troubleshooting

**The numbers are all zero.**
Check the toolbar for the orange **PAUSED** badge, and *Settings ▸ Tracking enabled*.

**A warning appeared: "`[Udler Wait Tracker] save failed …`".**
The store could not be written — usually permissions on the local app data folder, or a full disk.
Tracking continues in memory; further IO warnings are suppressed for the rest of the session so the
console does not flood.

**A project shows up twice in the table.**
Its `ProjectSettings/UdlerWaitTracker.projectid` changed — typically because it was deleted, or
because the folder was copied rather than moved. Reset that project to clean it up.

**The update banner says a version is ready, but Install is greyed out or missing.**
The copy is a git/registry install, which Package Manager owns — use **Update via Package Manager**
on the banner instead. If the install location could not be identified at all, the banner tells you
where the staged files are so you can copy them over by hand.

**An install went wrong.**
Every replaced file is copied to `%LOCALAPPDATA%\Udler\WaitTracker\updates\backup-<version>-<time>\`
before anything is written. Copy that folder back over the package to return to where you were.

**Wait time looks inflated after my machine slept.**
It should not be — spans above the sanity cap are discarded and gaps above the idle cutoff ignored.
If you can reproduce inflation, please
[open an issue](https://github.com/OleksandrShabaldas/udler-wait-tracker/issues) with the numbers.

---

## Uninstalling

- **Package Manager installs** — remove the package from the Package Manager window.
- **Embedded / drop-in** — delete the folder.

Then, optionally:

- Delete the data folder (`%LOCALAPPDATA%\Udler\WaitTracker\` or platform equivalent). That also
  clears the `updates\` staging and backup folders the updater keeps there.
- Delete `ProjectSettings/UdlerWaitTracker.projectid` from any project.
- Settings remain in `EditorPrefs` under the `Udler.WaitTracker.` prefix if you want to purge them
  by hand.

---

## Contributing

Issues and pull requests are welcome. When changing the tracking core, please keep the two rules
this package is built on:

1. **The `EditorApplication.update` path allocates nothing.** No `new`, no string concatenation, no
   LINQ, no `EditorPrefs` reads per frame.
2. **Any state that must survive a domain reload goes through `SessionState`**, and every event
   subscription is preceded by an unsubscription.

When cutting a release, `package.json`'s `version` and `WaitTrackerUpdater.Version` must match —
the updater compares that constant against the newest GitHub tag, so drift means users are told the
wrong thing. `Tools/pack.ps1` refuses to build the zip if the two disagree.

---

## License

MIT — see [LICENSE.md](LICENSE.md).
