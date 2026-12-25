// PairingServer.cs - Hands the connection password to Muse once, after the PC owner approved it.
// Shared by MuseUnleashed-Setup.exe and MuseBridgeTray.exe. The other side is jupyter/handoff.py.
// Listens only on the PC's Tailscale IPv4 address (100.64.0.0/10), never on 0.0.0.0 or IPv6. The temporary
// firewall rule MuseBridge-Handoff-Temp exists only while it listens. Everything ends with the first of:
// password handed over, declined, time is up, or Stop.
// Keep all comments and identifiers in English.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace MuseUi
{
    // What the PC hands over, and what it tells about itself.
    class PairingOffer
    {
        public string Host = "";
        public int JupyterPort = 8888;
        public string Mode = "full";
        public string DeviceName = "";
        public string BuildCommit = "";
        public string RepoUrl = "";
        public string Password = "";
    }

    class PairingServer : IDisposable
    {
        const string CodeAlphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ"; // Without characters that look alike.
        const int MaxClients = 32;

        readonly object gate = new object();
        readonly PairingOffer offer;
        readonly DateTime expiresUtc;
        readonly bool manageFirewall;
        readonly bool loopbackForTest;
        string password; // Emptied as soon as it is handed over or no longer needed.

        public readonly string SessionId = RandomHex(16);
        public int ListenPort { get; private set; }
        public DateTime ExpiresUtc { get { return expiresUtc; } }

        // waiting -> pending_approval -> approved -> consumed, or rejected, or expired
        string status = "waiting";
        string clientNonce;
        string pcNonce;
        TcpListener listener;
        Timer expiryTimer;
        bool firewallRuleAdded;
        int stopped;
        int clients;

        // All of these arrive on background threads.
        public event Action<string, string> IncomingRequest; // Verification code, and who is asking
        public event Action CompletedOnce;
        public event Action Expired;
        public event Action<string> Logged;

        public PairingServer(PairingOffer offer, int port, int secondsToLive, bool manageFirewall)
            : this(offer, port, secondsToLive, manageFirewall, false) { }

        internal PairingServer(PairingOffer offer, int port, int secondsToLive, bool manageFirewall, bool loopbackForTest)
        {
            if (!IsTailscaleIPv4(offer.Host))
                throw new ArgumentException("Pairing refuses an address outside Tailscale: " + offer.Host);
            this.offer = offer;
            this.password = offer.Password;
            this.ListenPort = port;
            this.manageFirewall = manageFirewall && !loopbackForTest;
            this.loopbackForTest = loopbackForTest;
            expiresUtc = DateTime.UtcNow.AddSeconds(secondsToLive > 0 ? secondsToLive : 600);
        }

        public static bool IsTailscaleIPv4(string ip)
        {
            IPAddress address;
            if (string.IsNullOrEmpty(ip) || !IPAddress.TryParse(ip, out address) || address.AddressFamily != AddressFamily.InterNetwork)
                return false;
            byte[] b = address.GetAddressBytes();
            return b[0] == 100 && b[1] >= 64 && b[1] <= 127;
        }

        // Both sides compute this from numbers that both contributed, so the same code on both screens proves
        // that nobody sits in between.
        public static string ComputeVerificationCode(string sessionId, string clientNonce, string pcNonce)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(sessionId + ":" + clientNonce + ":" + pcNonce));
                char[] c = new char[6];
                for (int i = 0; i < c.Length; i++) c[i] = CodeAlphabet[hash[i] % CodeAlphabet.Length];
                return new string(c, 0, 3) + "-" + new string(c, 3, 3);
            }
        }

        static string RandomHex(int byteCount)
        {
            byte[] bytes = new byte[byteCount];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider()) rng.GetBytes(bytes);
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }

        // What the owner pastes to Muse. It contains no secret.
        public string TriggerSentence
        {
            get
            {
                return "Connect my Windows PC with MuseUnleashed: " + offer.RepoUrl +
                    " (pair " + offer.Host + ":" + ListenPort + "/" + SessionId + ")";
            }
        }

        // ==================== START AND STOP ====================
        public void Start()
        {
            IPAddress address = IPAddress.Parse(loopbackForTest ? "127.0.0.1" : offer.Host);
            SocketException problem = null;
            foreach (int port in loopbackForTest && ListenPort == 0 ? new int[] { 0 } : new int[] { ListenPort, 8886, 8885, 0 })
            {
                try
                {
                    TcpListener candidate = new TcpListener(address, port);
                    candidate.Start();
                    listener = candidate;
                    ListenPort = ((IPEndPoint)candidate.LocalEndpoint).Port;
                    break;
                }
                catch (SocketException ex) { problem = ex; }
            }
            if (listener == null)
                throw new InvalidOperationException("Could not open the pairing port on " + address + ": " + (problem != null ? problem.Message : "unknown"));

            string rule = "not managed";
            if (manageFirewall)
            {
                firewallRuleAdded = true; // Also after a failure, so that closing cleans up in any case.
                rule = TemporaryFirewallRule.Add(ListenPort) ? "added" : "could not be added";
            }
            expiryTimer = new Timer(delegate { Expire(); }, null, Math.Max(1000, (int)(expiresUtc - DateTime.UtcNow).TotalMilliseconds), Timeout.Infinite);
            Thread accept = new Thread(AcceptLoop);
            accept.IsBackground = true;
            accept.Start();
            Log("Pairing opened on " + address + ":" + ListenPort + " (Tailscale only, firewall rule " + rule + ")");
        }

        void Expire()
        {
            bool unfinished;
            lock (gate)
            {
                // Approved also counts: Muse never came back for the password.
                unfinished = status == "waiting" || status == "pending_approval" || status == "approved";
                if (unfinished) status = "expired";
                password = "";
            }
            Stop();
            if (unfinished && Expired != null) Expired();
        }

        public bool Approve()
        {
            lock (gate)
            {
                if (status != "pending_approval" || DateTime.UtcNow > expiresUtc) return false;
                status = "approved";
            }
            Log("Pairing approved on the PC; Muse may fetch the password once");
            return true;
        }

        public void Reject()
        {
            lock (gate)
            {
                status = "rejected";
                password = "";
            }
            Log("Pairing declined on the PC");
            StopLater(3000, null); // Muse hears about it when it asks the next time.
        }

        public void Stop()
        {
            if (Interlocked.Exchange(ref stopped, 1) != 0) return;
            lock (gate) password = "";
            if (expiryTimer != null) expiryTimer.Dispose();
            if (listener != null) listener.Stop();
            if (firewallRuleAdded) TemporaryFirewallRule.Remove();
        }

        public void Dispose() { Stop(); }

        void StopLater(int milliseconds, Action then)
        {
            Thread t = new Thread((ThreadStart)delegate
            {
                Thread.Sleep(milliseconds);
                Stop();
                if (then != null) then();
            });
            t.IsBackground = true;
            t.Start();
        }

        void Log(string message) { if (Logged != null) Logged(message); }

        // ==================== REQUESTS ====================
        void AcceptLoop()
        {
            while (Thread.VolatileRead(ref stopped) == 0)
            {
                try
                {
                    TcpClient client = listener.AcceptTcpClient();
                    if (Interlocked.Increment(ref clients) > MaxClients)
                    {
                        Interlocked.Decrement(ref clients);
                        client.Close();
                        continue;
                    }
                    Thread t = new Thread((ThreadStart)delegate
                    {
                        try { using (client) Serve(client); }
                        catch (IOException) { }
                        catch (SocketException) { }
                        catch (ObjectDisposedException) { }
                        finally { Interlocked.Decrement(ref clients); }
                    });
                    t.IsBackground = true;
                    t.Start();
                }
                catch (SocketException) { Thread.Sleep(50); } // Also how Stop ends the waiting.
                catch (InvalidOperationException) { return; }
            }
        }

        void Serve(TcpClient client)
        {
            client.ReceiveTimeout = 5000;
            client.SendTimeout = 5000;
            string peer = ((IPEndPoint)client.Client.RemoteEndPoint).Address.ToString();
            using (NetworkStream stream = client.GetStream())
            {
                if (!IsTailscaleIPv4(peer) && !(loopbackForTest && peer == "127.0.0.1"))
                {
                    Reply(stream, 403, Error("peer outside Tailscale range"));
                    return;
                }
                string requestLine, body;
                if (!ReadRequest(stream, out requestLine, out body)) { Reply(stream, 400, Error("bad request")); return; }
                string[] parts = requestLine.Split(' ');
                if (parts.Length < 2 || parts[0] != "POST") { Reply(stream, 405, Error("POST required")); return; }
                string prefix = "/pair/" + SessionId + "/";
                if (!parts[1].StartsWith(prefix, StringComparison.Ordinal)) { Reply(stream, 404, Error("unknown session")); return; }

                object parsed;
                try { parsed = new JavaScriptSerializer().DeserializeObject(body); }
                catch (ArgumentException) { Reply(stream, 400, Error("invalid JSON")); return; }
                catch (InvalidOperationException) { Reply(stream, 400, Error("invalid JSON")); return; }
                Dictionary<string, object> request = parsed as Dictionary<string, object>;
                if (request == null) { Reply(stream, 400, Error("JSON object required")); return; }

                string nonce = Text(request, "client_nonce");
                int code;
                switch (parts[1].Substring(prefix.Length))
                {
                    case "request":
                        Dictionary<string, object> answer = AnswerRequest(nonce, out code);
                        Reply(stream, code, answer);
                        if (code == 200 && IncomingRequest != null)
                            IncomingRequest((string)answer["verification_code"], CleanLabel(Text(request, "muse_label")) + " (" + peer + ")");
                        return;
                    case "poll":
                        bool handedOver, declined;
                        code = AnswerPoll(nonce, out answer, out handedOver, out declined);
                        Reply(stream, code, answer);
                        if (handedOver) StopLater(500, delegate { if (CompletedOnce != null) CompletedOnce(); });
                        else if (declined) StopLater(300, null);
                        return;
                    default:
                        Reply(stream, 404, Error("unknown action"));
                        return;
                }
            }
        }

        static string Text(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) && v != null ? v.ToString() : "";
        }

        static Dictionary<string, object> Error(string text) { return new Dictionary<string, object> { { "error", text } }; }
        static Dictionary<string, object> State(string text) { return new Dictionary<string, object> { { "status", text } }; }

        // The other side chooses this text, and it is shown next to the Approve button. Keep it one short,
        // plain line, so it cannot pretend to be a message from this program.
        internal static string CleanLabel(string label)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char c in label ?? "")
            {
                if (sb.Length == 40) { sb.Append('\u2026'); break; }
                sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.' ? c : ' ');
            }
            string s = sb.ToString().Trim();
            return s.Length > 0 ? s : "Muse Cloud VM";
        }

        // The states that end every conversation. Returns 0 while pairing is still possible. Call with the gate held.
        int Finished(out Dictionary<string, object> answer)
        {
            if (status != "consumed" && status != "rejected" && DateTime.UtcNow > expiresUtc)
            {
                status = "expired";
                password = "";
            }
            answer = State(status);
            return status == "rejected" ? 403 : status == "consumed" || status == "expired" ? 410 : 0;
        }

        Dictionary<string, object> AnswerRequest(string nonce, out int code)
        {
            lock (gate)
            {
                Dictionary<string, object> answer;
                code = Finished(out answer);
                if (code != 0) return answer;
                if (status != "waiting") { code = 409; return State("busy"); }
                if (nonce.Length < 16) { code = 400; return Error("invalid client_nonce"); }
                clientNonce = nonce;
                pcNonce = RandomHex(16);
                status = "pending_approval";
                code = 200;
                return new Dictionary<string, object>
                {
                    { "status", status },
                    { "pc_nonce", pcNonce },
                    { "verification_code", ComputeVerificationCode(SessionId, clientNonce, pcNonce) },
                    { "device_name", offer.DeviceName },
                    { "mode", offer.Mode },
                    { "ports", new int[] { offer.JupyterPort } },
                    { "build_commit", offer.BuildCommit }
                };
            }
        }

        int AnswerPoll(string nonce, out Dictionary<string, object> answer, out bool handedOver, out bool declined)
        {
            handedOver = false;
            lock (gate)
            {
                int code = Finished(out answer);
                declined = code == 403;
                if (code != 0) return code;
                if (string.IsNullOrEmpty(clientNonce) || nonce != clientNonce) { answer = State("nonce_mismatch"); return 403; }
                if (status != "approved") return 200;
                answer = new Dictionary<string, object>
                {
                    { "status", "approved" },
                    { "host", offer.Host },
                    { "ports", new int[] { offer.JupyterPort } },
                    { "mode", offer.Mode },
                    { "device_name", offer.DeviceName },
                    { "build_commit", offer.BuildCommit },
                    { "password", password }
                };
                password = "";
                status = "consumed";
                handedOver = true;
                return 200;
            }
        }

        // ==================== HTTP ====================
        const int MaxBody = 16384;

        static bool ReadRequest(Stream stream, out string requestLine, out string body)
        {
            requestLine = body = "";
            byte[] data = new byte[2 * MaxBody];
            int length = 0, bodyStart = 0, bodyLength = 0;
            while (length < data.Length)
            {
                int n = stream.Read(data, length, data.Length - length);
                if (n <= 0) return false;
                int from = Math.Max(0, length - 3);
                length += n;
                for (int i = from; bodyStart == 0 && i + 3 < length; i++)
                {
                    if (data[i] != '\r' || data[i + 1] != '\n' || data[i + 2] != '\r' || data[i + 3] != '\n') continue;
                    bodyStart = i + 4;
                    string[] head = Encoding.ASCII.GetString(data, 0, i).Split(new string[] { "\r\n" }, StringSplitOptions.None);
                    requestLine = head[0];
                    foreach (string line in head)
                    {
                        if (!line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!int.TryParse(line.Substring(15).Trim(), out bodyLength) || bodyLength < 0 || bodyLength > MaxBody) return false;
                    }
                }
                if (bodyStart > 0 && length >= bodyStart + bodyLength)
                {
                    body = Encoding.UTF8.GetString(data, bodyStart, bodyLength);
                    return true;
                }
            }
            return false;
        }

        static void Reply(Stream stream, int code, Dictionary<string, object> answer)
        {
            byte[] body = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(answer));
            byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + " " + ((HttpStatusCode)code) + "\r\n" +
                "Content-Type: application/json; charset=utf-8\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
            stream.Write(head, 0, head.Length);
            stream.Write(body, 0, body.Length);
            stream.Flush();
        }
    }

    // The rule that lets Muse reach the pairing port. All sessions share one name, so an old session's cleanup
    // must finish before a new one adds its rule.
    static class TemporaryFirewallRule
    {
        const string Name = "MuseBridge-Handoff-Temp";
        const string Store = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules";
        static readonly object gate = new object();

        // Looks where Windows keeps its rules. Returns null when that is not readable.
        static bool? Exists()
        {
            try
            {
                using (RegistryKey rules = Registry.LocalMachine.OpenSubKey(Store))
                {
                    if (rules == null) return null;
                    foreach (string id in rules.GetValueNames())
                    {
                        string rule = rules.GetValue(id) as string;
                        if (rule != null && rule.IndexOf("|Name=" + Name + "|", StringComparison.Ordinal) >= 0) return true;
                    }
                    return false;
                }
            }
            catch (System.Security.SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (IOException) { return null; }
        }

        static void PowerShell(string command)
        {
            HiddenProgram.Run(WinTools.PowerShell, "-NoProfile -NonInteractive -WindowStyle Hidden -Command \"" + command + "\"", 20000);
        }

        // netsh answers at once and PowerShell takes seconds, so PowerShell only steps in when netsh failed.
        public static bool Add(int port)
        {
            lock (gate)
            {
                Remove();
                HiddenProgram.Run(WinTools.InSystem("netsh.exe"), "advfirewall firewall add rule name=\"" + Name +
                    "\" dir=in action=allow protocol=TCP localport=" + port + " remoteip=100.64.0.0/10 profile=any", 15000);
                if (Exists() == true) return true;
                PowerShell("New-NetFirewallRule -DisplayName '" + Name + "' -Direction Inbound -LocalPort " + port +
                    " -Protocol TCP -RemoteAddress '100.64.0.0/10' -Action Allow -Profile Any | Out-Null");
                return Exists() == true;
            }
        }

        public static void Remove()
        {
            lock (gate)
            {
                if (Exists() == false) return;
                HiddenProgram.Run(WinTools.InSystem("netsh.exe"), "advfirewall firewall delete rule name=\"" + Name + "\"", 15000);
                if (Exists() == false) return;
                PowerShell("Remove-NetFirewallRule -DisplayName '" + Name + "' -ErrorAction SilentlyContinue");
            }
        }
    }
}
