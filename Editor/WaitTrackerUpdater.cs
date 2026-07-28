using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.Networking;

namespace Udler.WaitTracker
{
    /// <summary>
    /// Self-update: asks GitHub whether a newer release exists, downloads it, and (where the
    /// install is writable) installs it in place.
    ///
    /// Design notes:
    ///  - The check is HTTP-only and runs at most once per <see cref="WaitTrackerSettings.UpdateCheckIntervalHours"/>,
    ///    machine-wide (EditorPrefs), so five open projects still make one request.
    ///  - Requests are pumped from EditorApplication.update with an explicit timeout rather than
    ///    relying on coroutines (there is no MonoBehaviour here) and are aborted before a domain
    ///    reload, which would otherwise strand the handler.
    ///  - Downloads go to a staging folder next to the stats file, never straight over the live
    ///    install, so a half-finished download can't leave the package in a broken state. Install
    ///    is a separate, explicit step because it rewrites the very assembly that is running.
    ///  - Files are fetched individually from the repo tree at the release tag instead of unzipping
    ///    a release asset — no compression-assembly dependency, and it works for any file layout.
    ///
    /// IMPORTANT: <see cref="Version"/> must match the "version" field in package.json.
    /// Tools/pack.ps1 refuses to build a release zip if the two have drifted apart.
    /// </summary>
    [InitializeOnLoad]
    public static class WaitTrackerUpdater
    {
        /// <summary>Version of the code you are running. Keep in sync with package.json.</summary>
        public const string Version = "1.1.0";

        const string Owner = "OleksandrShabaldas";
        const string Repo  = "udler-wait-tracker";

        public const string RepoUrl = "https://github.com/" + Owner + "/" + Repo;
        public const string GitUrl  = RepoUrl + ".git";

        const string ApiLatest = "https://api.github.com/repos/" + Owner + "/" + Repo + "/releases/latest";
        const string ApiTree   = "https://api.github.com/repos/" + Owner + "/" + Repo + "/git/trees/";
        const string RawBase   = "https://raw.githubusercontent.com/" + Owner + "/" + Repo + "/";

        const string P = "Udler.WaitTracker.Upd.";
        const string KLastCheck   = P + "LastCheckUnix";   // last SUCCESSFUL check, shown in the UI
        const string KLastAttempt = P + "LastAttemptUnix"; // last attempt, successful or not — gates the interval
        const string KLatest    = P + "LatestVersion";
        const string KUrl       = P + "LatestUrl";
        const string KNotes     = P + "LatestNotes";
        const string KSkipped   = P + "SkippedVersion";
        const string KNotified  = P + "NotifiedVersion";

        const double BootDelaySeconds    = 6.0;  // let the editor finish waking up first
        const int    RequestTimeout      = 20;   // seconds, per request
        const int    MaxNotesChars       = 4000; // release bodies can be long; EditorPrefs is not a database
        const string StageCompleteMarker = "download-complete.txt";

        public enum UpdateState
        {
            Idle,           // nothing known yet
            Checking,       // talking to GitHub
            UpToDate,       // checked, you're current
            Available,      // newer release exists, nothing downloaded
            Downloading,    // fetching the new version into staging
            ReadyToInstall, // staged on disk, waiting for you to click Install
            Failed          // last operation failed; see LastError
        }

        /// <summary>How this copy of the package got into the project — decides whether we can write to it.</summary>
        public enum InstallKind
        {
            Unknown,
            EmbeddedPackage,  // <Project>/Packages/com.udler.waittracker  — writable
            LocalPackage,     // "file:" reference to a folder on disk     — writable
            ImmutablePackage, // git URL / registry / tarball: lives in the read-only package cache
            AssetsFolder      // drop-in copy under Assets/                — writable
        }

        // ------------------------------------------------------------------ public state
        public static UpdateState State  { get; private set; }
        public static string LatestVersion { get { return EditorPrefs.GetString(KLatest, string.Empty); } }
        public static string ReleaseUrl    { get { return EditorPrefs.GetString(KUrl, RepoUrl + "/releases"); } }
        public static string ReleaseNotes  { get { return EditorPrefs.GetString(KNotes, string.Empty); } }
        public static string SkippedVersion{ get { return EditorPrefs.GetString(KSkipped, string.Empty); } }
        public static string LastError     { get; private set; }
        public static float  Progress      { get; private set; }

        /// <summary>True while a check or download is in flight.</summary>
        public static bool Busy
        {
            get { return State == UpdateState.Checking || State == UpdateState.Downloading; }
        }

        /// <summary>UTC time of the last completed check, or DateTime.MinValue if never.</summary>
        public static DateTime LastCheckUtc { get { return Stamp(KLastCheck); } }

        static DateTime Stamp(string key)
        {
            long unix;
            long.TryParse(EditorPrefs.GetString(key, "0"), out unix);
            return unix > 0 ? DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime : DateTime.MinValue;
        }

        /// <summary>Where this copy lives, and therefore whether it can rewrite itself.</summary>
        public static InstallKind Kind { get { ResolveInstall(); return _kind; } }

        /// <summary>Absolute path of the folder that would be overwritten by an install.</summary>
        public static string InstallRoot { get { ResolveInstall(); return _root; } }

        /// <summary>True when Install() can write the update itself.</summary>
        public static bool CanSelfInstall
        {
            get
            {
                var k = Kind;
                return k == InstallKind.EmbeddedPackage
                    || k == InstallKind.LocalPackage
                    || k == InstallKind.AssetsFolder;
            }
        }

        /// <summary>True for git/registry installs, which Package Manager owns and we must not touch.</summary>
        public static bool IsPackageManagerInstall { get { return Kind == InstallKind.ImmutablePackage; } }

        // ------------------------------------------------------------------ lifecycle
        static double _bootAt;
        static InstallKind _kind = InstallKind.Unknown;
        static string _root;
        static bool _installResolved;

        static WaitTrackerUpdater()
        {
            _bootAt = EditorApplication.timeSinceStartup;
            EditorApplication.update -= Boot;
            EditorApplication.update += Boot;

            AssemblyReloadEvents.beforeAssemblyReload -= Abort;
            AssemblyReloadEvents.beforeAssemblyReload += Abort;
        }

        static void Boot()
        {
            if (EditorApplication.timeSinceStartup - _bootAt < BootDelaySeconds) return;
            EditorApplication.update -= Boot;

            // A staged download from a previous session outranks anything else we could show.
            string latest = LatestVersion;
            if (IsNewer(latest) && IsStaged(latest))
            {
                State = UpdateState.ReadyToInstall;
                return;
            }
            if (IsNewer(latest))
                State = UpdateState.Available;

            MaybeAutoCheck();
        }

        static void MaybeAutoCheck()
        {
            if (Application.isBatchMode) return;               // never phone home from CI
            if (!WaitTrackerSettings.AutoCheckUpdates) return;
            if (Busy) return;

            // Gate on the last *attempt*, not the last success — otherwise an offline machine
            // retries (and warns) on every single domain reload.
            double hours = (DateTime.UtcNow - Stamp(KLastAttempt)).TotalHours;
            if (hours < Math.Max(1.0, WaitTrackerSettings.UpdateCheckIntervalHours)) return;

            CheckNow(false);
        }

        // ------------------------------------------------------------------ menu entries
        [MenuItem("Window/Udler/Check for Wait Tracker Updates", false, 20)]
        public static void CheckFromMenu()
        {
            CheckNow(true);
        }

        // ------------------------------------------------------------------ check
        /// <summary>Ask GitHub for the newest release. <paramref name="interactive"/> reports the result in a dialog.</summary>
        public static void CheckNow(bool interactive)
        {
            if (Busy) return;
            State = UpdateState.Checking;
            LastError = null;
            Progress = 0f;
            EditorPrefs.SetString(KLastAttempt, WaitTrackerStore.NowUnix().ToString());

            Send(Get(ApiLatest, true), req =>
            {
                if (req.result != UnityWebRequest.Result.Success)
                {
                    Fail(DescribeError(req, "check for updates"), interactive);
                    return;
                }

                GhRelease rel = null;
                try { rel = JsonUtility.FromJson<GhRelease>(req.downloadHandler.text); }
                catch (Exception e) { Fail("Could not read GitHub's response: " + e.Message, interactive); return; }

                if (rel == null || string.IsNullOrEmpty(rel.tag_name))
                {
                    Fail("GitHub returned no release information.", interactive);
                    return;
                }

                EditorPrefs.SetString(KLastCheck, WaitTrackerStore.NowUnix().ToString());

                string latest = Normalize(rel.tag_name);
                EditorPrefs.SetString(KLatest, latest);
                EditorPrefs.SetString(KUrl, string.IsNullOrEmpty(rel.html_url) ? RepoUrl + "/releases" : rel.html_url);
                EditorPrefs.SetString(KNotes, Truncate(rel.body, MaxNotesChars));

                if (!IsNewer(latest))
                {
                    State = UpdateState.UpToDate;
                    if (interactive)
                        Later(() => EditorUtility.DisplayDialog("Udler Wait Tracker",
                            "You're up to date — version " + Version + " is the latest release.", "OK"));
                    return;
                }

                NotifyOnce(latest);

                if (IsStaged(latest))
                {
                    State = UpdateState.ReadyToInstall;
                    if (interactive) Later(PromptReady);
                    return;
                }

                State = UpdateState.Available;

                bool skipped = string.Equals(latest, SkippedVersion, StringComparison.Ordinal);
                if (WaitTrackerSettings.AutoDownloadUpdates && (interactive || !skipped))
                    Download(latest, interactive);
                else if (interactive)
                    Later(PromptAvailable);
            });
        }

        static void NotifyOnce(string latest)
        {
            if (string.Equals(EditorPrefs.GetString(KNotified, string.Empty), latest, StringComparison.Ordinal)) return;
            EditorPrefs.SetString(KNotified, latest);
            Debug.Log("[Udler Wait Tracker] Version " + latest + " is available (you have " + Version +
                      "). Open Window ▸ Udler ▸ Wait Tracker to install it, or see " + ReleaseUrl);
        }

        // ------------------------------------------------------------------ download
        /// <summary>Fetch the newest known release into the staging folder.</summary>
        public static void DownloadNow()
        {
            string latest = LatestVersion;
            if (!IsNewer(latest)) { CheckNow(true); return; }
            if (IsStaged(latest)) { State = UpdateState.ReadyToInstall; return; }
            Download(latest, false);
        }

        static List<string> _queue;
        static int    _queueIndex;
        static string _stageDir;
        static string _stageVersion;
        static bool   _stageInteractive;

        static void Download(string version, bool interactive)
        {
            if (Busy && State == UpdateState.Downloading) return;

            _stageVersion     = version;
            _stageInteractive = interactive;
            _stageDir         = StageDir(version);
            State             = UpdateState.Downloading;
            Progress          = 0f;
            LastError         = null;

            // The release tag names the tree we mirror; "v1.2.3" and "1.2.3" are both accepted upstream.
            Send(Get(ApiTree + Uri.EscapeDataString("v" + version) + "?recursive=1", true), req =>
            {
                if (req.result != UnityWebRequest.Result.Success)
                {
                    Fail(DescribeError(req, "list the files in release " + version), interactive);
                    return;
                }

                GhTree tree = null;
                try { tree = JsonUtility.FromJson<GhTree>(req.downloadHandler.text); }
                catch (Exception e) { Fail("Could not read the file list: " + e.Message, interactive); return; }

                if (tree == null || tree.tree == null || tree.tree.Length == 0)
                {
                    Fail("Release " + version + " reported no files.", interactive);
                    return;
                }
                if (tree.truncated)
                {
                    Fail("The release file list came back truncated. Please update manually from " + ReleaseUrl,
                         interactive);
                    return;
                }

                _queue = new List<string>();
                foreach (var e in tree.tree)
                {
                    if (e == null || e.type != "blob") continue;
                    if (!IsSafeRelativePath(e.path)) continue;   // the path came off the network: trust nothing
                    if (!IsDistributable(e.path)) continue;
                    _queue.Add(e.path);
                }

                if (_queue.Count == 0)
                {
                    Fail("Release " + version + " contained no installable files.", interactive);
                    return;
                }

                try
                {
                    if (Directory.Exists(_stageDir)) Directory.Delete(_stageDir, true);
                    Directory.CreateDirectory(_stageDir);
                }
                catch (Exception e) { Fail("Could not prepare the download folder: " + e.Message, interactive); return; }

                _queueIndex = 0;
                DownloadNextFile();
            });
        }

        static void DownloadNextFile()
        {
            if (_queueIndex >= _queue.Count) { FinishDownload(); return; }

            string rel = _queue[_queueIndex];
            Progress = (float)_queueIndex / _queue.Count;

            Send(Get(RawBase + Uri.EscapeDataString("v" + _stageVersion) + "/" + EscapePath(rel), false), req =>
            {
                if (req.result != UnityWebRequest.Result.Success)
                {
                    Fail(DescribeError(req, "download " + rel), _stageInteractive);
                    return;
                }

                try
                {
                    string dest = Path.Combine(_stageDir, rel.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.WriteAllBytes(dest, req.downloadHandler.data);
                }
                catch (Exception e) { Fail("Could not write " + rel + ": " + e.Message, _stageInteractive); return; }

                _queueIndex++;
                DownloadNextFile();
            });
        }

        static void FinishDownload()
        {
            Progress = 1f;
            try
            {
                File.WriteAllText(Path.Combine(_stageDir, StageCompleteMarker),
                                  _stageVersion + "\n" + DateTime.UtcNow.ToString("u") + "\n");
            }
            catch (Exception e) { Fail("Could not finalise the download: " + e.Message, _stageInteractive); return; }

            State = UpdateState.ReadyToInstall;
            Debug.Log("[Udler Wait Tracker] Version " + _stageVersion + " downloaded and ready to install " +
                      "(Window ▸ Udler ▸ Wait Tracker).");

            if (_stageInteractive) Later(PromptReady);
        }

        // ------------------------------------------------------------------ install
        /// <summary>
        /// Copy the staged version over the live install. Backs up every file it is about to
        /// replace first. Triggers a recompile and domain reload, which is why it is never automatic.
        /// </summary>
        public static bool InstallNow()
        {
            string version = LatestVersion;
            if (!IsNewer(version) || !IsStaged(version))
            {
                LastError = "There is no downloaded update to install.";
                State = UpdateState.Failed;
                return false;
            }

            ResolveInstall();
            if (!CanSelfInstall)
            {
                LastError = "This copy is managed by the Package Manager and can't be overwritten in place.";
                State = UpdateState.Failed;
                return false;
            }

            string stage = StageDir(version);
            var files = new List<string>();
            foreach (var abs in Directory.GetFiles(stage, "*", SearchOption.AllDirectories))
            {
                string rel = abs.Substring(stage.Length).TrimStart(Path.DirectorySeparatorChar, '/')
                                .Replace(Path.DirectorySeparatorChar, '/');
                if (rel == StageCompleteMarker) continue;
                if (!ShouldInstall(rel, _kind)) continue;
                files.Add(rel);
            }

            if (files.Count == 0)
            {
                LastError = "The downloaded update contained nothing to install for this install type.";
                State = UpdateState.Failed;
                return false;
            }

            string backup = Path.Combine(UpdatesRoot(),
                                         "backup-" + Version + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            try
            {
                // Persist stats before the recompile the install is about to trigger.
                WaitTrackerStore.Flush(true);

                foreach (var rel in files)
                {
                    string dst = Path.Combine(_root, rel.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(dst))
                    {
                        string bak = Path.Combine(backup, rel.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(bak));
                        File.Copy(dst, bak, true);
                    }
                }

                foreach (var rel in files)
                {
                    string src = Path.Combine(stage, rel.Replace('/', Path.DirectorySeparatorChar));
                    string dst = Path.Combine(_root, rel.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    File.Copy(src, dst, true);
                }
            }
            catch (Exception e)
            {
                LastError = "Install failed: " + e.Message +
                            (Directory.Exists(backup) ? " A backup of the replaced files is in " + backup : "");
                State = UpdateState.Failed;
                Debug.LogError("[Udler Wait Tracker] " + LastError);
                return false;
            }

            EditorPrefs.SetString(KSkipped, string.Empty);
            Debug.Log("[Udler Wait Tracker] Installed version " + version + " into " + _root +
                      ". Replaced files were backed up to " + backup + ".");

            try { Directory.Delete(stage, true); } catch { /* staging is disposable */ }

            // Let Unity notice the new source. Both paths end in a recompile + domain reload.
            // A plain Refresh only picks up what actually changed — ForceUpdate would reimport the
            // whole project, which is a rude thing for a tool that measures wait time to do.
            if (_kind == InstallKind.EmbeddedPackage || _kind == InstallKind.LocalPackage)
                Client.Resolve();
            AssetDatabase.Refresh();
            return true;
        }

        /// <summary>
        /// For git-URL installs: re-add the package pinned to the new tag. Package Manager does the
        /// fetching, so nothing under Library/PackageCache is written by hand.
        /// </summary>
        public static void UpdateViaPackageManager()
        {
            string version = LatestVersion;
            if (string.IsNullOrEmpty(version)) return;
            Client.Add(GitUrl + "#v" + version);
            Debug.Log("[Udler Wait Tracker] Asked the Package Manager to install " + GitUrl + "#v" + version + ".");
        }

        /// <summary>Stop offering this version until a newer one shows up.</summary>
        public static void SkipVersion()
        {
            string latest = LatestVersion;
            if (string.IsNullOrEmpty(latest)) return;
            EditorPrefs.SetString(KSkipped, latest);
            State = UpdateState.UpToDate;
        }

        /// <summary>True when an update exists that the user hasn't chosen to ignore.</summary>
        public static bool HasPendingUpdate
        {
            get
            {
                if (!IsNewer(LatestVersion)) return false;
                if (State == UpdateState.ReadyToInstall || State == UpdateState.Downloading) return true;
                return !string.Equals(LatestVersion, SkippedVersion, StringComparison.Ordinal);
            }
        }

        // ------------------------------------------------------------------ install location
        static void ResolveInstall()
        {
            if (_installResolved) return;
            _installResolved = true;
            _kind = InstallKind.Unknown;
            _root = null;

            try
            {
                var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(
                    typeof(WaitTrackerUpdater).Assembly);
                if (info != null)
                {
                    _root = info.resolvedPath;
                    switch (info.source)
                    {
                        case PackageSource.Embedded: _kind = InstallKind.EmbeddedPackage;  break;
                        case PackageSource.Local:    _kind = InstallKind.LocalPackage;     break;
                        default:                     _kind = InstallKind.ImmutablePackage; break;
                    }
                    return;
                }
            }
            catch { /* fall through to the Assets/ case */ }

            // Not a package: a drop-in copy somewhere under Assets/. Locate this very script and
            // walk up out of its Editor folder.
            try
            {
                foreach (var guid in AssetDatabase.FindAssets("WaitTrackerUpdater t:MonoScript"))
                {
                    string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                    if (!assetPath.EndsWith("/WaitTrackerUpdater.cs", StringComparison.Ordinal)) continue;

                    string dir  = Path.GetDirectoryName(assetPath);              // Assets/.../Editor
                    string root = Path.GetDirectoryName(dir);                    // Assets/...
                    if (string.IsNullOrEmpty(root)) root = dir;                  // scripts sat at Assets/ root

                    string projectRoot = Directory.GetParent(Application.dataPath).FullName;
                    _root = Path.GetFullPath(Path.Combine(projectRoot, root));
                    _kind = InstallKind.AssetsFolder;
                    return;
                }
            }
            catch { /* leave as Unknown */ }
        }

        /// <summary>Human-readable description of where this copy came from.</summary>
        public static string DescribeInstall()
        {
            switch (Kind)
            {
                case InstallKind.EmbeddedPackage:  return "Embedded package";
                case InstallKind.LocalPackage:     return "Local package";
                case InstallKind.ImmutablePackage: return "Package Manager (git / registry)";
                case InstallKind.AssetsFolder:     return "Drop-in under Assets";
                default:                           return "Unknown";
            }
        }

        // ------------------------------------------------------------------ staging paths
        static string UpdatesRoot()
        {
            return Path.Combine(WaitTrackerStore.GlobalDir, "updates");
        }

        static string StageDir(string version)
        {
            return Path.Combine(UpdatesRoot(), version);
        }

        static bool IsStaged(string version)
        {
            if (string.IsNullOrEmpty(version)) return false;
            try { return File.Exists(Path.Combine(StageDir(version), StageCompleteMarker)); }
            catch { return false; }
        }

        /// <summary>Absolute path of the staged copy, for the "reveal in explorer" button.</summary>
        public static string StagedPath
        {
            get { return IsStaged(LatestVersion) ? StageDir(LatestVersion) : UpdatesRoot(); }
        }

        // ------------------------------------------------------------------ file filters
        // Repo plumbing that has no business being copied into a Unity project.
        static bool IsDistributable(string rel)
        {
            if (rel.Length == 0 || rel[0] == '.') return false;   // .gitignore, .gitattributes, .github/
            if (rel.StartsWith("Tools/", StringComparison.Ordinal)) return false;
            if (rel.StartsWith("dist/", StringComparison.Ordinal)) return false;
            return true;
        }

        static bool ShouldInstall(string rel, InstallKind kind)
        {
            if (!IsDistributable(rel)) return false;
            // A drop-in copy owns only its Editor folder; dropping a package.json into Assets/
            // would be confusing at best.
            if (kind == InstallKind.AssetsFolder)
                return rel.StartsWith("Editor/", StringComparison.Ordinal);
            return true;
        }

        static bool IsSafeRelativePath(string p)
        {
            if (string.IsNullOrEmpty(p)) return false;
            if (p.IndexOf('\\') >= 0 || p.IndexOf(':') >= 0 || p[0] == '/') return false;
            foreach (var seg in p.Split('/'))
                if (seg.Length == 0 || seg == "." || seg == "..") return false;
            return true;
        }

        static string EscapePath(string rel)
        {
            var parts = rel.Split('/');
            for (int i = 0; i < parts.Length; i++) parts[i] = Uri.EscapeDataString(parts[i]);
            return string.Join("/", parts);
        }

        // ------------------------------------------------------------------ versions
        /// <summary>True if <paramref name="candidate"/> is a valid version strictly newer than the running one.</summary>
        public static bool IsNewer(string candidate)
        {
            return !string.IsNullOrEmpty(candidate) && Compare(candidate, Version) > 0;
        }

        /// <summary>Strip a leading "v" and any build metadata, so "v1.2.3+abc" becomes "1.2.3".</summary>
        public static string Normalize(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return string.Empty;
            string s = tag.Trim();
            if (s.Length > 0 && (s[0] == 'v' || s[0] == 'V')) s = s.Substring(1);
            int plus = s.IndexOf('+');
            if (plus >= 0) s = s.Substring(0, plus);
            return s;
        }

        /// <summary>
        /// Semver-ish comparison: numeric release parts first, then "1.2.0" &gt; "1.2.0-rc1"
        /// (a release outranks its own pre-releases). Non-numeric parts sort as 0.
        /// </summary>
        public static int Compare(string a, string b)
        {
            string preA, preB;
            int[] na = Parse(Normalize(a), out preA);
            int[] nb = Parse(Normalize(b), out preB);

            int len = Math.Max(na.Length, nb.Length);
            for (int i = 0; i < len; i++)
            {
                int va = i < na.Length ? na[i] : 0;
                int vb = i < nb.Length ? nb[i] : 0;
                if (va != vb) return va < vb ? -1 : 1;
            }

            bool hasA = !string.IsNullOrEmpty(preA), hasB = !string.IsNullOrEmpty(preB);
            if (hasA != hasB) return hasA ? -1 : 1;             // 1.0.0 beats 1.0.0-rc1
            return string.CompareOrdinal(preA ?? "", preB ?? "");
        }

        static int[] Parse(string v, out string prerelease)
        {
            prerelease = null;
            int dash = v.IndexOf('-');
            if (dash >= 0) { prerelease = v.Substring(dash + 1); v = v.Substring(0, dash); }

            var parts = v.Split('.');
            var nums = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                int n;
                nums[i] = int.TryParse(parts[i], System.Globalization.NumberStyles.Integer,
                                       System.Globalization.CultureInfo.InvariantCulture, out n) ? n : 0;
            }
            return nums;
        }

        // ------------------------------------------------------------------ request pump
        static UnityWebRequest _req;
        static Action<UnityWebRequest> _onDone;
        static double _reqStarted;

        static UnityWebRequest Get(string url, bool json)
        {
            var r = UnityWebRequest.Get(url);
            // GitHub rejects requests without a User-Agent outright.
            r.SetRequestHeader("User-Agent", "UdlerWaitTracker/" + Version);
            if (json)
            {
                r.SetRequestHeader("Accept", "application/vnd.github+json");
                r.SetRequestHeader("X-GitHub-Api-Version", "2022-11-28");
            }
            r.timeout = RequestTimeout;
            return r;
        }

        static void Send(UnityWebRequest r, Action<UnityWebRequest> onDone)
        {
            Abort();
            _req = r;
            _onDone = onDone;
            _reqStarted = EditorApplication.timeSinceStartup;
            r.SendWebRequest();

            EditorApplication.update -= Pump;
            EditorApplication.update += Pump;
        }

        static void Pump()
        {
            if (_req == null) { EditorApplication.update -= Pump; return; }

            if (!_req.isDone)
            {
                // Belt and braces: UnityWebRequest.timeout should fire first, but a stalled
                // connection must never leave the updater stuck in Checking/Downloading forever.
                if (EditorApplication.timeSinceStartup - _reqStarted > RequestTimeout + 10.0)
                {
                    var stalled = _req;
                    _req = null; _onDone = null;
                    EditorApplication.update -= Pump;
                    try { stalled.Abort(); stalled.Dispose(); } catch { }
                    Fail("The request timed out.", false);
                }
                return;
            }

            EditorApplication.update -= Pump;
            var done = _req;
            var cb = _onDone;
            _req = null; _onDone = null;

            try { if (cb != null) cb(done); }
            catch (Exception e) { Fail("Unexpected error: " + e.Message, false); }
            finally { done.Dispose(); }
        }

        static void Abort()
        {
            EditorApplication.update -= Pump;
            if (_req == null) return;
            var r = _req;
            _req = null; _onDone = null;
            try { r.Abort(); r.Dispose(); } catch { }
        }

        // ------------------------------------------------------------------ errors & dialogs
        static void Fail(string message, bool interactive)
        {
            LastError = message;
            State = UpdateState.Failed;
            Progress = 0f;
            if (interactive)
                Later(() => EditorUtility.DisplayDialog("Udler Wait Tracker", message, "OK"));
            else
                Debug.LogWarning("[Udler Wait Tracker] Update check: " + message);
        }

        static string DescribeError(UnityWebRequest req, string what)
        {
            if (req.responseCode == 403 || req.responseCode == 429)
                return "GitHub is rate-limiting this machine. Try again in an hour, or update manually from " + ReleaseUrl;
            if (req.responseCode == 404)
                return "Couldn't " + what + ": the release wasn't found on GitHub.";
            if (req.responseCode > 0)
                return "Couldn't " + what + " (HTTP " + req.responseCode + ").";
            return "Couldn't " + what + ": " + req.error;
        }

        static void PromptAvailable()
        {
            if (EditorUtility.DisplayDialog("Udler Wait Tracker",
                    "Version " + LatestVersion + " is available (you have " + Version + ").",
                    "Download", "Later"))
                DownloadNow();
        }

        static void PromptReady()
        {
            if (EditorUtility.DisplayDialog("Udler Wait Tracker",
                    "Version " + LatestVersion + " has been downloaded.\n\n" +
                    "Installing replaces the files in:\n" + InstallRoot +
                    "\n\nUnity will recompile straight afterwards.",
                    CanSelfInstall ? "Install now" : "Open release page", "Later"))
            {
                if (CanSelfInstall) InstallNow();
                else Application.OpenURL(ReleaseUrl);
            }
        }

        static void Later(Action a)
        {
            EditorApplication.delayCall += () => a();
        }

        static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            s = s.Replace("\r\n", "\n");
            return s.Length <= max ? s : s.Substring(0, max) + "\n…";
        }

        // ------------------------------------------------------------------ GitHub DTOs
        // JsonUtility silently ignores fields it doesn't know about, so these only declare
        // the handful we actually read. It also assigns them by reflection, which the compiler
        // can't see — hence the suppressed "never assigned" warnings.
#pragma warning disable 0649

        [Serializable]
        class GhRelease
        {
            public string tag_name;
            public string body;
            public string html_url;
        }

        [Serializable]
        class GhTree
        {
            public GhTreeEntry[] tree;
            public bool truncated;
        }

        [Serializable]
        class GhTreeEntry
        {
            public string path;
            public string type; // "blob" | "tree"
        }

#pragma warning restore 0649
    }
}
