// WinTools.cs - Small Windows helpers shared by MuseUnleashed-Setup.exe and MuseBridgeTray.exe: running
// console programs without a window, and finding out which program listens on a network port.
// Pure .NET Framework 4.x (C# 5.0), zero external dependencies.
// Keep all comments and identifiers in English.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// Libraries of Windows are only taken from Windows itself, never from the folder of the running program.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace MuseUi
{
    // Programs that belong to Windows, by full path. For a bare name Windows looks next to the running program
    // first. Setup usually runs from the Downloads folder, so a planted powershell.exe there would get
    // administrator rights.
    static class WinTools
    {
        public static readonly string PowerShell = InSystem(@"WindowsPowerShell\v1.0\powershell.exe");

        public static string InSystem(string name) { return Path.Combine(Environment.SystemDirectory, name); }
    }

    class ProgramResult
    {
        public int ExitCode = -1; // -1 = could not be started, -2 = took too long and was stopped
        public string Output = "";
        public string Errors = "";
    }

    static class HiddenProgram
    {
        static readonly Regex Progress = new Regex(@"^PROGRESS (\d{1,3})/(\d{1,3})$", RegexOptions.CultureInvariant);

        // Runs a console program without a window and waits for it. onProgress is for check-all.py, which
        // reports lines such as "PROGRESS 2/6" when it is asked to.
        public static ProgramResult Run(string exe, string args, int timeoutMs, string input = null, Action<int, int> onProgress = null)
        {
            ProgramResult result = new ProgramResult();
            StringBuilder output = new StringBuilder(), errors = new StringBuilder();
            CountdownEvent streamsEnded = new CountdownEvent(2); // Not disposed, because a late reader may still signal it.
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.RedirectStandardInput = input != null;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                // Python and others look into the current folder for parts of themselves, and for Setup that is
                // often the Downloads folder. Start in one that only administrators can change.
                psi.WorkingDirectory = Environment.SystemDirectory;
                if (onProgress != null) psi.EnvironmentVariables["MUSE_CHECK_PROGRESS"] = "1";
                using (Process p = new Process())
                {
                    p.StartInfo = psi;
                    p.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
                    {
                        if (e.Data == null) streamsEnded.Signal();
                        else lock (output) output.AppendLine(e.Data);
                    };
                    p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                    {
                        if (e.Data == null) { streamsEnded.Signal(); return; }
                        Match step = onProgress != null ? Progress.Match(e.Data) : Match.Empty;
                        if (step.Success) onProgress(int.Parse(step.Groups[1].Value), int.Parse(step.Groups[2].Value));
                        else lock (errors) errors.AppendLine(e.Data);
                    };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (input != null)
                    {
                        try
                        {
                            p.StandardInput.Write(input);
                            p.StandardInput.Close();
                        }
                        catch (IOException) { } // The program ended without reading. Its exit code tells why.
                    }
                    if (p.WaitForExit(timeoutMs))
                    {
                        // Something the program left running may keep the streams open, so do not wait forever.
                        streamsEnded.Wait(5000);
                        result.ExitCode = p.ExitCode;
                    }
                    else
                    {
                        try { p.Kill(); }
                        catch (InvalidOperationException) { } // Ended just now.
                        catch (System.ComponentModel.Win32Exception) { }
                        p.WaitForExit(3000);
                        result.ExitCode = -2;
                    }
                }
            }
            catch (Exception ex)
            {
                lock (errors) errors.AppendLine(ex.Message);
                result.ExitCode = -1;
            }
            lock (output) result.Output = output.ToString();
            lock (errors) result.Errors = errors.ToString();
            return result;
        }
    }

    // Which programs listen on a TCP port of this PC. Unlike netstat this starts no program, and nothing in
    // the answer depends on the language of Windows.
    static class TcpPorts
    {
        public class Listener
        {
            public IPAddress Address;
            public int Pid;
        }

        [DllImport("iphlpapi.dll")]
        static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sorted, int family, int tableClass, uint reserved);

        const int IPv4 = 2, IPv6 = 23;
        const int ListenersWithPid = 3;
        const uint BufferTooSmall = 122;

        public static List<Listener> On(int port)
        {
            List<Listener> found = new List<Listener>();
            // Where the address, the port, and the process number are in one row, and how long a row is.
            Read(IPv4, port, found, 4, 4, 8, 20, 24);
            Read(IPv6, port, found, 0, 16, 20, 52, 56);
            return found;
        }

        static void Read(int family, int port, List<Listener> found, int addressAt, int addressLength, int portAt, int pidAt, int rowLength)
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, ListenersWithPid, 0);
            for (int attempt = 0; attempt < 5 && size > 0; attempt++)
            {
                size += 20 * rowLength; // Room for programs that start listening at this moment.
                IntPtr table = Marshal.AllocHGlobal(size);
                try
                {
                    uint problem = GetExtendedTcpTable(table, ref size, false, family, ListenersWithPid, 0);
                    if (problem == BufferTooSmall) continue;
                    if (problem != 0) return;
                    int rows = Marshal.ReadInt32(table);
                    for (int i = 0; i < rows; i++)
                    {
                        int row = 4 + i * rowLength;
                        int rowPort = (Marshal.ReadByte(table, row + portAt) << 8) | Marshal.ReadByte(table, row + portAt + 1);
                        if (rowPort != port) continue;
                        byte[] address = new byte[addressLength];
                        Marshal.Copy(IntPtr.Add(table, row + addressAt), address, 0, addressLength);
                        found.Add(new Listener { Address = new IPAddress(address), Pid = Marshal.ReadInt32(table, row + pidAt) });
                    }
                    return;
                }
                finally { Marshal.FreeHGlobal(table); }
            }
        }
    }
}
