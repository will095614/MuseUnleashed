#!/usr/bin/env python3
"""Tests for the small Windows helpers that Setup and the Companion App share, and for the questions that
Setup asks Windows when it starts. Nothing on the PC is changed."""
import glob
import os
import re
import shutil
import socket
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from cs_tools import ENGINE_SOURCES, HAS_CSC, WIZARD_SOURCES, compile_cs, icon_resources, repo, run_exe, write_cs  # noqa: E402

DRIVER = r'''using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using MuseUi;
namespace MuseUnleashedSetup {
    static class HelperDriver {
        static readonly string Cmd = WinTools.InSystem("cmd.exe");

        static void Assert(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }

        static int Main(string[] args) {
            Console.OutputEncoding = new UTF8Encoding(false);
            switch (args[0]) {
                case "programs": Programs(args[1]); break;
                case "ports": Ports(int.Parse(args[1]), int.Parse(args[2])); break;
                case "pairing": Pairing(); break;
                case "questions": Questions(args[1]); break;
                case "tailscale": Tailscale(); break;
            }
            Console.WriteLine("PASS");
            return 0;
        }

        static void Programs(string folder) {
            ProgramResult r = HiddenProgram.Run(Cmd, "/c \"echo out& echo err>&2& exit 7\"", 10000);
            Assert(r.ExitCode == 7 && r.Output.Trim() == "out" && r.Errors.Trim() == "err", "Output or exit code lost: " + r.ExitCode + r.Output + r.Errors);
            r = HiddenProgram.Run(WinTools.InSystem("sort.exe"), "", 10000, "b\r\na\r\n");
            Assert(r.Output.Replace("\r", "") == "a\nb\n", "Input did not arrive: " + r.Output);
            r = HiddenProgram.Run(Path.Combine(folder, "missing.exe"), "", 1000);
            Assert(r.ExitCode == -1 && r.Errors.Length > 0, "A missing program must be reported");

            Stopwatch w = Stopwatch.StartNew();
            r = HiddenProgram.Run(WinTools.InSystem("ping.exe"), "-n 30 127.0.0.1", 700);
            Assert(r.ExitCode == -2 && w.ElapsedMilliseconds < 6000, "A program that takes too long must be stopped: " + r.ExitCode + " after " + w.ElapsedMilliseconds);
            // Something left running in the background keeps the output open. That must not hold us up.
            w.Restart();
            r = HiddenProgram.Run(Cmd, "/c \"start /b ping -n 15 127.0.0.1 & echo done\"", 10000);
            Assert(r.ExitCode == 0 && r.Output.Contains("done") && w.ElapsedMilliseconds < 11000, "Waited for a program in the background: " + w.ElapsedMilliseconds);

            // A file with the name of a Windows program next to ours must not be started instead of it.
            Assert(Path.IsPathRooted(WinTools.PowerShell) && File.Exists(WinTools.PowerShell), "PowerShell needs its full path");
        }

        static void Ports(int used, int free) {
            List<TcpPorts.Listener> found = TcpPorts.On(used);
            Assert(found.Count == 2, "Expected the IPv4 and the IPv6 listener, got " + found.Count);
            Assert(found[0].Address.Equals(IPAddress.Loopback) && found[1].Address.Equals(IPAddress.IPv6Loopback), "Wrong addresses: " + found[0].Address + " " + found[1].Address);
            Assert(found[0].Pid == found[1].Pid && found[0].Pid > 0, "Wrong process number");
            Console.WriteLine("PID " + found[0].Pid);
            Assert(TcpPorts.On(free).Count == 0, "Nobody listens on " + free);
        }

        static string Post(PairingServer server, string action, string body) {
            using (WebClient w = new WebClient()) {
                w.Proxy = null;
                try { return w.UploadString("http://127.0.0.1:" + server.ListenPort + "/pair/" + server.SessionId + "/" + action, body); }
                catch (WebException ex) { HttpWebResponse r = ex.Response as HttpWebResponse; return r != null ? ((int)r.StatusCode).ToString() : "closed"; }
            }
        }

        static void Pairing() {
            const string Nonce = "{\"client_nonce\":\"0123456789abcdef\"}";
            ManualResetEvent expired = new ManualResetEvent(false);
            PairingOffer offer = new PairingOffer { Host = "100.64.5.6", Password = "PairingTestPasswordAtLeast32Characters" };
            using (PairingServer server = new PairingServer(offer, 0, 2, false, true)) {
                server.Expired += delegate { expired.Set(); };
                server.Start();
                Assert(!server.Approve(), "Nobody has asked yet");
                Assert(Post(server, "poll", Nonce) == "403", "A stranger must not learn anything");
                Assert(Post(server, "request", "{\"client_nonce\":\"short\"}") == "400", "A short number must be refused");
                Assert(Post(server, "request", Nonce).Contains("pending_approval"), "The request must be accepted");
                Assert(Post(server, "request", Nonce) == "409", "Only one request at a time");
                Assert(!Post(server, "poll", Nonce).Contains("password"), "The password must wait for the approval");
                Assert(Post(server, "other", Nonce) == "404", "Unknown actions must be refused");
                Assert(server.Approve(), "Approving must work now");
                // Muse never comes back. The window has to hear that it is over.
                Assert(expired.WaitOne(8000), "An approved pairing that nobody completes must end as well");
                Assert(Post(server, "poll", Nonce) == "closed", "Nothing may stay open afterwards");
            }
            using (PairingServer server = new PairingServer(offer, 0, 60, false, true)) {
                server.Start();
                Post(server, "request", Nonce);
                server.Approve();
                Assert(Post(server, "poll", Nonce).Contains(offer.Password), "The password must arrive after the approval");
                string again = Post(server, "poll", Nonce);
                Assert(again == "410" || again == "closed", "The password must be handed over only once, got " + again);
            }
            using (PairingServer server = new PairingServer(offer, 0, 60, false, true)) {
                server.Start();
                Post(server, "request", Nonce);
                server.Reject();
                Assert(!server.Approve(), "Declined stays declined");
                Assert(Post(server, "poll", Nonce) == "403", "Muse must hear that it was declined");
            }
            bool refused = false;
            try { new PairingServer(new PairingOffer { Host = "192.168.1.5" }, 0, 5, false); }
            catch (ArgumentException) { refused = true; }
            Assert(refused, "Pairing outside Tailscale must be refused");
            Stopwatch w = Stopwatch.StartNew();
            TemporaryFirewallRule.Remove();
            Assert(w.ElapsedMilliseconds < 5000, "Removing a rule that does not exist must not take " + w.ElapsedMilliseconds + " ms");
        }

        // Answers like Tailscale: one state for each question, and the last one stays. "-" means no answer.
        class FakeTailscale {
            public string AfterStart, AfterUp, AfterLogin; // The states that follow such a command
            public int Waited;
            readonly Queue<string> states = new Queue<string>();
            readonly List<string> calls = new List<string>();

            public FakeTailscale(string first) { Become(first); }

            void Become(string next) {
                if (next == null) return;
                states.Clear();
                foreach (string s in next.Split(' ')) states.Enqueue(s);
            }

            ProgramResult Run(string args, int timeoutMs) {
                lock (states) {
                    ProgramResult r = new ProgramResult { ExitCode = 0 };
                    if (args.StartsWith("status ")) {
                        string s = states.Count > 1 ? states.Dequeue() : states.Peek();
                        bool page = s == "NeedsLogin" && calls.Contains("login");
                        if (s != "-") r.Output = "{\"BackendState\":\"" + s + "\",\"Self\":{\"Online\":" + (s == "Running" ? "true" : "false") +
                            "},\"AuthURL\":\"" + (page ? "https://login.tailscale.com/a/x" : "") + "\"}";
                        return r;
                    }
                    calls.Add(args);
                    if (args == "up") Become(AfterUp);
                    if (args == "login") Become(AfterLogin);
                    if (args == "ip -4" && states.Peek() == "Running") r.Output = "100.64.7.8\r\n";
                    return r;
                }
            }

            public string Connect() {
                string ip;
                try {
                    ip = InstallEngine.ConnectTailscale(Run, delegate { lock (states) { calls.Add("start"); Become(AfterStart); } },
                        delegate(string url) { lock (states) calls.Add("open " + url); }, delegate { }, delegate(int ms) { Waited += ms; Thread.Sleep(1); });
                }
                catch (InvalidOperationException) { ip = "not connected"; }
                return ip + ": " + string.Join(", ", calls.ToArray()).Replace(", set --unattended=true, ip -4", "").Replace("set --unattended=true, ip -4", "nothing to do");
            }
        }

        static void Expect(string expected, FakeTailscale tailscale) {
            string got = tailscale.Connect();
            Assert(got == expected, "Expected '" + expected + "' but got '" + got + "'");
        }

        static void Tailscale() {
            const string Page = "open https://login.tailscale.com/a/x";
            Expect("100.64.7.8: nothing to do", new FakeTailscale("Running"));
            // The service has just been started. The user signed in long ago and must not be asked again.
            Expect("100.64.7.8: start", new FakeTailscale("NoState NoState Starting Running"));
            Expect("100.64.7.8: start", new FakeTailscale("-") { AfterStart = "- NoState Starting Running" });
            Expect("100.64.7.8: up", new FakeTailscale("Stopped") { AfterUp = "Running" });
            Expect("100.64.7.8: login, " + Page, new FakeTailscale("NeedsLogin") { AfterLogin = "NeedsLogin NeedsLogin Starting Running" });
            Expect("100.64.7.8: up, login, " + Page, new FakeTailscale("Stopped") { AfterUp = "NeedsLogin", AfterLogin = "NeedsLogin Running" });
            FakeTailscale nobody = new FakeTailscale("NeedsLogin");
            Expect("not connected: login, " + Page, nobody);
            Assert(nobody.Waited == 180000, "Signing in may take three minutes, waited " + nobody.Waited);
            Expect("not connected: start", new FakeTailscale("-"));
        }

        static void Questions(string root) {
            Assert(Preflight.AccountName(Environment.MachineName.ToLowerInvariant(), "alice") == "alice", "Accounts of this PC go by their plain name");
            Assert(Preflight.AccountName("CORP", "alice") == @"CORP\alice" && Preflight.AccountName("", "alice") == "alice", "Domain accounts need their domain");

            const string Venv = @"C:\MuseUnleashed\jupyter-env", BasePython = @"C:\Program Files\Python312\python.exe";
            Assert(InstallEngine.RunsFrom(Venv, "jupyter-lab.exe", Venv.ToLowerInvariant() + @"\scripts\jupyter-lab.exe", null), "A program inside the environment is ours");
            Assert(InstallEngine.RunsFrom(Venv, "python.exe", BasePython, "\"" + Venv + "\\Scripts\\python.exe\" -m ipykernel_launcher"), "The Python behind the environment is ours");
            Assert(!InstallEngine.RunsFrom(Venv, "notepad.exe", @"C:\Windows\notepad.exe", "notepad " + Venv + @"\pyvenv.cfg"), "An editor must be left alone");
            Assert(!InstallEngine.RunsFrom(Venv, "python.exe", BasePython, "python " + Venv + @"-old\job.py"), "Another folder is not ours");
            Assert(!InstallEngine.RunsFrom(Venv, "System", null, null), "Programs without a path are not ours");

            string sid, elsewhere = Path.Combine(root, "somebody");
            using (System.Security.Principal.WindowsIdentity me = System.Security.Principal.WindowsIdentity.GetCurrent()) sid = me.User.Value;
            Assert(InstallEngine.DesktopOf(elsewhere, sid) == Path.Combine(elsewhere, "Desktop"), "The Desktop of another account must not be used");
            Assert(string.Equals(InstallEngine.DesktopOf(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), sid),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), StringComparison.OrdinalIgnoreCase), "The real Desktop was not found");

            List<int> steps = new List<int>();
            Stopwatch w = Stopwatch.StartNew();
            PreflightReport r = Preflight.Run(delegate(int n) { steps.Add(n); });
            Assert(w.ElapsedMilliseconds < 15000, "Starting takes too long: " + w.ElapsedMilliseconds + " ms");
            Assert(steps.Count == Preflight.RunSteps - 1, "The progress bar expects " + Preflight.RunSteps + " steps");
            Assert(r.InteractiveUserSid.StartsWith("S-1-") && Directory.Exists(r.InteractiveUserProfile), "No user found");
            Assert(r.ExecutionPolicySummary.StartsWith("MachinePolicy="), "No policy found");

            // After a failed update the new source files stay, but the restored app is the old one.
            string bridge = Path.Combine(root, "MuseBridge"), tray = Path.Combine(bridge, "Tray"), scripts = Path.Combine(root, "scripts");
            Directory.CreateDirectory(tray);
            Directory.CreateDirectory(scripts);
            Assert(Preflight.InstalledCommit(root) == "", "Nothing is installed yet");
            File.WriteAllText(Path.Combine(bridge, "build-commit.txt"), "new222\n");
            Assert(Preflight.InstalledCommit(root) == "new222", "Older installations only have the file");
            string settings = Path.Combine(tray, "MuseBridgeTray.settings.json");
            File.WriteAllText(settings, "{\"BuildCommit\":\"old111\"}");
            Assert(Preflight.InstalledCommit(root) == "old111", "The app itself knows best");
            File.WriteAllText(settings, "{broken");
            Assert(Preflight.InstalledCommit(root) == "", "Broken settings must not look like the current version");
            File.WriteAllText(settings, "{\"BuildCommit\":\"old111\"}");

            // The stand-in for Python reports two steps and a clean result (see main in the Python part).
            foreach (bool reportsSteps in new bool[] { true, false }) {
                File.WriteAllText(Path.Combine(scripts, "check-all.py"), reportsSteps ? "MUSE_CHECK_PROGRESS" : "older version");
                List<string> heard = new List<string>();
                ExistingHealthReport h = Preflight.RunExistingHealthCheck(root, false, false, "new222", delegate(int n, int all) { lock (heard) heard.Add(n + "/" + all); });
                Assert(h.Status == "healthy_update" && h.InstalledCommit == "old111", "Unexpected result: " + h.Status + " " + h.InstalledCommit);
                Assert(string.Join(" ", heard.ToArray()) == (reportsSteps ? "0/6 1/6 2/6" : "0/1 1/6 2/6"), "Unexpected progress: " + string.Join(" ", heard.ToArray()));
            }
        }
    }
}
'''

CRASHES = r'''using System;
using System.Threading;
using System.Windows.Forms;
namespace MuseUnleashedSetup {
    static class CrashDriver {
        [STAThread]
        static void Main() {
            UiStrings.SetLanguage("en");
            Program.TellForTests = delegate(string text) { Console.WriteLine("TOLD " + text.Replace("\n", " ")); };
            Program.ExplainCrashes();
            int ticks = 0;
            using (System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer()) {
                timer.Interval = 10;
                timer.Tick += delegate {
                    if (++ticks < 4) throw new InvalidOperationException("window, password=SuperSecretPassword123456");
                    timer.Stop();
                    Console.WriteLine("STILL RUNNING");
                    new Thread((ThreadStart)delegate { throw new InvalidOperationException("background"); }).Start();
                };
                timer.Start();
                Application.Run();
            }
        }
    }
}
'''

DOWNLOADS = r'''using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using MuseUi;
namespace MuseUnleashedSetup {
    static class DownloadsDriver {
        [STAThread]
        static void Main(string[] args) {
            Program.TrustOnlyWindows();
            using (WizardForm form = new WizardForm(Preflight.Run())) {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-32000, -32000);
                form.ShowInTaskbar = false;
                form.Show();
                Application.DoEvents();
            }
            string own = AppDomain.CurrentDomain.BaseDirectory;
            foreach (ProcessModule m in Process.GetCurrentProcess().Modules)
                if (m.FileName.StartsWith(own, StringComparison.OrdinalIgnoreCase) && !m.FileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    Console.WriteLine("LOADED " + Path.GetFileName(m.FileName));
            Console.WriteLine("STARTS IN " + HiddenProgram.Run(WinTools.InSystem("cmd.exe"), "/c cd", 20000).Output.Trim());
            Console.WriteLine("PYTHON " + HiddenProgram.Run(args[0], "-c \"import json; print(json.__name__)\"", 20000).Output.Trim());
        }
    }
}
'''

# Stands for any program that somebody placed there. It only leaves a note that it was started.
PLANTED = r'''using System;
using System.IO;
static class Planted {
    static void Main() { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "started.txt"), Path.GetFileName(Environment.GetCommandLineArgs()[0]) + "\n"); }
}
'''

FAKE_PYTHON = r'''using System;
static class FakePython {
    static int Main() {
        Console.Error.WriteLine("PROGRESS 1/6");
        Console.Error.WriteLine("PROGRESS 2/6");
        Console.WriteLine("{\"overall\":\"PASS\",\"failed\":[],\"segments\":[{\"name\":\"Tray\",\"state\":\"PASS\"}]}");
        return 0;
    }
}
'''


@unittest.skipUnless(HAS_CSC, "Windows + csc.exe required")
class WindowsHelperTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.tmp = tempfile.mkdtemp(prefix="muse_helpers_")
        cls.exe = compile_cs(os.path.join(cls.tmp, "driver.exe"), ENGINE_SOURCES + [write_cs(os.path.join(cls.tmp, "Driver.cs"), DRIVER)])

    @classmethod
    def tearDownClass(cls):
        shutil.rmtree(cls.tmp, ignore_errors=True)

    def drive(self, *args):
        res = run_exe([self.exe] + list(args))
        self.assertEqual(res.returncode, 0, res.stdout + res.stderr)
        self.assertIn("PASS", res.stdout)
        return res.stdout

    def test_running_programs(self):
        self.drive("programs", self.tmp)

    def test_who_listens_on_a_port(self):
        with socket.socket(socket.AF_INET) as four, socket.socket(socket.AF_INET6) as six, socket.socket() as probe:
            four.bind(("127.0.0.1", 0))
            port = four.getsockname()[1]
            six.setsockopt(socket.IPPROTO_IPV6, socket.IPV6_V6ONLY, 1)
            six.bind(("::1", port))
            four.listen()
            six.listen()
            probe.bind(("127.0.0.1", 0))  # In use, but nobody listens.
            self.assertIn("PID %d" % os.getpid(), self.drive("ports", str(port), str(probe.getsockname()[1])))

    def test_pairing_always_comes_to_an_end(self):
        self.drive("pairing")

    def test_nothing_next_to_setup_is_used(self):
        """Setup runs as administrator, usually from the Downloads folder, where any website can place a file.
        The planted libraries are copies of the real ones, so using them would do no harm, but it would show."""
        folder = os.path.join(self.tmp, "Downloads")
        os.makedirs(folder)
        exe = compile_cs(os.path.join(folder, "Setup.exe"),
                         WIZARD_SOURCES + [repo("installer", "Program.cs"), write_cs(os.path.join(self.tmp, "Downloads.cs"), DOWNLOADS)],
                         main="MuseUnleashedSetup.DownloadsDriver", resources=icon_resources("MuseUnleashed"))
        system = os.path.join(os.environ["SystemRoot"], "System32")
        for name in ("iphlpapi", "dwmapi", "cryptsp", "cryptbase", "windowscodecs", "uxtheme", "version", "propsys", "profapi"):
            shutil.copy(os.path.join(system, name + ".dll"), folder)
        planted = compile_cs(os.path.join(self.tmp, "planted.exe"), [write_cs(os.path.join(self.tmp, "Planted.cs"), PLANTED)])
        for name in ("netstat", "tasklist", "schtasks", "powershell", "wevtutil", "tailscale", "agy"):
            shutil.copy(planted, os.path.join(folder, name + ".exe"))
        with open(os.path.join(folder, "json.py"), "w", encoding="utf-8") as fh:
            fh.write("print('planted')\n")

        # Some development tools switch off that Windows looks for programs in the current folder first.
        usual = {k: v for k, v in os.environ.items() if k.lower() != "nodefaultcurrentdirectoryinexepath"}
        res = run_exe([exe, sys.executable], cwd=folder, env=usual)
        self.assertEqual(res.stdout.lower().splitlines(), ["starts in " + system.lower(), "python json"], res.stderr)
        # Muse runs the health check from whatever folder it is working in.
        checked = run_exe([sys.executable, repo("scripts", "check-all.py"), "--json", "--install-root", "nothing-here"], cwd=folder, env=usual)
        self.assertIn('"overall"', checked.stdout, checked.stderr)
        self.assertFalse(os.path.exists(os.path.join(folder, "started.txt")), "a program from the current folder was started")

    def test_programs_are_started_by_their_full_path(self):
        bare = re.compile(r'''(?:RunHidden\w*|RunCapture\w*|HiddenProgram\.Run|ProcessStartInfo|Process\.Start)\(\s*@?"([^"\\/:]+)"''')
        self.assertEqual(bare.findall('RunCapture("sc.exe", "x"); RunHidden(@"C:\\Windows\\x.exe"); Process.Start("https://x")'), ["sc.exe"])
        for path in glob.glob(repo("installer", "*.cs")) + glob.glob(repo("MuseBridge", "*.cs")):
            with open(path, encoding="utf-8-sig") as fh:
                self.assertEqual(bare.findall(fh.read()), [], os.path.basename(path))

    def test_connecting_to_tailscale_in_every_situation(self):
        self.drive("tailscale")

    def test_setup_explains_unexpected_errors(self):
        exe = compile_cs(os.path.join(self.tmp, "crashes.exe"),
                         WIZARD_SOURCES + [repo("installer", "Program.cs"), write_cs(os.path.join(self.tmp, "Crashes.cs"), CRASHES)],
                         main="MuseUnleashedSetup.CrashDriver")
        res = run_exe([exe])
        lines = res.stdout.splitlines()
        self.assertEqual(len(lines), 3, res.stdout + res.stderr)
        self.assertRegex(lines[0], "^TOLD Something unexpected happened: window, .*You can go on")
        self.assertNotIn("SuperSecret", res.stdout)
        self.assertEqual(lines[1], "STILL RUNNING")
        self.assertRegex(lines[2], "^TOLD Setup has to close .*background")
        self.assertEqual(res.returncode, 1)

    def test_questions_to_windows_and_the_installed_version(self):
        root = os.path.join(self.tmp, "installed")
        os.makedirs(os.path.join(root, "jupyter-env", "Scripts"))
        compile_cs(os.path.join(root, "jupyter-env", "Scripts", "python.exe"), [write_cs(os.path.join(self.tmp, "FakePython.cs"), FAKE_PYTHON)])
        self.drive("questions", root)


if __name__ == "__main__":
    unittest.main()
