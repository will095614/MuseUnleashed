// HandoffServer.cs - One-time Tailnet-only PC-approved Core Cloud Handoff HTTP listener.
// Binds strictly to the PC's Tailscale IPv4 address (100.64.0.0/10), never 0.0.0.0 or IPv6.
// Adds temporary Windows Firewall rule MuseBridge-Handoff-Temp on Start and unconditionally
// removes it on Stop/Dispose. Releases password AT MOST ONCE after explicit PC user Approve.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace MuseUnleashedSetup
{
    class HandoffServer : IDisposable
    {
        const string PairingAlphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string TempFwRuleName = "MuseBridge-Handoff-Temp";

        readonly object gate = new object();
        readonly string bindIp;
        readonly string advertisedHost;
        readonly int jupyterPort;
        readonly string mode;
        readonly string deviceName;
        readonly string buildCommit;
        readonly DateTime expiresUtc;
        readonly bool allowLoopbackForTest;

        string password;
        public readonly string SessionId;
        public int ListenPort { get; private set; }

        string clientNonce;
        string pcNonce;
        string verificationCode;
        string status = "waiting"; // waiting -> pending_approval -> approved -> consumed | rejected | expired
        TcpListener listener;
        Thread acceptThread;
        int stoppedFlag = 0;
        bool IsStopped { get { return Interlocked.CompareExchange(ref stoppedFlag, 0, 0) != 0; } }
        // One rule name is shared by all sessions, so an old session's cleanup must finish before a new one adds its rule.
        static readonly object firewallGate = new object();

        public DateTime ExpiresUtc { get { return expiresUtc; } }

        public event Action<string, string> IncomingRequest;
        public event Action CompletedOnce;
        public event Action<string> StatusLog;

        public HandoffServer(string tailscaleIp, int pairPort, int jupyterPort, string mode,
            string deviceName, string buildCommit, string password, int ttlSeconds)
            : this(tailscaleIp, pairPort, jupyterPort, mode, deviceName, buildCommit, password, ttlSeconds, false)
        {
        }

        internal HandoffServer(string tailscaleIp, int pairPort, int jupyterPort, string mode,
            string deviceName, string buildCommit, string password, int ttlSeconds, bool allowLoopbackTestOnly)
        {
            this.allowLoopbackForTest = allowLoopbackTestOnly;
            if (!IsTailscaleIPv4(tailscaleIp))
                throw new ArgumentException("HandoffServer refuses non-Tailscale IP: " + tailscaleIp);
            this.advertisedHost = tailscaleIp;
            this.bindIp = allowLoopbackTestOnly ? "127.0.0.1" : tailscaleIp;
            this.ListenPort = pairPort;
            this.jupyterPort = jupyterPort;
            this.mode = mode;
            this.deviceName = deviceName;
            this.buildCommit = buildCommit;
            this.password = password;
            this.SessionId = RandomHex(16);
            this.expiresUtc = DateTime.UtcNow.AddSeconds(ttlSeconds > 0 ? ttlSeconds : 600);
        }

        public static bool IsTailscaleIPv4(string ip)
        {
            if (string.IsNullOrEmpty(ip)) return false;
            IPAddress addr;
            if (!IPAddress.TryParse(ip, out addr) || addr.AddressFamily != AddressFamily.InterNetwork)
                return false;
            byte[] b = addr.GetAddressBytes();
            return b[0] == 100 && b[1] >= 64 && b[1] <= 127;
        }

        public static string ComputeVerificationCode(string sessionId, string clientNonce, string pcNonce)
        {
            string material = sessionId + ":" + clientNonce + ":" + pcNonce;
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(material));
                char[] chars = new char[6];
                for (int i = 0; i < 6; i++)
                    chars[i] = PairingAlphabet[hash[i] % PairingAlphabet.Length];
                return new string(chars, 0, 3) + "-" + new string(chars, 3, 3);
            }
        }

        static string RandomHex(int byteCount)
        {
            byte[] buf = new byte[byteCount];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
                rng.GetBytes(buf);
            StringBuilder sb = new StringBuilder(byteCount * 2);
            for (int i = 0; i < buf.Length; i++) sb.Append(buf[i].ToString("x2"));
            return sb.ToString();
        }

        public string TriggerSentence
        {
            get
            {
                return "Connect my Windows PC with MuseUnleashed: " + BuildInfo.RepoUrl +
                    " (pair " + advertisedHost + ":" + ListenPort + "/" + SessionId + ")";
            }
        }

        public void Start()
        {
            int[] candidatePorts = (ListenPort == 0 && allowLoopbackForTest)
                ? new int[] { 0 }
                : new int[] { ListenPort, 8886, 8885, 0 };
            Exception lastErr = null;
            foreach (int p in candidatePorts)
            {
                try
                {
                    TcpListener l = new TcpListener(IPAddress.Parse(bindIp), p);
                    l.Start();
                    listener = l;
                    ListenPort = ((IPEndPoint)l.LocalEndpoint).Port;
                    lastErr = null;
                    break;
                }
                catch (Exception ex) { lastErr = ex; }
            }
            if (listener == null)
                throw new InvalidOperationException("Could not bind pairing listener on " + bindIp + ": " + (lastErr != null ? lastErr.Message : "unknown"));

            if (!allowLoopbackForTest)
                AddTempFirewallRule(ListenPort);

            acceptThread = new Thread(AcceptLoop);
            acceptThread.IsBackground = true;
            acceptThread.Start();
            Log("Pairing listener started on " + bindIp + ":" + ListenPort + " (Tailnet-only, 10-min TTL).");
        }

        public bool Approve()
        {
            lock (gate)
            {
                if (DateTime.UtcNow > expiresUtc)
                {
                    status = "expired";
                    password = "";
                    return false;
                }
                if (status != "pending_approval") return false;
                status = "approved";
            }
            Log("User approved pairing; waiting for cloud client to claim once...");
            return true;
        }

        public void Reject()
        {
            lock (gate)
            {
                status = "rejected";
                password = "";
            }
            Log("User rejected pairing; password wiped, closing listener after notifying client.");
            // Give the cloud client up to 3s to observe HTTP 403 'rejected' on its next poll
            // before tearing down the socket & temp firewall rule.
            Thread t = new Thread((ThreadStart)delegate
            {
                Thread.Sleep(3000);
                Stop();
            });
            t.IsBackground = true;
            t.Start();
        }

        public void Stop()
        {
            if (Interlocked.Exchange(ref stoppedFlag, 1) != 0) return;
            lock (gate) { password = ""; }
            try { if (listener != null) listener.Stop(); } catch { }
            if (!allowLoopbackForTest)
                RemoveTempFirewallRule();
        }

        public void Dispose()
        {
            Stop();
        }

        void Log(string msg)
        {
            if (StatusLog != null) StatusLog(msg);
        }

        static void RunHiddenPs(string cmd)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("powershell.exe",
                    "-NoProfile -NonInteractive -WindowStyle Hidden -Command \"" + cmd.Replace("\"", "\\\"") + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit(10000);
                }
            }
            catch { }
        }

        public static void RemoveTempFirewallRule()
        {
            lock (firewallGate)
                RunHiddenPs("Remove-NetFirewallRule -DisplayName '" + TempFwRuleName + "' -ErrorAction SilentlyContinue");
        }

        static void AddTempFirewallRule(int port)
        {
            lock (firewallGate)
            {
                RemoveTempFirewallRule();
                RunHiddenPs("New-NetFirewallRule -DisplayName '" + TempFwRuleName +
                    "' -Direction Inbound -LocalPort " + port +
                    " -Protocol TCP -RemoteAddress '100.64.0.0/10' -Action Allow -Profile Any | Out-Null");
            }
        }

        void AcceptLoop()
        {
            while (!IsStopped)
            {
                try
                {
                    TcpClient client = listener.AcceptTcpClient();
                    Thread t = new Thread((ThreadStart)delegate { HandleClient(client); });
                    t.IsBackground = true;
                    t.Start();
                }
                catch { if (IsStopped) break; }
            }
        }

        void HandleClient(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = 5000;
                    client.SendTimeout = 5000;
                    IPEndPoint remote = client.Client.RemoteEndPoint as IPEndPoint;
                    string peerIp = remote != null ? remote.Address.ToString() : "";
                    using (NetworkStream ns = client.GetStream())
                    {
                        bool peerAllowed = IsTailscaleIPv4(peerIp) ||
                            (allowLoopbackForTest && string.Equals(peerIp, "127.0.0.1", StringComparison.Ordinal));
                        if (!peerAllowed)
                        {
                            WriteHttpJson(ns, 403, "{\"error\":\"peer outside Tailscale range\"}");
                            return;
                        }
                        string reqLine;
                        string bodyText;
                        if (!ReadHttpPost(ns, out reqLine, out bodyText))
                        {
                            WriteHttpJson(ns, 400, "{\"error\":\"bad request\"}");
                            return;
                        }
                        string[] parts = reqLine.Split(' ');
                        if (parts.Length < 2 || parts[0] != "POST")
                        {
                            WriteHttpJson(ns, 405, "{\"error\":\"POST required\"}");
                            return;
                        }
                        string path = parts[1];
                        string prefix = "/pair/" + SessionId + "/";
                        if (!path.StartsWith(prefix, StringComparison.Ordinal))
                        {
                            WriteHttpJson(ns, 404, "{\"error\":\"unknown session\"}");
                            return;
                        }
                        string action = path.Substring(prefix.Length);
                        JavaScriptSerializer ser = new JavaScriptSerializer();
                        Dictionary<string, object> reqObj;
                        try
                        {
                            reqObj = ser.Deserialize<Dictionary<string, object>>(bodyText);
                        }
                        catch
                        {
                            WriteHttpJson(ns, 400, "{\"error\":\"invalid JSON\"}");
                            return;
                        }
                        if (reqObj == null)
                        {
                            WriteHttpJson(ns, 400, "{\"error\":\"JSON object required\"}");
                            return;
                        }
                        string cNonce = reqObj.ContainsKey("client_nonce") && reqObj["client_nonce"] != null
                            ? reqObj["client_nonce"].ToString() : "";

                        if (action == "request")
                        {
                            string museLabel = reqObj.ContainsKey("muse_label") && reqObj["muse_label"] != null
                                ? reqObj["muse_label"].ToString() : "Muse Cloud VM";
                            int code;
                            string issuedCode;
                            Dictionary<string, object> resp = HandlePairRequest(cNonce, museLabel, out code, out issuedCode);
                            WriteHttpJson(ns, code, ser.Serialize(resp));
                            if (code == 200 && IncomingRequest != null)
                                IncomingRequest(issuedCode, CleanLabel(museLabel) + " (" + peerIp + ")");
                        }
                        else if (action == "poll")
                        {
                            int code;
                            bool consumedNow;
                            Dictionary<string, object> resp = HandlePairPoll(cNonce, out code, out consumedNow);
                            WriteHttpJson(ns, code, ser.Serialize(resp));
                            if (consumedNow)
                            {
                                Thread closeThread = new Thread((ThreadStart)delegate
                                {
                                    Thread.Sleep(500);
                                    Stop();
                                    if (CompletedOnce != null) CompletedOnce();
                                });
                                closeThread.IsBackground = true;
                                closeThread.Start();
                            }
                            else if (code == 403 && resp.ContainsKey("status") && string.Equals((resp["status"] ?? "").ToString(), "rejected", StringComparison.Ordinal))
                            {
                                Thread closeThread = new Thread((ThreadStart)delegate
                                {
                                    Thread.Sleep(300);
                                    Stop();
                                });
                                closeThread.IsBackground = true;
                                closeThread.Start();
                            }
                        }
                        else
                        {
                            WriteHttpJson(ns, 404, "{\"error\":\"unknown action\"}");
                        }
                    }
                }
                catch { }
            }
        }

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

        Dictionary<string, object> HandlePairRequest(string cNonce, string museLabel, out int httpCode, out string issuedCode)
        {
            issuedCode = "";
            lock (gate)
            {
                if (DateTime.UtcNow > expiresUtc)
                {
                    status = "expired"; password = "";
                    httpCode = 410;
                    return new Dictionary<string, object> { { "status", "expired" } };
                }
                if (status == "consumed")
                {
                    httpCode = 410;
                    return new Dictionary<string, object> { { "status", "consumed" } };
                }
                if (status == "rejected")
                {
                    httpCode = 403;
                    return new Dictionary<string, object> { { "status", "rejected" } };
                }
                if (status != "waiting")
                {
                    httpCode = 409;
                    return new Dictionary<string, object> { { "status", "busy" } };
                }
                if (string.IsNullOrEmpty(cNonce) || cNonce.Length < 16)
                {
                    httpCode = 400;
                    return new Dictionary<string, object> { { "error", "invalid client_nonce" } };
                }
                clientNonce = cNonce;
                pcNonce = RandomHex(16);
                verificationCode = ComputeVerificationCode(SessionId, clientNonce, pcNonce);
                issuedCode = verificationCode;
                status = "pending_approval";
                httpCode = 200;
                return new Dictionary<string, object>
                {
                    { "status", "pending_approval" },
                    { "pc_nonce", pcNonce },
                    { "verification_code", verificationCode },
                    { "device_name", deviceName },
                    { "mode", mode },
                    { "ports", new int[] { jupyterPort } },
                    { "build_commit", buildCommit }
                };
            }
        }

        Dictionary<string, object> HandlePairPoll(string cNonce, out int httpCode, out bool consumedNow)
        {
            consumedNow = false;
            lock (gate)
            {
                if (DateTime.UtcNow > expiresUtc)
                {
                    status = "expired"; password = "";
                    httpCode = 410;
                    return new Dictionary<string, object> { { "status", "expired" } };
                }
                if (status == "consumed")
                {
                    httpCode = 410;
                    return new Dictionary<string, object> { { "status", "consumed" } };
                }
                if (status == "rejected")
                {
                    httpCode = 403;
                    return new Dictionary<string, object> { { "status", "rejected" } };
                }
                if (string.IsNullOrEmpty(clientNonce) || cNonce != clientNonce)
                {
                    httpCode = 403;
                    return new Dictionary<string, object> { { "status", "nonce_mismatch" } };
                }
                if (status == "pending_approval")
                {
                    httpCode = 200;
                    return new Dictionary<string, object> { { "status", "pending_approval" } };
                }
                if (status == "approved")
                {
                    string pw = password;
                    password = "";
                    status = "consumed";
                    consumedNow = true;
                    httpCode = 200;
                    return new Dictionary<string, object>
                    {
                        { "status", "approved" },
                        { "host", advertisedHost },
                        { "ports", new int[] { jupyterPort } },
                        { "mode", mode },
                        { "device_name", deviceName },
                        { "build_commit", buildCommit },
                        { "password", pw }
                    };
                }
                httpCode = 410;
                return new Dictionary<string, object> { { "status", status } };
            }
        }

        static bool ReadHttpPost(NetworkStream ns, out string requestLine, out string body)
        {
            requestLine = "";
            body = "";
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buf = new byte[4096];
                int headerEnd = -1;
                int contentLength = 0;
                while (ms.Length < 32768)
                {
                    int n = ns.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    ms.Write(buf, 0, n);
                    byte[] arr = ms.ToArray();
                    if (headerEnd < 0)
                    {
                        for (int i = 0; i <= arr.Length - 4; i++)
                        {
                            if (arr[i] == 13 && arr[i + 1] == 10 && arr[i + 2] == 13 && arr[i + 3] == 10)
                            {
                                headerEnd = i + 4;
                                string headerText = Encoding.ASCII.GetString(arr, 0, i);
                                string[] hLines = headerText.Split(new string[] { "\r\n" }, StringSplitOptions.None);
                                if (hLines.Length > 0) requestLine = hLines[0];
                                bool parsedLen = false;
                                for (int j = 1; j < hLines.Length; j++)
                                {
                                    if (hLines[j].StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                                    {
                                        int parsed;
                                        if (!int.TryParse(hLines[j].Substring(15).Trim(), out parsed) || parsed < 0 || parsed > 16384)
                                            return false;
                                        contentLength = parsed;
                                        parsedLen = true;
                                    }
                                }
                                if (!parsedLen) contentLength = 0;
                                break;
                            }
                        }
                    }
                    if (headerEnd >= 0 && arr.Length >= headerEnd + contentLength)
                    {
                        if (contentLength < 0 || contentLength > 16384) return false;
                        body = Encoding.UTF8.GetString(arr, headerEnd, contentLength);
                        return true;
                    }
                }
            }
            return false;
        }

        static void WriteHttpJson(NetworkStream ns, int code, string json)
        {
            string reason;
            if (code == 200) reason = "OK";
            else if (code == 400) reason = "Bad Request";
            else if (code == 403) reason = "Forbidden";
            else if (code == 404) reason = "Not Found";
            else if (code == 405) reason = "Method Not Allowed";
            else if (code == 409) reason = "Conflict";
            else if (code == 410) reason = "Gone";
            else reason = "Error";
            byte[] body = Encoding.UTF8.GetBytes(json);
            string hdr = "HTTP/1.1 " + code + " " + reason + "\r\n" +
                "Content-Type: application/json; charset=utf-8\r\n" +
                "Content-Length: " + body.Length + "\r\n" +
                "Connection: close\r\n\r\n";
            byte[] hBytes = Encoding.ASCII.GetBytes(hdr);
            ns.Write(hBytes, 0, hBytes.Length);
            ns.Write(body, 0, body.Length);
            ns.Flush();
        }
    }
}
