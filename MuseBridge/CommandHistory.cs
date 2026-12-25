// CommandHistory.cs - Reads the record of commands that Muse ran on this PC.
// MuseBridge/JupyterConfig/command_log.py writes it, one JSON object per line; this file only reads,
// and clears it when the owner asks. Pure .NET Framework 4.x (C# 5.0).
// Keep all comments and identifiers in English; user-facing text lives in TrayStrings.cs.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace MuseBridgeTray
{
    class CommandEntry
    {
        public string Id = "";
        public string Kernel = "";
        public string Client = "";
        public string Code = "";
        public string Expressions = "";
        public DateTime Started;
        // running | ok | error | aborted | disconnected | kernel_closed | kernel_restarted | unknown
        public string Status = "running";
        public string Error = "";
        public long Milliseconds = -1;
        public int TruncatedFrom;

        string summary;

        // First line that says something, for list rows. Rows ask for it whenever they are drawn.
        public string Summary { get { return summary ?? (summary = FirstTellingLine()); } }

        string FirstTellingLine()
        {
            string fallback = "";
            foreach (string raw in Code.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (fallback.Length == 0) fallback = line;
                if (line.StartsWith("#", StringComparison.Ordinal) ||
                    line.StartsWith("import ", StringComparison.Ordinal) ||
                    (line.StartsWith("from ", StringComparison.Ordinal) && line.IndexOf(" import ", StringComparison.Ordinal) > 0))
                    continue;
                return line;
            }
            return fallback;
        }

        // What screen readers announce for a list row.
        public override string ToString() { return Summary; }

        public bool Failed { get { return Status == "error" || Status == "aborted" || Status == "kernel_restarted"; } }
    }

    enum RecorderHealth { Recording, FolderMissing, NotStarted, Error, NoAccess }

    class RecorderState
    {
        public RecorderHealth Health = RecorderHealth.NotStarted;
        public string Detail = "";
        public DateTime StartedUtc = DateTime.MinValue;
    }

    static class CommandHistory
    {
        public const string LogName = "commands.jsonl";
        const string StatusName = "recorder-status.json";
        static readonly string[] LogNamesNewestFirst = new string[] { LogName, "commands.1.jsonl", "commands.2.jsonl" };
        public const int MaxEntries = 500;
        // How much of the end of the log is read. The first part is enough for the list on most PCs.
        const long FirstReadBytes = 512 * 1024;
        const long MaxReadBytes = 8L * 1024 * 1024;

        static JavaScriptSerializer NewSerializer()
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            return ser;
        }

        static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
        }

        static bool TryUtc(string text, out DateTime utc)
        {
            return DateTime.TryParse(text, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out utc);
        }

        // Changes whenever something was written, so the window knows when to reload.
        public static string Signature(string dir)
        {
            StringBuilder sb = new StringBuilder();
            foreach (string name in new string[] { LogName, "commands.1.jsonl", StatusName })
            {
                try
                {
                    FileInfo fi = new FileInfo(Path.Combine(dir, name));
                    sb.Append(fi.Exists ? fi.Length + ":" + fi.LastWriteTimeUtc.Ticks : "-").Append('|');
                }
                catch { sb.Append("?|"); }
            }
            return sb.ToString();
        }

        // The last part of a file, starting at a full line. The server may be writing at the same time.
        internal static string ReadTail(string path, long maxBytes)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long skip = Math.Max(0, fs.Length - maxBytes);
                fs.Seek(skip, SeekOrigin.Begin);
                using (StreamReader sr = new StreamReader(fs, new UTF8Encoding(false)))
                {
                    if (skip > 0) sr.ReadLine();
                    return sr.ReadToEnd();
                }
            }
        }

        // Newest first. Throws UnauthorizedAccessException when this account may not read the folder.
        public static List<CommandEntry> Load(string dir, RecorderState recorder)
        {
            List<CommandEntry> newest = Load(dir, recorder, FirstReadBytes);
            if (newest.Count >= MaxEntries) return newest;
            long stored = 0;
            foreach (string name in LogNamesNewestFirst)
            {
                FileInfo file = new FileInfo(Path.Combine(dir, name));
                if (file.Exists) stored += file.Length;
            }
            return stored > FirstReadBytes ? Load(dir, recorder, MaxReadBytes) : newest;
        }

        static List<CommandEntry> Load(string dir, RecorderState recorder, long budget)
        {
            List<CommandEntry> result = new List<CommandEntry>();
            Dictionary<string, Dictionary<string, object>> ends = new Dictionary<string, Dictionary<string, object>>();
            JavaScriptSerializer ser = NewSerializer();
            foreach (string name in LogNamesNewestFirst)
            {
                string path = Path.Combine(dir, name);
                if (budget <= 0 || result.Count >= MaxEntries) break;
                if (!File.Exists(path)) continue;
                string text = ReadTail(path, budget);
                budget -= text.Length;
                string[] lines = text.Split('\n');
                for (int i = lines.Length - 1; i >= 0 && result.Count < MaxEntries; i--)
                {
                    if (lines[i].Length < 2) continue;
                    Dictionary<string, object> d;
                    try { d = ser.Deserialize<Dictionary<string, object>>(lines[i]); }
                    catch (ArgumentException) { continue; }
                    catch (InvalidOperationException) { continue; }
                    if (d == null) continue;
                    string id = Str(d, "id");
                    if (Str(d, "event") == "end") { ends[id] = d; continue; }
                    if (Str(d, "event") != "start") continue;
                    DateTime utc;
                    if (!TryUtc(Str(d, "time"), out utc)) continue;
                    CommandEntry e = new CommandEntry
                    {
                        Id = id,
                        Kernel = Str(d, "kernel"),
                        Client = Str(d, "client"),
                        Code = Str(d, "code"),
                        Expressions = Str(d, "expressions"),
                        Started = utc.ToLocalTime()
                    };
                    int.TryParse(Str(d, "truncated_from"), out e.TruncatedFrom);
                    Dictionary<string, object> end;
                    if (ends.TryGetValue(id, out end))
                    {
                        e.Status = Str(end, "status");
                        e.Error = Str(end, "error");
                        long ms;
                        if (long.TryParse(Str(end, "ms"), out ms)) e.Milliseconds = ms;
                    }
                    else if (recorder != null && utc < recorder.StartedUtc)
                    {
                        // Jupyter restarted since then, so this command cannot still be running.
                        e.Status = "unknown";
                    }
                    result.Add(e);
                }
            }
            return result;
        }

        // Is the Jupyter that announced the recording still running? Windows gives the numbers of finished
        // processes to new ones, so a process that started later is not the one.
        static bool IsRecorder(int pid, DateTime announcedUtc)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    if (!p.ProcessName.StartsWith("python", StringComparison.OrdinalIgnoreCase) &&
                        !p.ProcessName.StartsWith("jupyter", StringComparison.OrdinalIgnoreCase)) return false;
                    try { return p.StartTime.ToUniversalTime() <= announcedUtc.AddSeconds(5); }
                    catch (Win32Exception) { return true; } // An elevated process does not tell; its name has to do.
                }
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        public static RecorderState GetState(string dir, bool jupyterRunning)
        {
            RecorderState s = new RecorderState();
            try
            {
                if (!Directory.Exists(dir)) { s.Health = RecorderHealth.FolderMissing; return s; }
                string path = Path.Combine(dir, StatusName);
                if (!File.Exists(path)) return s;
                Dictionary<string, object> d = NewSerializer().Deserialize<Dictionary<string, object>>(ReadTail(path, 65536));
                DateTime utc;
                if (TryUtc(Str(d, "started_at"), out utc)) s.StartedUtc = utc;
                if (Str(d, "state") == "error")
                {
                    s.Health = RecorderHealth.Error;
                    s.Detail = Str(d, "error");
                    return s;
                }
                int pid;
                int.TryParse(Str(d, "pid"), out pid);
                // A leftover file from an earlier run does not mean the current server is recording.
                s.Health = (jupyterRunning && !IsRecorder(pid, s.StartedUtc)) ? RecorderHealth.NotStarted : RecorderHealth.Recording;
            }
            catch (UnauthorizedAccessException) { s.Health = RecorderHealth.NoAccess; }
            catch (Exception ex) { s.Health = RecorderHealth.Error; s.Detail = ex.Message; }
            return s;
        }

        // Deletes the stored commands. Recording continues with an empty list.
        public static void Clear(string dir)
        {
            foreach (string name in LogNamesNewestFirst)
            {
                string path = Path.Combine(dir, name);
                for (int attempt = 0; File.Exists(path); attempt++)
                {
                    try { File.Delete(path); }
                    catch (IOException)
                    {
                        if (attempt >= 20) throw;
                        Thread.Sleep(25);
                    }
                }
            }
        }
    }
}
