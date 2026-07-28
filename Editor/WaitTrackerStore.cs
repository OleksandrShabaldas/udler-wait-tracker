using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Udler.WaitTracker
{
    /// <summary>
    /// Persistence + project identity.
    ///
    /// All stats live in ONE user-global JSON file (outside any project) so the tool can
    /// aggregate totals and percentages across every project you open. Each project is keyed
    /// by a stable GUID stored in its ProjectSettings folder, so stats follow the project even
    /// if it is moved or renamed.
    ///
    /// Writes are throttled and, on each flush, re-read the file and update only the current
    /// project's record — so two Unity instances running different projects don't clobber
    /// each other's data.
    /// </summary>
    public static class WaitTrackerStore
    {
        const string ProjectIdFile     = "UdlerWaitTracker.projectid"; // under <project>/ProjectSettings/
        const string SessionCountedKey = "Udler.WaitTracker.SessionCounted";

        static GlobalData    _data;
        static ProjectRecord _current;
        static string _globalDir;
        static string _globalFile;
        static double _lastFlush;
        static bool   _loggedError;

        public static GlobalData    Data       { get { EnsureLoaded(); return _data; } }
        public static ProjectRecord Current    { get { EnsureLoaded(); return _current; } }
        public static string        GlobalDir  { get { ResolvePaths(); return _globalDir; } }
        public static string        GlobalFile { get { ResolvePaths(); return _globalFile; } }

        static void ResolvePaths()
        {
            if (_globalFile != null) return;
            string root = null;
            try { root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); }
            catch { /* fall through */ }
            if (string.IsNullOrEmpty(root))
                root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".udler");
            _globalDir  = Path.Combine(root, "Udler", "WaitTracker");
            _globalFile = Path.Combine(_globalDir, "projects.json");
        }

        public static void EnsureLoaded()
        {
            if (_data != null) return;
            ResolvePaths();
            _data    = LoadFromDisk();
            _current = GetOrCreateCurrentRecord(_data);
            CountSessionOnce(); // may flush; safe because _data/_current are already set
        }

        // ---------------------------------------------------------------- disk IO
        static GlobalData LoadFromDisk()
        {
            try
            {
                if (File.Exists(_globalFile))
                {
                    var json = File.ReadAllText(_globalFile);
                    var d = JsonUtility.FromJson<GlobalData>(json);
                    if (d != null)
                    {
                        if (d.projects == null)
                            d.projects = new System.Collections.Generic.List<ProjectRecord>();
                        return d;
                    }
                }
            }
            catch (Exception e) { WarnOnce("load", e); }
            return new GlobalData();
        }

        static void WriteToDisk(GlobalData d)
        {
            try
            {
                Directory.CreateDirectory(_globalDir);
                var json = JsonUtility.ToJson(d, true);
                var tmp  = _globalFile + ".tmp";
                File.WriteAllText(tmp, json);
                if (File.Exists(_globalFile)) File.Delete(_globalFile);
                File.Move(tmp, _globalFile); // atomic-ish replace to avoid partial writes
            }
            catch (Exception e) { WarnOnce("save", e); }
        }

        // ------------------------------------------------------------- accounting
        static ProjectRecord GetOrCreateCurrentRecord(GlobalData d)
        {
            var id  = GetOrCreateProjectId();
            var rec = d.projects.Find(p => p.projectId == id);
            if (rec == null)
            {
                rec = new ProjectRecord { projectId = id, firstSeenUnix = NowUnix() };
                d.projects.Add(rec);
            }
            rec.projectName = ProjectName();
            rec.projectPath = ProjectRoot();
            rec.lastSeenUnix = NowUnix();
            return rec;
        }

        static void CountSessionOnce()
        {
            if (SessionState.GetBool(SessionCountedKey, false)) return;
            SessionState.SetBool(SessionCountedKey, true);
            _current.sessionCount++;
            Flush(true);
        }

        // ---------------------------------------------------- accumulation (daily)
        // These are the single entry points the tracker uses to record time. Each updates
        // both the project's all-time totals and today's DayRecord. The "today" lookup is
        // cached and only re-resolved when the local day actually rolls over, so the
        // per-frame dev-time path stays allocation-free.
        static DayRecord _today;
        static DateTime  _nextDayUtc = DateTime.MinValue;

        static DayRecord Today()
        {
            var now = DateTime.UtcNow;
            if (_today != null && now < _nextDayUtc) return _today;

            var local = now.ToLocalTime();
            string key = local.ToString("yyyy-MM-dd");
            var rec = _current.days.Find(d => d.date == key);
            if (rec == null)
            {
                rec = new DayRecord { date = key };
                _current.days.Add(rec);
            }
            _today = rec;
            _nextDayUtc = local.Date.AddDays(1).ToUniversalTime(); // instant of next local midnight
            return _today;
        }

        public static void AddCompile(double s)
        {
            if (s <= 0.0) return;
            EnsureLoaded();
            _current.compileSeconds += s; _current.compileCount++;
            if (s > _current.compileLongest) _current.compileLongest = s;
            var t = Today(); t.compileSeconds += s; t.compileCount++;
        }

        public static void AddReload(double s)
        {
            if (s <= 0.0) return;
            EnsureLoaded();
            _current.reloadSeconds += s; _current.reloadCount++;
            if (s > _current.reloadLongest) _current.reloadLongest = s;
            var t = Today(); t.reloadSeconds += s; t.reloadCount++;
        }

        public static void AddOther(double s)
        {
            if (s <= 0.0) return;
            EnsureLoaded();
            _current.otherSeconds += s; _current.otherCount++;
            if (s > _current.otherLongest) _current.otherLongest = s;
            var t = Today(); t.otherSeconds += s; t.otherCount++;
        }

        public static void AddDev(double s)
        {
            if (s <= 0.0) return;
            EnsureLoaded();
            _current.devSeconds += s;
            Today().devSeconds += s;
        }

        public static void Flush(bool force)
        {
            EnsureLoaded();
            double now = EditorApplication.timeSinceStartup;
            if (!force && (now - _lastFlush) < WaitTrackerSettings.FlushIntervalSeconds) return;
            _lastFlush = now;

            // Re-read so we merge onto the freshest on-disk state (multi-instance safe).
            var disk = LoadFromDisk();
            _current.lastSeenUnix = NowUnix();
            int idx = disk.projects.FindIndex(p => p.projectId == _current.projectId);
            if (idx >= 0) disk.projects[idx] = _current;
            else          disk.projects.Add(_current);
            WriteToDisk(disk);
            _data = disk;
        }

        public static void Reload()
        {
            ResolvePaths();
            _data    = LoadFromDisk();
            _current = GetOrCreateCurrentRecord(_data);
            _today   = null; // cache points into the old _current
        }

        public static void ResetCurrent()
        {
            EnsureLoaded();
            string id = _current.projectId, name = _current.projectName, path = _current.projectPath;
            _current = new ProjectRecord
            {
                projectId = id, projectName = name, projectPath = path,
                firstSeenUnix = NowUnix(), lastSeenUnix = NowUnix(), sessionCount = 1
            };
            _today = null;
            Flush(true);
        }

        public static void ResetAll()
        {
            ResolvePaths();
            _data = new GlobalData();
            _current = GetOrCreateCurrentRecord(_data);
            _current.sessionCount = 1;
            _today = null;
            WriteToDisk(_data);
        }

        // ----------------------------------------------------------- project id
        static string ProjectRoot()
        {
            // Application.dataPath = <projectRoot>/Assets
            return Directory.GetParent(Application.dataPath).FullName;
        }

        static string ProjectName()
        {
            var n = Path.GetFileName(ProjectRoot());
            if (string.IsNullOrEmpty(n)) n = PlayerSettings.productName;
            return n;
        }

        static string GetOrCreateProjectId()
        {
            try
            {
                var dir  = Path.Combine(ProjectRoot(), "ProjectSettings");
                var file = Path.Combine(dir, ProjectIdFile);
                if (File.Exists(file))
                {
                    var id = File.ReadAllText(file).Trim();
                    if (!string.IsNullOrEmpty(id)) return id;
                }
                Directory.CreateDirectory(dir);
                var newId = Guid.NewGuid().ToString("N");
                File.WriteAllText(file, newId);
                return newId;
            }
            catch (Exception e)
            {
                WarnOnce("projectid", e);
                // Fallback: derive a stable-ish id from the path.
                return "path:" + ProjectRoot().GetHashCode().ToString("X");
            }
        }

        public static long NowUnix()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        static void WarnOnce(string ctx, Exception e)
        {
            if (_loggedError) return;
            _loggedError = true;
            Debug.LogWarning("[Udler Wait Tracker] " + ctx + " failed: " + e.Message +
                             ". Tracking continues; further IO warnings are suppressed this session.");
        }
    }
}
