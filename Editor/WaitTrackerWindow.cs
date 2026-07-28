using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Udler.WaitTracker
{
    /// <summary>
    /// Dashboard: current-project stats, global totals across every project, a per-project
    /// table, and settings. IMGUI is used deliberately — it's cheap and only runs while the
    /// window is actually open.
    /// </summary>
    public class WaitTrackerWindow : EditorWindow
    {
        [MenuItem("Window/Udler/Wait Tracker")]
        public static void Open()
        {
            var w = GetWindow<WaitTrackerWindow>("Wait Tracker");
            w.minSize = new Vector2(460, 520);
            w.Show();
        }

        Vector2 _scroll;
        bool _showSettings;
        bool _showReleaseNotes;

        static readonly Color CompileColor = new Color(0.36f, 0.68f, 0.98f);
        static readonly Color ReloadColor  = new Color(0.98f, 0.66f, 0.30f);
        static readonly Color OtherColor   = new Color(0.72f, 0.52f, 0.96f);
        static readonly Color TrackColor   = new Color(0f, 0f, 0f, 0.25f);
        static readonly Color UpdateColor  = new Color(0.42f, 0.82f, 0.55f);

        void OnEnable()
        {
            WaitTrackerStore.EnsureLoaded();
        }

        // Repaint a few times a second so the live counters tick up while the window is open.
        void OnInspectorUpdate()
        {
            Repaint();
        }

        void OnGUI()
        {
            WaitTrackerStore.EnsureLoaded();

            DrawToolbar();

            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            var all = GetAllRecordsLive(out ProjectRecord current);

            DrawUpdateBanner();
            DrawCurrentProject(current);
            GUILayout.Space(8);
            DrawDailyBreakdown(current);
            GUILayout.Space(8);
            DrawGlobal(all);
            GUILayout.Space(8);
            DrawProjectsTable(all, current);
            GUILayout.Space(8);
            DrawExport(all);
            GUILayout.Space(8);
            DrawSettings();
            GUILayout.Space(4);
            DrawFooter();

            EditorGUILayout.EndScrollView();
        }

        // --------------------------------------------------------------- sections
        void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            if (GUILayout.Button("Refresh", EditorStyles.toolbarButton, GUILayout.Width(64)))
                WaitTrackerStore.Reload();
            if (GUILayout.Button("Save now", EditorStyles.toolbarButton, GUILayout.Width(70)))
                WaitTrackerStore.Flush(true);
            if (GUILayout.Button("Data folder", EditorStyles.toolbarButton, GUILayout.Width(84)))
                EditorUtility.RevealInFinder(WaitTrackerStore.GlobalFile);
            GUILayout.FlexibleSpace();
            if (WaitTrackerUpdater.HasPendingUpdate)
            {
                // Mirrors the banner, so a scrolled-down window still surfaces the update.
                var prev = GUI.color;
                GUI.color = UpdateColor;
                if (GUILayout.Button(new GUIContent("Update " + WaitTrackerUpdater.LatestVersion,
                        "A newer version is available — scroll to the top for details."),
                        EditorStyles.toolbarButton, GUILayout.Width(96)))
                    _scroll.y = 0f;
                GUI.color = prev;
            }
            if (!WaitTrackerSettings.Enabled)
            {
                var prev = GUI.color;
                GUI.color = new Color(1f, 0.6f, 0.4f);
                GUILayout.Label("PAUSED", EditorStyles.toolbarButton);
                GUI.color = prev;
            }
            _showSettings = GUILayout.Toggle(_showSettings, "Settings", EditorStyles.toolbarButton, GUILayout.Width(64));
            EditorGUILayout.EndHorizontal();
        }

        void DrawUpdateBanner()
        {
            if (!WaitTrackerUpdater.HasPendingUpdate) return;

            var state = WaitTrackerUpdater.State;
            string latest = WaitTrackerUpdater.LatestVersion;

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            EditorGUILayout.BeginHorizontal();
            Rect dot = GUILayoutUtility.GetRect(8, 8, GUILayout.Width(8));
            dot.y += 5;
            EditorGUI.DrawRect(dot, UpdateColor);
            GUILayout.Label("Update available — " + latest +
                            "  (you have " + WaitTrackerUpdater.Version + ")", EditorStyles.boldLabel);
            EditorGUILayout.EndHorizontal();

            if (state == WaitTrackerUpdater.UpdateState.Downloading)
            {
                Rect bar = GUILayoutUtility.GetRect(10, 16, GUILayout.ExpandWidth(true));
                EditorGUI.ProgressBar(bar, WaitTrackerUpdater.Progress,
                                      "Downloading… " + Mathf.RoundToInt(WaitTrackerUpdater.Progress * 100f) + "%");
                EditorGUILayout.EndVertical();
                return;
            }

            bool ready = state == WaitTrackerUpdater.UpdateState.ReadyToInstall;

            EditorGUILayout.BeginHorizontal();
            if (WaitTrackerUpdater.IsPackageManagerInstall)
            {
                // Package Manager owns the files; asking it to re-resolve is the only safe route.
                if (GUILayout.Button(new GUIContent("Update via Package Manager",
                        "Re-installs " + WaitTrackerUpdater.GitUrl + "#v" + latest + " through the Package Manager.")))
                    WaitTrackerUpdater.UpdateViaPackageManager();
            }
            else if (ready)
            {
                if (GUILayout.Button(new GUIContent("Install " + latest,
                        "Replaces the files in " + WaitTrackerUpdater.InstallRoot +
                        ". The originals are backed up first, then Unity recompiles.")))
                    ConfirmInstall(latest);
            }
            else
            {
                if (GUILayout.Button(new GUIContent("Download " + latest,
                        "Fetches the new version into a staging folder. Nothing is overwritten yet.")))
                    WaitTrackerUpdater.DownloadNow();
            }

            if (GUILayout.Button("Release notes", GUILayout.Width(100)))
                Application.OpenURL(WaitTrackerUpdater.ReleaseUrl);
            if (GUILayout.Button(new GUIContent("Skip", "Stop offering this version until a newer one appears."),
                                 GUILayout.Width(48)))
                WaitTrackerUpdater.SkipVersion();
            EditorGUILayout.EndHorizontal();

            if (ready && !WaitTrackerUpdater.CanSelfInstall && !WaitTrackerUpdater.IsPackageManagerInstall)
                EditorGUILayout.HelpBox("Downloaded, but this install location couldn't be identified — " +
                                        "copy the files from " + WaitTrackerUpdater.StagedPath + " by hand.",
                                        MessageType.Warning);

            string notes = WaitTrackerUpdater.ReleaseNotes;
            if (!string.IsNullOrEmpty(notes))
            {
                _showReleaseNotes = EditorGUILayout.Foldout(_showReleaseNotes, "What's new in " + latest, true);
                if (_showReleaseNotes)
                    EditorGUILayout.SelectableLabel(notes, EditorStyles.wordWrappedMiniLabel,
                                                    GUILayout.Height(140));
            }

            EditorGUILayout.EndVertical();
        }

        static void ConfirmInstall(string latest)
        {
            if (!EditorUtility.DisplayDialog("Install Wait Tracker " + latest,
                    "This replaces the package files in:\n\n" + WaitTrackerUpdater.InstallRoot +
                    "\n\nThe files being replaced are backed up next to your stats file first. " +
                    "Unity will recompile immediately afterwards.",
                    "Install", "Cancel"))
                return;

            if (!WaitTrackerUpdater.InstallNow())
                EditorUtility.DisplayDialog("Install failed", WaitTrackerUpdater.LastError ?? "Unknown error.", "OK");
        }

        void DrawCurrentProject(ProjectRecord r)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            EditorGUILayout.LabelField("This project", EditorStyles.miniBoldLabel);
            EditorGUILayout.LabelField(r.projectName ?? "(unknown)", EditorStyles.boldLabel);

            GUILayout.Space(2);
            DrawBigPercent(r);

            GUILayout.Space(6);
            DrawStackedBar(r);
            GUILayout.Space(6);

            DrawBucketRow("Compilation", CompileColor, r.compileSeconds, r.compileCount, r.compileLongest);
            DrawBucketRow("Domain reload", ReloadColor, r.reloadSeconds, r.reloadCount, r.reloadLongest);
            DrawBucketRow("Imports / other", OtherColor, r.otherSeconds, r.otherCount, r.otherLongest);

            Rule();
            KeyVal("Total waited", Fmt.Duration(r.TotalWaitSeconds), true);
            KeyVal("Active dev time", Fmt.Duration(r.devSeconds));
            KeyVal("Sessions", r.sessionCount.ToString());
            if (r.TotalWaitCount > 0)
                KeyVal("Avg. freeze", Fmt.Duration(r.TotalWaitSeconds / r.TotalWaitCount));

            EditorGUILayout.EndVertical();
        }

        void DrawGlobal(List<ProjectRecord> all)
        {
            double dev = 0, wait = 0, compile = 0, reload = 0, other = 0;
            foreach (var p in all)
            {
                dev += p.devSeconds; wait += p.TotalWaitSeconds;
                compile += p.compileSeconds; reload += p.reloadSeconds; other += p.otherSeconds;
            }
            double pct = dev > 0 ? wait / dev * 100.0 : 0.0;

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("All projects (" + all.Count + ")", EditorStyles.miniBoldLabel);

            var big = new GUIStyle(EditorStyles.boldLabel) { fontSize = 22 };
            EditorGUILayout.LabelField(pct.ToString("0.0") + "%  of all dev time spent waiting", big);

            KeyVal("Total waited everywhere", Fmt.Duration(wait), true);
            KeyVal("Total dev time everywhere", Fmt.Duration(dev));
            EditorGUILayout.LabelField(
                "   compile " + Fmt.Duration(compile) +
                "   ·  reload " + Fmt.Duration(reload) +
                "   ·  other " + Fmt.Duration(other),
                EditorStyles.miniLabel);
            EditorGUILayout.EndVertical();
        }

        void DrawDailyBreakdown(ProjectRecord r)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Daily (this project)", EditorStyles.miniBoldLabel);

            if (r.days == null || r.days.Count == 0)
            {
                EditorGUILayout.LabelField("No days recorded yet.", EditorStyles.miniLabel);
                EditorGUILayout.EndVertical();
                return;
            }

            // Most recent first, capped so the window stays snappy.
            var days = new List<DayRecord>(r.days);
            days.Sort((a, b) => string.CompareOrdinal(b.date, a.date));
            const int maxRows = 30;

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("Date", EditorStyles.miniBoldLabel, GUILayout.Width(88));
            GUILayout.Label("Waited", EditorStyles.miniBoldLabel, GUILayout.Width(74));
            GUILayout.Label("Dev", EditorStyles.miniBoldLabel, GUILayout.Width(74));
            GUILayout.Label("Wait %", EditorStyles.miniBoldLabel, GUILayout.Width(52));
            GUILayout.Label("", EditorStyles.miniBoldLabel);
            EditorGUILayout.EndHorizontal();

            int shown = Math.Min(days.Count, maxRows);
            for (int i = 0; i < shown; i++)
            {
                var d = days[i];
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label(d.date, GUILayout.Width(88));
                GUILayout.Label(Fmt.Duration(d.TotalWaitSeconds), GUILayout.Width(74));
                GUILayout.Label(Fmt.Duration(d.devSeconds), GUILayout.Width(74));
                GUILayout.Label(d.WaitPercent.ToString("0.0") + "%", GUILayout.Width(52));
                // Inline mini bar in the remaining space.
                Rect bar = GUILayoutUtility.GetRect(30, 10, GUILayout.ExpandWidth(true));
                EditorGUI.DrawRect(bar, TrackColor);
                if (d.devSeconds > 0)
                {
                    float x = bar.x;
                    x = Seg(bar, x, d.compileSeconds / d.devSeconds, CompileColor);
                    x = Seg(bar, x, d.reloadSeconds  / d.devSeconds, ReloadColor);
                    x = Seg(bar, x, d.otherSeconds   / d.devSeconds, OtherColor);
                }
                EditorGUILayout.EndHorizontal();
            }

            if (days.Count > maxRows)
                EditorGUILayout.LabelField("… " + (days.Count - maxRows) +
                                           " older day(s). Export CSV for the full history.",
                                           EditorStyles.miniLabel);

            EditorGUILayout.EndVertical();
        }

        void DrawExport(List<ProjectRecord> all)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Export", EditorStyles.miniBoldLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Projects summary (.csv)"))
                SaveCsv("waittracker-summary-" + DateTime.Now.ToString("yyyyMMdd"), CsvExport.SummaryCsv(all));
            if (GUILayout.Button("Daily breakdown (.csv)"))
                SaveCsv("waittracker-daily-" + DateTime.Now.ToString("yyyyMMdd"), CsvExport.DailyCsv(all));
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.LabelField("Numbers are exported in seconds (invariant culture) for easy spreadsheet math.",
                                       EditorStyles.miniLabel);
            EditorGUILayout.EndVertical();
        }

        static void SaveCsv(string defaultName, string contents)
        {
            string path = EditorUtility.SaveFilePanel("Export CSV", "", defaultName, "csv");
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                System.IO.File.WriteAllText(path, contents);
                EditorUtility.RevealInFinder(path);
            }
            catch (Exception e)
            {
                EditorUtility.DisplayDialog("Export failed", e.Message, "OK");
            }
        }

        void DrawProjectsTable(List<ProjectRecord> all, ProjectRecord current)
        {
            all.Sort((a, b) => b.TotalWaitSeconds.CompareTo(a.TotalWaitSeconds));

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Per project", EditorStyles.miniBoldLabel);

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("Project", EditorStyles.miniBoldLabel, GUILayout.MinWidth(120));
            GUILayout.Label("Waited", EditorStyles.miniBoldLabel, GUILayout.Width(80));
            GUILayout.Label("Dev", EditorStyles.miniBoldLabel, GUILayout.Width(80));
            GUILayout.Label("Wait %", EditorStyles.miniBoldLabel, GUILayout.Width(56));
            GUILayout.Label("Compiles", EditorStyles.miniBoldLabel, GUILayout.Width(64));
            EditorGUILayout.EndHorizontal();

            foreach (var p in all)
            {
                bool isCurrent = current != null && p.projectId == current.projectId;
                var nameStyle = isCurrent
                    ? new GUIStyle(EditorStyles.label) { fontStyle = FontStyle.Bold }
                    : EditorStyles.label;

                EditorGUILayout.BeginHorizontal();
                GUILayout.Label(new GUIContent((isCurrent ? "> " : "") + (p.projectName ?? "?"),
                                               p.projectPath), nameStyle, GUILayout.MinWidth(120));
                GUILayout.Label(Fmt.Duration(p.TotalWaitSeconds), GUILayout.Width(80));
                GUILayout.Label(Fmt.Duration(p.devSeconds), GUILayout.Width(80));
                GUILayout.Label(p.WaitPercent.ToString("0.0") + "%", GUILayout.Width(56));
                GUILayout.Label(p.compileCount.ToString(), GUILayout.Width(64));
                EditorGUILayout.EndHorizontal();
            }

            if (all.Count == 0)
                EditorGUILayout.LabelField("No data yet — keep working and it'll fill in.", EditorStyles.miniLabel);

            EditorGUILayout.EndVertical();
        }

        void DrawSettings()
        {
            if (!_showSettings) return;
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Settings (shared across all projects on this PC)", EditorStyles.miniBoldLabel);

            WaitTrackerSettings.Enabled = EditorGUILayout.ToggleLeft(
                new GUIContent("Tracking enabled", "Master switch. When off, nothing is recorded."),
                WaitTrackerSettings.Enabled);

            WaitTrackerSettings.DetectOtherStalls = EditorGUILayout.ToggleLeft(
                new GUIContent("Detect import / other freezes",
                    "Catch main-thread stalls that aren't compiles or reloads (asset imports, shader compiles, big operations)."),
                WaitTrackerSettings.DetectOtherStalls);

            WaitTrackerSettings.DevTimeOnlyWhenFocused = EditorGUILayout.ToggleLeft(
                new GUIContent("Count dev time only when focused",
                    "Only accumulate normal editing time toward dev time while the Unity editor is the focused window."),
                WaitTrackerSettings.DevTimeOnlyWhenFocused);

            WaitTrackerSettings.StallThresholdSeconds = EditorGUILayout.Slider(
                new GUIContent("Stall threshold (s)", "An update-loop gap this long or longer counts as a freeze/stall."),
                WaitTrackerSettings.StallThresholdSeconds, 0.25f, 5f);

            WaitTrackerSettings.MaxStallSeconds = EditorGUILayout.Slider(
                new GUIContent("Idle cutoff (s)", "A gap longer than this is treated as you being away, and is ignored."),
                WaitTrackerSettings.MaxStallSeconds, 15f, 600f);

            WaitTrackerSettings.FlushIntervalSeconds = EditorGUILayout.Slider(
                new GUIContent("Save interval (s)", "How often stats are written to disk during normal work."),
                WaitTrackerSettings.FlushIntervalSeconds, 5f, 120f);

            GUILayout.Space(8);
            DrawUpdateSettings();

            GUILayout.Space(6);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Reset this project…"))
            {
                if (EditorUtility.DisplayDialog("Reset this project",
                        "Erase all recorded wait/dev stats for this project? This cannot be undone.",
                        "Reset", "Cancel"))
                    WaitTrackerStore.ResetCurrent();
            }
            if (GUILayout.Button("Reset ALL projects…"))
            {
                if (EditorUtility.DisplayDialog("Reset everything",
                        "Erase recorded stats for EVERY project on this machine? This cannot be undone.",
                        "Erase all", "Cancel"))
                    WaitTrackerStore.ResetAll();
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }

        void DrawUpdateSettings()
        {
            EditorGUILayout.LabelField("Updates", EditorStyles.miniBoldLabel);

            WaitTrackerSettings.AutoCheckUpdates = EditorGUILayout.ToggleLeft(
                new GUIContent("Check for updates automatically",
                    "Asks the GitHub releases API whether a newer version exists. Nothing else is sent, and the check is skipped in batch mode."),
                WaitTrackerSettings.AutoCheckUpdates);

            using (new EditorGUI.DisabledScope(!WaitTrackerSettings.AutoCheckUpdates))
            {
                WaitTrackerSettings.AutoDownloadUpdates = EditorGUILayout.ToggleLeft(
                    new GUIContent("Download updates automatically",
                        "Fetches a newer version into a staging folder as soon as it is found. Installing it is still a separate click."),
                    WaitTrackerSettings.AutoDownloadUpdates);

                WaitTrackerSettings.UpdateCheckIntervalHours = EditorGUILayout.Slider(
                    new GUIContent("Check every (hours)", "Minimum time between automatic checks, shared by every project on this machine."),
                    WaitTrackerSettings.UpdateCheckIntervalHours, 1f, 168f);
            }

            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(WaitTrackerUpdater.Busy))
            {
                if (GUILayout.Button(WaitTrackerUpdater.Busy ? "Checking…" : "Check now", GUILayout.Width(90)))
                    WaitTrackerUpdater.CheckNow(true);
            }
            if (GUILayout.Button("Releases", GUILayout.Width(72)))
                Application.OpenURL(WaitTrackerUpdater.RepoUrl + "/releases");
            GUILayout.Label(UpdateStatusLine(), EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();

            if (WaitTrackerUpdater.State == WaitTrackerUpdater.UpdateState.Failed &&
                !string.IsNullOrEmpty(WaitTrackerUpdater.LastError))
                EditorGUILayout.HelpBox(WaitTrackerUpdater.LastError, MessageType.Warning);
        }

        static string UpdateStatusLine()
        {
            switch (WaitTrackerUpdater.State)
            {
                case WaitTrackerUpdater.UpdateState.Checking:       return "Checking…";
                case WaitTrackerUpdater.UpdateState.Downloading:    return "Downloading…";
                case WaitTrackerUpdater.UpdateState.ReadyToInstall: return WaitTrackerUpdater.LatestVersion + " ready to install";
                case WaitTrackerUpdater.UpdateState.Available:      return WaitTrackerUpdater.LatestVersion + " available";
                case WaitTrackerUpdater.UpdateState.Failed:         return "Last check failed";
            }
            var last = WaitTrackerUpdater.LastCheckUtc;
            return last == DateTime.MinValue
                ? "Never checked"
                : "Last checked " + last.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        }

        void DrawFooter()
        {
            EditorGUILayout.LabelField("Data file: " + WaitTrackerStore.GlobalFile, EditorStyles.miniLabel);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Udler Wait Tracker " + WaitTrackerUpdater.Version +
                                       "  ·  " + WaitTrackerUpdater.DescribeInstall(), EditorStyles.miniLabel);
            if (GUILayout.Button(new GUIContent("GitHub", WaitTrackerUpdater.RepoUrl),
                                 EditorStyles.miniLabel, GUILayout.Width(48)))
                Application.OpenURL(WaitTrackerUpdater.RepoUrl);
            EditorGUILayout.EndHorizontal();
        }

        // ------------------------------------------------------------ UI helpers
        void DrawBigPercent(ProjectRecord r)
        {
            var big = new GUIStyle(EditorStyles.boldLabel) { fontSize = 26 };
            EditorGUILayout.LabelField(r.WaitPercent.ToString("0.0") + "%  waiting", big);
            EditorGUILayout.LabelField(Fmt.Duration(r.TotalWaitSeconds) + " lost of " +
                                       Fmt.Duration(r.devSeconds) + " active", EditorStyles.miniLabel);
        }

        void DrawStackedBar(ProjectRecord r)
        {
            DrawStackedBarValues(r.compileSeconds, r.reloadSeconds, r.otherSeconds, r.devSeconds, 14);
        }

        void DrawStackedBarValues(double compile, double reload, double other, double dev, float height)
        {
            Rect rect = GUILayoutUtility.GetRect(10, height, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(rect, TrackColor);
            if (dev <= 0) return;
            float x = rect.x;
            x = Seg(rect, x, compile / dev, CompileColor);
            x = Seg(rect, x, reload  / dev, ReloadColor);
            x = Seg(rect, x, other   / dev, OtherColor);
        }

        static float Seg(Rect track, float x, double frac, Color c)
        {
            if (frac <= 0) return x;
            float w = (float)(track.width * Math.Min(frac, 1.0));
            EditorGUI.DrawRect(new Rect(x, track.y, w, track.height), c);
            return x + w;
        }

        void DrawBucketRow(string label, Color c, double seconds, long count, double longest)
        {
            EditorGUILayout.BeginHorizontal();
            Rect swatch = GUILayoutUtility.GetRect(10, 10, GUILayout.Width(10));
            swatch.y += 4;
            EditorGUI.DrawRect(swatch, c);
            GUILayout.Label(label, GUILayout.Width(110));
            GUILayout.Label(Fmt.Duration(seconds), EditorStyles.boldLabel, GUILayout.Width(84));
            GUILayout.Label("×" + count, EditorStyles.miniLabel, GUILayout.Width(48));
            GUILayout.Label(longest > 0 ? "worst " + Fmt.Duration(longest) : "", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
        }

        static void KeyVal(string k, string v, bool bold = false)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(k, GUILayout.Width(150));
            GUILayout.Label(v, bold ? EditorStyles.boldLabel : EditorStyles.label);
            EditorGUILayout.EndHorizontal();
        }

        static void Rule()
        {
            Rect r = GUILayoutUtility.GetRect(1, 1, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(r, new Color(1, 1, 1, 0.08f));
        }

        // Copy of on-disk records, but with the current project swapped for its live in-memory
        // version so the numbers tick up between disk flushes.
        List<ProjectRecord> GetAllRecordsLive(out ProjectRecord current)
        {
            // Bound to a local first: C# forbids capturing an 'out' parameter in a lambda.
            var cur = WaitTrackerStore.Current;
            current = cur;

            var list = new List<ProjectRecord>(WaitTrackerStore.Data.projects);
            int idx = list.FindIndex(p => p.projectId == cur.projectId);
            if (idx >= 0) list[idx] = cur;
            else          list.Add(cur);
            return list;
        }
    }

    internal static class Fmt
    {
        public static string Duration(double seconds)
        {
            if (seconds < 0) seconds = 0;
            if (seconds < 1.0)  return (seconds * 1000.0).ToString("0") + " ms";
            if (seconds < 60.0) return seconds.ToString("0.0") + " s";
            var ts = TimeSpan.FromSeconds(seconds);
            if (seconds < 3600.0)  return ((int)ts.TotalMinutes) + "m " + ts.Seconds.ToString("00") + "s";
            if (seconds < 86400.0) return ((int)ts.TotalHours) + "h " + ts.Minutes.ToString("00") + "m";
            return ((int)ts.TotalDays) + "d " + ts.Hours + "h";
        }
    }

    /// <summary>Builds CSV text. All numbers use invariant culture so the decimal separator is
    /// always '.', regardless of the machine's locale (otherwise a comma locale would corrupt CSV).</summary>
    internal static class CsvExport
    {
        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

        public static string SummaryCsv(List<ProjectRecord> all)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("Project,Path,First seen,Last seen,Sessions,Dev seconds,Wait seconds,Wait %," +
                          "Compile seconds,Compile count,Reload seconds,Reload count,Other seconds,Other count");
            foreach (var p in all)
            {
                sb.Append(Esc(p.projectName)).Append(',')
                  .Append(Esc(p.projectPath)).Append(',')
                  .Append(Esc(Local(p.firstSeenUnix))).Append(',')
                  .Append(Esc(Local(p.lastSeenUnix))).Append(',')
                  .Append(p.sessionCount).Append(',')
                  .Append(N(p.devSeconds)).Append(',')
                  .Append(N(p.TotalWaitSeconds)).Append(',')
                  .Append(N(p.WaitPercent)).Append(',')
                  .Append(N(p.compileSeconds)).Append(',').Append(p.compileCount).Append(',')
                  .Append(N(p.reloadSeconds)).Append(',').Append(p.reloadCount).Append(',')
                  .Append(N(p.otherSeconds)).Append(',').Append(p.otherCount)
                  .Append('\n');
            }
            return sb.ToString();
        }

        public static string DailyCsv(List<ProjectRecord> all)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("Project,Date,Dev seconds,Wait seconds,Wait %," +
                          "Compile seconds,Compile count,Reload seconds,Reload count,Other seconds,Other count");
            foreach (var p in all)
            {
                if (p.days == null) continue;
                var days = new List<DayRecord>(p.days);
                days.Sort((a, b) => string.CompareOrdinal(a.date, b.date)); // chronological
                foreach (var d in days)
                {
                    sb.Append(Esc(p.projectName)).Append(',')
                      .Append(Esc(d.date)).Append(',')
                      .Append(N(d.devSeconds)).Append(',')
                      .Append(N(d.TotalWaitSeconds)).Append(',')
                      .Append(N(d.WaitPercent)).Append(',')
                      .Append(N(d.compileSeconds)).Append(',').Append(d.compileCount).Append(',')
                      .Append(N(d.reloadSeconds)).Append(',').Append(d.reloadCount).Append(',')
                      .Append(N(d.otherSeconds)).Append(',').Append(d.otherCount)
                      .Append('\n');
                }
            }
            return sb.ToString();
        }

        static string N(double v) { return v.ToString("0.###", Inv); }

        static string Local(long unix)
        {
            if (unix <= 0) return "";
            return DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime.ToString("yyyy-MM-dd HH:mm");
        }

        static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.IndexOf(',') >= 0 || s.IndexOf('"') >= 0 || s.IndexOf('\n') >= 0 || s.IndexOf('\r') >= 0)
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }
    }
}
