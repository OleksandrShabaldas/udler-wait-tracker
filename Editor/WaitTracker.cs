using System;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace Udler.WaitTracker
{
    /// <summary>
    /// Core, event-driven wait tracker. Re-initialised on every domain reload via
    /// [InitializeOnLoad]. The per-frame hot path (EditorApplication.update) does only a
    /// few arithmetic ops on cached fields — no allocations, no reflection, no per-frame IO.
    ///
    /// Model:
    ///  - Dev time : active wall-clock time, measured as the sum of update-loop deltas. A
    ///               persisted "last active" timestamp marches across domain reloads, so
    ///               compile/reload freezes get counted toward dev time exactly once.
    ///  - Compile  : CompilationPipeline.compilationStarted -> compilationFinished.
    ///  - Reload   : AssemblyReloadEvents.beforeAssemblyReload -> after (the domain-reload freeze;
    ///               also fires when entering Play Mode if Reload Domain is enabled).
    ///  - Other    : any other main-thread stall (asset import, shader compile, big operation)
    ///               detected as an update-loop gap that is NOT a known compile/reload.
    /// </summary>
    [InitializeOnLoad]
    public static class WaitTracker
    {
        // SessionState survives domain reloads (but not editor restarts).
        const string KCompileStart = "Udler.WaitTracker.CompileStartTicks";
        const string KReloadStart  = "Udler.WaitTracker.ReloadStartTicks";
        const string KLastActive   = "Udler.WaitTracker.LastActiveTicks";
        const string KExpectFreeze = "Udler.WaitTracker.ExpectFreeze";

        const double MaxFreezeSeconds = 600.0; // cap a single freeze catch-up, just in case
        const double SanityCapSeconds = 3600.0;

        static DateTime _lastActive;
        static bool     _expectFreeze; // the next big update gap is a known compile/reload freeze
        static bool     _appActive = true;
        static double   _lastFlushCheck;

        static WaitTracker()
        {
            // (Re)subscribe on every load; unsubscribe first to guard against duplicates.
            CompilationPipeline.compilationStarted  -= OnCompilationStarted;
            CompilationPipeline.compilationStarted  += OnCompilationStarted;
            CompilationPipeline.compilationFinished -= OnCompilationFinished;
            CompilationPipeline.compilationFinished += OnCompilationFinished;

            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeReload;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeReload;

            EditorApplication.update       -= OnUpdate;
            EditorApplication.update       += OnUpdate;
            EditorApplication.quitting     -= OnQuitting;
            EditorApplication.quitting     += OnQuitting;
            EditorApplication.focusChanged -= OnFocusChanged;
            EditorApplication.focusChanged += OnFocusChanged;

            // Restore the state that had to survive the domain reload.
            var la = SessionState.GetString(KLastActive, string.Empty);
            long t;
            if (!string.IsNullOrEmpty(la) && long.TryParse(la, out t))
                _lastActive = new DateTime(t, DateTimeKind.Utc);
            else
                _lastActive = DateTime.UtcNow;
            SessionState.EraseString(KLastActive);

            _expectFreeze = SessionState.GetBool(KExpectFreeze, false);
            SessionState.SetBool(KExpectFreeze, false);

            _lastFlushCheck = EditorApplication.timeSinceStartup;

            // If a domain-reload window was open before the reload, close it out now.
            CloseReloadWindow();
        }

        static void OnFocusChanged(bool focused)
        {
            _appActive = focused;
            if (!focused) WaitTrackerStore.Flush(false); // opportunistic persist when you tab away
        }

        static void OnQuitting()
        {
            WaitTrackerStore.Flush(true);
        }

        // ------------------------------------------------------------ compilation
        static void OnCompilationStarted(object context)
        {
            if (!WaitTrackerSettings.Enabled) return;
            SessionState.SetString(KCompileStart, DateTime.UtcNow.Ticks.ToString());
            // Covers the compile-error case (a compile with no following domain reload):
            // the resulting freeze still gets tagged as a known freeze, not an "import".
            _expectFreeze = true;
        }

        static void OnCompilationFinished(object context)
        {
            if (!WaitTrackerSettings.Enabled) return;
            var startStr = SessionState.GetString(KCompileStart, string.Empty);
            SessionState.EraseString(KCompileStart);
            long ticks;
            if (!long.TryParse(startStr, out ticks)) return;

            double span = (DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc)).TotalSeconds;
            if (span <= 0.0 || span >= SanityCapSeconds) return;

            WaitTrackerStore.AddCompile(span);
        }

        // ---------------------------------------------------------- domain reload
        static void OnBeforeReload()
        {
            if (WaitTrackerSettings.Enabled)
            {
                SessionState.SetString(KReloadStart, DateTime.UtcNow.Ticks.ToString());
                _expectFreeze = true;
            }
            // Persist everything before statics are wiped by the reload.
            SessionState.SetString(KLastActive, _lastActive.Ticks.ToString());
            SessionState.SetBool(KExpectFreeze, _expectFreeze);
            WaitTrackerStore.Flush(true);
        }

        static void CloseReloadWindow()
        {
            var startStr = SessionState.GetString(KReloadStart, string.Empty);
            if (string.IsNullOrEmpty(startStr)) return;
            SessionState.EraseString(KReloadStart);
            if (!WaitTrackerSettings.Enabled) return;

            long ticks;
            if (!long.TryParse(startStr, out ticks)) return;
            double span = (DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc)).TotalSeconds;
            if (span <= 0.0 || span >= SanityCapSeconds) return;

            WaitTrackerStore.AddReload(span);
            WaitTrackerStore.Flush(true);
            // Dev-time for this freeze is added by the update loop when it consumes _expectFreeze
            // (the post-reload catch-up delta measured from the restored _lastActive).
        }

        // --------------------------------------------------------------- hot path
        static void OnUpdate()
        {
            if (!WaitTrackerSettings.Enabled) return;

            DateTime now = DateTime.UtcNow;
            double delta = (now - _lastActive).TotalSeconds;
            _lastActive = now;
            if (delta <= 0.0) return;

            // The big gap right after a known compile/reload freeze: count as dev time
            // (active time you waited through), and never mistake it for an import stall.
            if (_expectFreeze)
            {
                _expectFreeze = false;
                if (delta <= MaxFreezeSeconds)
                    WaitTrackerStore.AddDev(delta);
                MaybeFlush();
                return;
            }

            float stall    = WaitTrackerSettings.StallThresholdSeconds;
            float maxStall  = WaitTrackerSettings.MaxStallSeconds;

            if (delta > maxStall)
                return; // idle / asleep / long unfocused gap: neither dev nor wait

            if (delta >= stall)
            {
                // A main-thread stall not attributable to compile/reload: asset import,
                // shader compile, big inspector/scene operation, etc.
                if (WaitTrackerSettings.DetectOtherStalls)
                    WaitTrackerStore.AddOther(delta);
                WaitTrackerStore.AddDev(delta); // you were active and blocked, so it counts as dev too
            }
            else
            {
                // Normal editing time.
                if (!WaitTrackerSettings.DevTimeOnlyWhenFocused || _appActive)
                    WaitTrackerStore.AddDev(delta);
            }

            MaybeFlush();
        }

        static void MaybeFlush()
        {
            // Cheap gate so we don't touch EditorPrefs/disk every frame.
            double t = EditorApplication.timeSinceStartup;
            if (t - _lastFlushCheck < 5.0) return;
            _lastFlushCheck = t;
            WaitTrackerStore.Flush(false);
        }
    }
}
