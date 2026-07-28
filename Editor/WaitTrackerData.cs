using System;
using System.Collections.Generic;

namespace Udler.WaitTracker
{
    /// <summary>
    /// Wait / dev-time stats for a single calendar day (local time) of one project.
    /// Serialized by JsonUtility.
    /// </summary>
    [Serializable]
    public class DayRecord
    {
        public string date; // "yyyy-MM-dd" in local time

        public double compileSeconds; public long compileCount;
        public double reloadSeconds;  public long reloadCount;
        public double otherSeconds;   public long otherCount;
        public double devSeconds;

        public double TotalWaitSeconds { get { return compileSeconds + reloadSeconds + otherSeconds; } }
        public long   TotalWaitCount   { get { return compileCount + reloadCount + otherCount; } }
        public double WaitPercent
        {
            get { return devSeconds > 0.0 ? (TotalWaitSeconds / devSeconds) * 100.0 : 0.0; }
        }
    }

    /// <summary>
    /// Accumulated wait / dev-time stats for a single Unity project.
    /// Serialized by Unity's JsonUtility, so only public fields are persisted
    /// (the computed properties are ignored on purpose).
    /// </summary>
    [Serializable]
    public class ProjectRecord
    {
        public string projectId;   // stable GUID, survives project moves/renames
        public string projectName; // folder name (for display)
        public string projectPath; // last known absolute path (for display)

        public long firstSeenUnix;
        public long lastSeenUnix;
        public int  sessionCount;

        // ---- Wait buckets (seconds of wall-clock the editor made you wait) ----
        public double compileSeconds;  public long compileCount;  public double compileLongest;
        public double reloadSeconds;   public long reloadCount;   public double reloadLongest;
        public double otherSeconds;    public long otherCount;    public double otherLongest;

        // Total active development time. Includes the wait time above, so
        // WaitPercent = wait / dev is a meaningful fraction in [0, 100].
        public double devSeconds;

        // Per-day breakdown (one entry per local calendar day this project was worked on).
        public List<DayRecord> days = new List<DayRecord>();

        public double TotalWaitSeconds
        {
            get { return compileSeconds + reloadSeconds + otherSeconds; }
        }

        public long TotalWaitCount
        {
            get { return compileCount + reloadCount + otherCount; }
        }

        public double WaitPercent
        {
            get { return devSeconds > 0.0 ? (TotalWaitSeconds / devSeconds) * 100.0 : 0.0; }
        }
    }

    /// <summary>
    /// Root container persisted to the single user-global JSON file. Keeping every
    /// project in one file is what lets the tool sum totals and compute a global
    /// "% of all dev time spent waiting" across everything you work on.
    /// </summary>
    [Serializable]
    public class GlobalData
    {
        public int schema = 1;
        public List<ProjectRecord> projects = new List<ProjectRecord>();
    }
}
