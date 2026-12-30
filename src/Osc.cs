using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace VRCSoundboard
{
    class Param
    {
        public string Name; public char Type; public double Value; public DateTime Changed;
        public string ValueText { get { return Type == 'b' ? (Value > 0.5 ? "on" : "off") : Type == 'i' ? Value.ToString("0") : Value.ToString("0.000"); } }
        public string TypeText { get { return Type == 'b' ? "on/off" : Type == 'i' ? "number" : "decimal"; } }
    }

    // Receives avatar parameters from VRChat over OSC.
    class OscReceiver : IDisposable
    {
        public delegate void ParamHandler(string name, bool hadOld, double old, double now);
        public event ParamHandler ParamChanged;
        public event Action AvatarChanged;
        public event Action<string> AvatarKnown;            // the avatar id, on a change or when first found out
        volatile bool avatarSeen;
        void Known(string id) { avatarSeen = true; var h = AvatarKnown; if (h != null && id != "") h(id); }
        public DateTime LastPacket;
        public int Port;
        readonly Dictionary<string, Param> values = new Dictionary<string, Param>();
        DateTime quietUntil; int generation;
        Socket sock; OscQuery query; volatile bool closed;

        public void Start(int fixedPort)
        {
            sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try { sock.Bind(new IPEndPoint(IPAddress.Loopback, fixedPort)); }
            catch (SocketException) { sock.Close(); throw new Exception("Port " + fixedPort + " is already used by another program. Use the Automatic connection instead."); }
            sock.ReceiveBufferSize = 1 << 20;
            Port = ((IPEndPoint)sock.LocalEndPoint).Port;
            new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
            if (fixedPort == 0) { query = new OscQuery(Port, delegate { return (DateTime.UtcNow - LastPacket).TotalSeconds < 60; }); query.NeedAvatar = delegate { return !avatarSeen || query.VrcPort == 0; }; query.AvatarFound = delegate(string id) { ReadValues(); if (!avatarSeen) Known(id); }; query.Start(); }
            Log.Write("Listening for VRChat on UDP " + Port + (fixedPort == 0 ? " (OSCQuery)" : " (fixed)"));
        }

        public void Dispose() { closed = true; if (query != null) query.Dispose(); if (sock != null) sock.Close(); }

        public List<Param> Snapshot()
        {
            var l = new List<Param>();
            lock (values) foreach (var p in values.Values) l.Add(new Param { Name = p.Name, Type = p.Type, Value = p.Value, Changed = p.Changed });
            return l;
        }

        // Current value, or null if VRChat has not reported this parameter for the current avatar.
        public double? Get(string name) { lock (values) { Param p; return values.TryGetValue(name, out p) ? p.Value : (double?)null; } }

        public char TypeOf(string name) { lock (values) { Param p; return values.TryGetValue(name, out p) ? p.Type : 'b'; } }

        // VRChat only sends changes, so read the rest from it. Never overwrites a received value and never plays anything.
        void ReadValues()
        {
            int g = generation; var l = query == null ? null : query.ReadValues(); if (l == null) return;
            lock (values) if (g == generation) foreach (var p in l) if (!values.ContainsKey(p.Name)) values[p.Name] = p;
        }

        void Loop()
        {
            var b = new byte[65536];
            while (!closed)
            {
                try { int n = sock.Receive(b); Packet(b, 0, n); }
                catch (SocketException) { if (!closed) Thread.Sleep(5); }
                catch (ObjectDisposedException) { return; }
                catch (Exception ex) { Log.Write("OSC: " + ex.Message); }
            }
        }

        static int Int(byte[] b, int p) { return (b[p] << 24) | (b[p + 1] << 16) | (b[p + 2] << 8) | b[p + 3]; }
        static string Str(byte[] b, ref int p, int end)
        {
            int s = p; while (p < end && b[p] != 0) p++;
            string r = Encoding.UTF8.GetString(b, s, p - s);
            p = s + ((p - s) / 4 + 1) * 4;
            return r;
        }

        void Packet(byte[] b, int p, int end)
        {
            if (end - p < 4) return;
            if (b[p] == '#')
            {
                p += 16;
                while (p + 4 <= end)
                {
                    int len = Int(b, p); p += 4;
                    if (len <= 0 || len > end - p) return;
                    Packet(b, p, p + len); p += len;
                }
                return;
            }
            string addr = Str(b, ref p, end);
            if (p >= end || b[p] != ',') return;
            string tags = Str(b, ref p, end);
            LastPacket = DateTime.UtcNow;
            if (addr == "/avatar/change")
            {
                // The new avatar's saved toggles arrive in a burst; remember them without playing anything.
                lock (values) { values.Clear(); generation++; quietUntil = DateTime.UtcNow.AddSeconds(2); }
                var ac = AvatarChanged; if (ac != null) ac();
                ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(2500); if (!closed) ReadValues(); });      // after the avatar has loaded
                if (tags.Length > 1 && tags[1] == 's' && p < end) Known(Str(b, ref p, end));
                return;
            }
            const string pre = "/avatar/parameters/";
            if (!addr.StartsWith(pre, StringComparison.Ordinal) || tags.Length < 2) return;
            double v; char type;
            switch (tags[1])
            {
                case 'T': v = 1; type = 'b'; break;
                case 'F': v = 0; type = 'b'; break;
                case 'i': if (p + 4 > end) return; v = Int(b, p); type = 'i'; break;
                case 'f': if (p + 4 > end) return; v = BitConverter.ToSingle(new[] { b[p + 3], b[p + 2], b[p + 1], b[p] }, 0); type = 'f'; break;
                default: return;
            }
            string name = addr.Substring(pre.Length);
            bool had, quiet; double old = 0;
            lock (values)
            {
                Param q;
                had = values.TryGetValue(name, out q);
                if (had) old = q.Value; else values[name] = q = new Param { Name = name };
                q.Type = type; q.Value = v;
                if (!had || old != v) q.Changed = DateTime.UtcNow;
                quiet = DateTime.UtcNow < quietUntil;
            }
            if (quiet || (had && old == v)) return;
            var h = ParamChanged; if (h != null) h(name, had, old, v);
        }
    }

    // Lets VRChat discover this app (mDNS + a small local web server), so it does not need port 9001
    // and can run next to face tracking and other OSC programs.
    class OscQuery : IDisposable
    {
        static readonly IPAddress Group = IPAddress.Parse("224.0.0.251");
        const string Json = "_oscjson._tcp.local", Udp = "_osc._udp.local";
        readonly int oscPort; readonly Func<bool> connected;
        readonly string name = "VRC-Soundboard-" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpperInvariant();
        readonly object gate = new object();
        List<IPAddress> nics = new List<IPAddress>();
        TcpListener http; Socket mdns; Timer timer; int httpPort; volatile bool closed; int ticks;

        public Func<bool> NeedAvatar; public Action<string> AvatarFound;
        int asking; public volatile int VrcPort;            // VRChat's own web server, 0 = not found (any more)

        static string Fetch(string url)
        {
            var q = (HttpWebRequest)WebRequest.Create(url); q.Timeout = 3000; q.Proxy = null;
            using (var r = q.GetResponse()) using (var s = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) return s.ReadToEnd();
        }
        public List<Param> ReadValues()
        {
            int port = VrcPort; if (port == 0) return null;
            string j; try { j = Fetch("http://127.0.0.1:" + port + "/avatar/parameters"); } catch (WebException) { VrcPort = 0; return null; } catch (IOException) { VrcPort = 0; return null; }
            return ParseValues(j);
        }
        internal static List<Param> ParseValues(string j)
        {
            var l = new List<Param>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(j, @"""FULL_PATH""\s*:\s*""/avatar/parameters/((?:[^""\\]|\\.)+)""[^{}]*?""TYPE""\s*:\s*""([TFif])""[^{}]*?""VALUE""\s*:\s*\[\s*([^\],\s]+)"))
            {
                string v = m.Groups[3].Value; char t = m.Groups[2].Value[0]; double d;
                if (v == "true") d = 1; else if (v == "false") d = 0;
                else if (!double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) continue;
                l.Add(new Param { Name = Avatars.Unescape(m.Groups[1].Value), Type = t == 'i' || t == 'f' ? t : 'b', Value = d });
            }
            return l;
        }

        // VRChat only announces the avatar when it changes, so ask it once if this app was started later.
        void AskAvatar(int port)
        {
            if (Interlocked.Exchange(ref asking, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string answer = Fetch("http://127.0.0.1:" + port + "/avatar/change"); VrcPort = port;
                    {
                        var m = System.Text.RegularExpressions.Regex.Match(answer, "\"VALUE\"\\s*:\\s*\\[\\s*\"([^\"]+)\"");
                        if (m.Success && !closed) AvatarFound(m.Groups[1].Value);
                    }
                }
                catch (WebException) { } catch (IOException) { }
                finally { asking = 0; }
            });
        }
        static byte[] Question()
        {
            var s = new MemoryStream(); W16(s, 0); W16(s, 0); W16(s, 1); W16(s, 0); W16(s, 0); W16(s, 0);
            WName(s, Json); W16(s, 12); W16(s, 1); return s.ToArray();
        }
        void ReadAnswer(byte[] b, int n)
        {
            int p = 12, questions = (b[4] << 8) | b[5], records = ((b[6] << 8) | b[7]) + ((b[8] << 8) | b[9]) + ((b[10] << 8) | b[11]);
            for (int i = 0; i < questions; i++) { RName(b, ref p, n); p += 4; }
            for (int i = 0; i < records; i++)
            {
                string name = RName(b, ref p, n); if (p + 10 > n) return;
                int type = (b[p] << 8) | b[p + 1], len = (b[p + 8] << 8) | b[p + 9]; p += 10; if (p + len > n) return;
                if (type == 33 && len > 6 && name.StartsWith("VRChat-Client", StringComparison.OrdinalIgnoreCase) && name.EndsWith(Json, StringComparison.OrdinalIgnoreCase)) AskAvatar((b[p + 4] << 8) | b[p + 5]);
                p += len;
            }
        }

        public OscQuery(int port, Func<bool> isConnected) { oscPort = port; connected = isConnected; }

        public void Start()
        {
            http = new TcpListener(IPAddress.Loopback, 0); http.Start();
            httpPort = ((IPEndPoint)http.LocalEndpoint).Port;
            new Thread(HttpLoop) { IsBackground = true }.Start();
            mdns = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            mdns.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            mdns.Bind(new IPEndPoint(IPAddress.Any, 5353));
            new Thread(MdnsLoop) { IsBackground = true }.Start();
            timer = new Timer(delegate { Tick(); }, null, 0, 1000);
        }

        // Announce a few times at start, then every 15 s until VRChat is sending.
        void Tick()
        {
            if (closed) return;
            int t = ticks++;
            if (t % 15 == 0) JoinAll();
            if (NeedAvatar() && (t < 3 || t % 5 == 0)) Send(Question(), null);
            if (t < 3 || (t % 15 == 0 && !connected())) { Send(Build(Json, httpPort, 120), null); Send(Build(Udp, oscPort, 120), null); }
        }

        void JoinAll()
        {
            var found = new List<IPAddress>();
            try
            {
                foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (var a in n.GetIPProperties().UnicastAddresses)
                        if (a.Address.AddressFamily == AddressFamily.InterNetwork) found.Add(a.Address);
                }
            }
            catch (NetworkInformationException) { return; }
            lock (gate)
            {
                foreach (var a in found) if (!nics.Contains(a))
                    try { mdns.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(Group, a)); }
                    catch (SocketException) { }
                    catch (ObjectDisposedException) { return; }
                nics = found;
            }
        }

        void Send(byte[] m, IPEndPoint unicast)
        {
            lock (gate)
            {
                try
                {
                    if (unicast != null) { mdns.SendTo(m, unicast); return; }
                    foreach (var a in nics)
                        try
                        {
                            mdns.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, BitConverter.ToInt32(a.GetAddressBytes(), 0));
                            mdns.SendTo(m, new IPEndPoint(Group, 5353));
                        }
                        catch (SocketException) { }
                }
                catch (SocketException) { }
                catch (ObjectDisposedException) { }
            }
        }

        static void W16(Stream s, int v) { s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
        static void WName(Stream s, string n)
        {
            foreach (var l in n.Split('.')) { var b = Encoding.UTF8.GetBytes(l); s.WriteByte((byte)b.Length); s.Write(b, 0, b.Length); }
            s.WriteByte(0);
        }
        static void Record(Stream s, string n, int type, int ttl, Action<Stream> body)
        {
            WName(s, n); W16(s, type); W16(s, 1); W16(s, 0); W16(s, ttl);
            var d = new MemoryStream(); body(d); W16(s, (int)d.Length); d.WriteTo(s);
        }

        byte[] Build(string service, int port, int ttl)
        {
            string inst = name + "." + service, host = name + (service == Json ? ".oscjson.local" : ".osc.local");
            var s = new MemoryStream();
            W16(s, 0); W16(s, 0x8400); W16(s, 0); W16(s, 1); W16(s, 0); W16(s, 3);
            Record(s, service, 12, ttl, delegate(Stream d) { WName(d, inst); });
            Record(s, inst, 33, ttl, delegate(Stream d) { W16(d, 0); W16(d, 0); W16(d, port); WName(d, host); });
            Record(s, inst, 16, ttl, delegate(Stream d) { var t = Encoding.ASCII.GetBytes("txtvers=1"); d.WriteByte((byte)t.Length); d.Write(t, 0, t.Length); });
            Record(s, host, 1, ttl, delegate(Stream d) { d.Write(new byte[] { 127, 0, 0, 1 }, 0, 4); });
            return s.ToArray();
        }

        static string RName(byte[] b, ref int p, int n)
        {
            var sb = new StringBuilder(); int q = p, hops = 0; bool jumped = false;
            while (q < n)
            {
                int l = b[q];
                if (l == 0) { if (!jumped) p = q + 1; return sb.ToString(); }
                if ((l & 0xC0) == 0xC0)
                {
                    if (q + 1 >= n || ++hops > 20) break;
                    if (!jumped) p = q + 2;
                    jumped = true; q = ((l & 0x3F) << 8) | b[q + 1]; continue;
                }
                if (q + 1 + l > n) break;
                if (sb.Length > 0) sb.Append('.');
                sb.Append(Encoding.UTF8.GetString(b, q + 1, l)); q += l + 1;
            }
            throw new InvalidDataException();
        }

        void MdnsLoop()
        {
            var b = new byte[9000];
            while (!closed)
            {
                try
                {
                    EndPoint ep = new IPEndPoint(IPAddress.Any, 0);
                    int n = mdns.ReceiveFrom(b, ref ep);
                    if (n < 12) continue;
                    if ((b[2] & 0x80) != 0) { if (NeedAvatar()) ReadAnswer(b, n); continue; }
                    int count = (b[4] << 8) | b[5], p = 12; bool j = false, u = false;
                    for (int i = 0; i < count; i++)
                    {
                        string q = RName(b, ref p, n); p += 4;
                        if (q.EndsWith(Json, StringComparison.OrdinalIgnoreCase)) j = true;
                        if (q.EndsWith(Udp, StringComparison.OrdinalIgnoreCase)) u = true;
                    }
                    var from = (IPEndPoint)ep;
                    if (from.Port == 5353) from = null;
                    if (j) Send(Build(Json, httpPort, 120), from);
                    if (u) Send(Build(Udp, oscPort, 120), from);
                }
                catch (SocketException) { if (!closed) Thread.Sleep(5); }
                catch (ObjectDisposedException) { return; }
                catch (InvalidDataException) { }
            }
        }

        void HttpLoop()
        {
            while (!closed)
            {
                TcpClient c;
                try { c = http.AcceptTcpClient(); } catch (Exception) { if (closed) return; Thread.Sleep(50); continue; }
                ThreadPool.QueueUserWorkItem(delegate { try { using (c) Serve(c); } catch (Exception) { } });
            }
        }

        void Serve(TcpClient c)
        {
            c.ReceiveTimeout = c.SendTimeout = 3000;
            var s = c.GetStream(); var r = new StreamReader(s, Encoding.ASCII);
            string line = r.ReadLine(); if (line == null) return;
            string h; while (!string.IsNullOrEmpty(h = r.ReadLine())) { }
            var parts = line.Split(' '); string url = parts.Length > 1 ? parts[1] : "/";
            const string change = "{\"FULL_PATH\":\"/avatar/change\",\"ACCESS\":2,\"TYPE\":\"s\"}";
            const string avatar = "{\"FULL_PATH\":\"/avatar\",\"ACCESS\":0,\"CONTENTS\":{\"change\":" + change + "}}";
            string body = null, path = url.Split('?')[0].TrimEnd('/');
            if (url.ToUpperInvariant().Contains("HOST_INFO"))
                body = "{\"NAME\":\"" + name + "\",\"EXTENSIONS\":{\"ACCESS\":true,\"CLIPMODE\":false,\"RANGE\":true,\"TYPE\":true,\"VALUE\":true},\"OSC_IP\":\"127.0.0.1\",\"OSC_PORT\":" + oscPort + ",\"OSC_TRANSPORT\":\"UDP\"}";
            else if (path == "") body = "{\"DESCRIPTION\":\"root node\",\"FULL_PATH\":\"/\",\"ACCESS\":0,\"CONTENTS\":{\"avatar\":" + avatar + "}}";
            else if (path == "/avatar") body = avatar;
            else if (path == "/avatar/change") body = change;
            var data = Encoding.UTF8.GetBytes(body ?? "");
            var head = Encoding.ASCII.GetBytes("HTTP/1.1 " + (body == null ? "404 Not Found" : "200 OK") + "\r\nContent-Type: application/json\r\nContent-Length: " + data.Length + "\r\nConnection: close\r\n\r\n");
            s.Write(head, 0, head.Length); s.Write(data, 0, data.Length);
        }

        public void Dispose()
        {
            if (mdns != null && !closed) { Send(Build(Json, httpPort, 0), null); Send(Build(Udp, oscPort, 0), null); }
            closed = true;
            if (timer != null) timer.Dispose();
            if (http != null) http.Stop();
            if (mdns != null) mdns.Close();
        }
    }
}
