using UnityEditor;

namespace Udler.WaitTracker
{
    /// <summary>
    /// User-level settings, stored in EditorPrefs (shared across all projects on this machine).
    /// These are read on the hot path only every few seconds, never per frame.
    /// </summary>
    public static class WaitTrackerSettings
    {
        const string P = "Udler.WaitTracker.";

        /// <summary>Master switch. When false, no events are recorded and the hot path early-outs.</summary>
        public static bool Enabled
        {
            get { return EditorPrefs.GetBool(P + "Enabled", true); }
            set { EditorPrefs.SetBool(P + "Enabled", value); }
        }

        /// <summary>Catch generic main-thread stalls (asset imports, shader compiles, big ops).</summary>
        public static bool DetectOtherStalls
        {
            get { return EditorPrefs.GetBool(P + "DetectOther", true); }
            set { EditorPrefs.SetBool(P + "DetectOther", value); }
        }

        /// <summary>Only count normal (non-freeze) editing time toward dev time while the editor is focused.</summary>
        public static bool DevTimeOnlyWhenFocused
        {
            get { return EditorPrefs.GetBool(P + "FocusOnly", true); }
            set { EditorPrefs.SetBool(P + "FocusOnly", value); }
        }

        /// <summary>An update-loop gap at or above this (seconds) is treated as a freeze/stall, not normal editing.</summary>
        public static float StallThresholdSeconds
        {
            get { return EditorPrefs.GetFloat(P + "StallThreshold", 1.0f); }
            set { EditorPrefs.SetFloat(P + "StallThreshold", value); }
        }

        /// <summary>A gap larger than this (seconds) is treated as you being idle/away, and is ignored.</summary>
        public static float MaxStallSeconds
        {
            get { return EditorPrefs.GetFloat(P + "MaxStall", 90.0f); }
            set { EditorPrefs.SetFloat(P + "MaxStall", value); }
        }

        /// <summary>How often (seconds) accumulated stats are written to disk during normal work.</summary>
        public static float FlushIntervalSeconds
        {
            get { return EditorPrefs.GetFloat(P + "FlushInterval", 20.0f); }
            set { EditorPrefs.SetFloat(P + "FlushInterval", value); }
        }

        // ------------------------------------------------------------------ updates
        // See WaitTrackerUpdater. These are deliberately machine-wide too: one check per
        // machine per interval, not one per project, so opening five projects doesn't mean
        // five hits on the GitHub API.

        /// <summary>Periodically ask GitHub whether a newer release exists.</summary>
        public static bool AutoCheckUpdates
        {
            get { return EditorPrefs.GetBool(P + "AutoCheckUpdates", true); }
            set { EditorPrefs.SetBool(P + "AutoCheckUpdates", value); }
        }

        /// <summary>When a newer release is found, fetch its files into the staging folder right away.</summary>
        public static bool AutoDownloadUpdates
        {
            get { return EditorPrefs.GetBool(P + "AutoDownloadUpdates", true); }
            set { EditorPrefs.SetBool(P + "AutoDownloadUpdates", value); }
        }

        /// <summary>Minimum hours between automatic update checks.</summary>
        public static float UpdateCheckIntervalHours
        {
            get { return EditorPrefs.GetFloat(P + "UpdateInterval", 24.0f); }
            set { EditorPrefs.SetFloat(P + "UpdateInterval", value); }
        }
    }
}
