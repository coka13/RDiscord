// The chat server. It runs inside the app of whoever clicks "Host".
// Chat and voice both travel over one TCP connection per person, so only one port is used.
// Everything is kept in memory and resets when the host closes the app.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace RDiscord
{
    class ChatServer
    {
        const int MaxHistory = 100;

        class Msg { public string Author; public string Text; public long Time; }

        class Channel
        {
            public string Id, ServerId, Name, Type; // Type is "text" or "voice"
            public List<Msg> Messages = new List<Msg>();
        }

        class Server
        {
            public string Id, Name;
            public List<Channel> Channels = new List<Channel>();
        }

        class Conn
        {
            public int Id;
            public TcpClient Tcp;
            public StreamWriter Writer;
            public IPAddress Address;
            public string Name;
            public string TextChannel;
            public string VoiceChannel;
            public bool Muted;
            public readonly object WriteLock = new object();
        }

        readonly object sync = new object();
        readonly List<Server> servers = new List<Server>();
        readonly Dictionary<int, Conn> conns = new Dictionary<int, Conn>();
        int nextId = 1;
        int nextConnId = 1;
        TcpListener listener;
        volatile bool running;

        public int Port { get; private set; }

        public ChatServer()
        {
            CreateServer("Lobby", new[] { "general", "random", "help" }, new[] { "General", "Chill" });
            CreateServer("Gaming", new[] { "general", "lfg" }, new[] { "General" });
        }

        // Listens on all network adapters. Throws if the ports are taken.
        public void Start(int port)
        {
            listener = new TcpListener(IPAddress.Any, port);
            listener.Start();
            Port = port;
            running = true;
            StartThread(AcceptLoop);
        }

        public void Stop()
        {
            running = false;
            try { listener.Stop(); } catch { }
        }

        static void StartThread(ThreadStart fn)
        {
            Thread t = new Thread(fn);
            t.IsBackground = true;
            t.Start();
        }

        string NewId() { return (nextId++).ToString(); }

        Server CreateServer(string name, string[] text, string[] voice)
        {
            Server s = new Server { Id = NewId(), Name = name };
            foreach (string c in text) s.Channels.Add(new Channel { Id = NewId(), ServerId = s.Id, Name = c, Type = "text" });
            foreach (string c in voice) s.Channels.Add(new Channel { Id = NewId(), ServerId = s.Id, Name = c, Type = "voice" });
            servers.Add(s);
            return s;
        }

        Channel FindChannel(string id)
        {
            foreach (Server s in servers)
                foreach (Channel c in s.Channels)
                    if (c.Id == id) return c;
            return null;
        }

        Server FindServer(string id)
        {
            foreach (Server s in servers) if (s.Id == id) return s;
            return null;
        }

        // ---- TCP: chat ----

        void AcceptLoop()
        {
            while (running)
            {
                TcpClient tcp;
                try { tcp = listener.AcceptTcpClient(); }
                catch { if (!running) return; continue; }
                tcp.NoDelay = true;
                Conn c = new Conn { Tcp = tcp, Address = ((IPEndPoint)tcp.Client.RemoteEndPoint).Address };
                if (c.Address.IsIPv4MappedToIPv6) c.Address = c.Address.MapToIPv4();
                lock (sync) { c.Id = nextConnId++; }
                Conn conn = c;
                StartThread(delegate { ReadLoop(conn); });
            }
        }

        void ReadLoop(Conn c)
        {
            try
            {
                NetworkStream stream = c.Tcp.GetStream();
                c.Writer = new StreamWriter(stream, new UTF8Encoding(false));
                c.Writer.NewLine = "\n";
                StreamReader reader = new StreamReader(stream, new UTF8Encoding(false));
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Length > 10000) continue;
                    string[] f = Protocol.Parse(line);
                    if (f[0] == "V") { RelayVoice(c, f); continue; }
                    lock (sync) { Handle(c, f); }
                }
            }
            catch { }
            finally
            {
                lock (sync)
                {
                    bool wasIn = conns.Remove(c.Id);
                    if (wasIn)
                    {
                        BroadcastUsers();
                        if (c.VoiceChannel != null) BroadcastTree();
                    }
                }
                try { c.Tcp.Close(); } catch { }
            }
        }

        // Called with the lock held
        void Handle(Conn c, string[] f)
        {
            string cmd = f[0];
            if (cmd == "LOGIN" && f.Length >= 2)
            {
                string name = Protocol.Clean(f[1], 24);
                if (name.Length == 0) { Send(c, "ERR", "Pick a username"); return; }
                c.Name = name;
                conns[c.Id] = c;
                Send(c, "WELCOME", c.Id.ToString());
                SendTree(c);
                BroadcastUsers();
                return;
            }
            if (c.Name == null) return; // everything else needs a login

            if (cmd == "JOIN" && f.Length >= 2)
            {
                Channel ch = FindChannel(f[1]);
                if (ch == null || ch.Type != "text") return;
                c.TextChannel = ch.Id;
                StringBuilder sb = new StringBuilder();
                sb.Append(Protocol.Line("HIST", ch.Id)).Append('\n');
                foreach (Msg m in ch.Messages)
                    sb.Append(Protocol.Line("M", ch.Id, m.Author, m.Time.ToString(), m.Text)).Append('\n');
                SendRaw(c, sb.ToString());
            }
            else if (cmd == "MSG" && f.Length >= 3)
            {
                Channel ch = FindChannel(f[1]);
                string text = Protocol.Clean(f[2], 2000);
                if (ch == null || ch.Type != "text" || text.Length == 0) return;
                Msg m = new Msg { Author = c.Name, Text = text, Time = Protocol.NowMs() };
                ch.Messages.Add(m);
                if (ch.Messages.Count > MaxHistory) ch.Messages.RemoveAt(0);
                string line = Protocol.Line("M", ch.Id, m.Author, m.Time.ToString(), m.Text) + "\n";
                foreach (Conn o in conns.Values) if (o.TextChannel == ch.Id) SendRaw(o, line);
            }
            else if (cmd == "TYPING" && f.Length >= 2)
            {
                string line = Protocol.Line("TYPING", f[1], c.Name) + "\n";
                foreach (Conn o in conns.Values) if (o != c && o.TextChannel == f[1]) SendRaw(o, line);
            }
            else if (cmd == "NEWSERVER" && f.Length >= 2)
            {
                string name = Protocol.Clean(f[1], 32);
                if (name.Length == 0) return;
                Server s = CreateServer(name, new[] { "general" }, new[] { "General" });
                BroadcastTree();
                Send(c, "CREATED", s.Id, s.Channels[0].Id);
            }
            else if (cmd == "NEWCHAN" && f.Length >= 4)
            {
                Server s = FindServer(f[1]);
                string type = f[2] == "voice" ? "voice" : "text";
                string name = Protocol.Clean(f[3], 32);
                if (type == "text") name = name.ToLowerInvariant().Replace(' ', '-');
                if (s == null || name.Length == 0) return;
                foreach (Channel x in s.Channels)
                    if (x.Type == type && x.Name == name) { Send(c, "ERR", "That channel already exists"); return; }
                Channel ch = new Channel { Id = NewId(), ServerId = s.Id, Name = name, Type = type };
                s.Channels.Add(ch);
                BroadcastTree();
                Send(c, "CREATED", s.Id, ch.Id);
            }
            else if (cmd == "VJOIN" && f.Length >= 2)
            {
                Channel ch = FindChannel(f[1]);
                if (ch == null || ch.Type != "voice") return;
                c.VoiceChannel = ch.Id;
                c.Muted = false;
                BroadcastTree();
            }
            else if (cmd == "VLEAVE")
            {
                c.VoiceChannel = null;
                BroadcastTree();
            }
            else if (cmd == "VMUTE" && f.Length >= 2)
            {
                c.Muted = f[1] == "1";
                BroadcastTree();
            }
        }

        // The full list of servers, channels and who is in each voice channel
        string TreeText()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("TREEBEGIN\n");
            foreach (Server s in servers)
            {
                sb.Append(Protocol.Line("SRV", s.Id, s.Name)).Append('\n');
                foreach (Channel ch in s.Channels)
                {
                    sb.Append(Protocol.Line("CH", s.Id, ch.Id, ch.Type, ch.Name)).Append('\n');
                    if (ch.Type != "voice") continue;
                    foreach (Conn c in conns.Values)
                        if (c.VoiceChannel == ch.Id)
                            sb.Append(Protocol.Line("VU", ch.Id, c.Id.ToString(), c.Name, c.Muted ? "1" : "0")).Append('\n');
                }
            }
            sb.Append("TREEEND\n");
            return sb.ToString();
        }

        void SendTree(Conn c) { SendRaw(c, TreeText()); }

        void BroadcastTree()
        {
            string text = TreeText();
            foreach (Conn c in conns.Values) SendRaw(c, text);
        }

        void BroadcastUsers()
        {
            SortedSet<string> names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Conn c in conns.Values) names.Add(c.Name);
            List<string> f = new List<string>();
            f.Add("USERS");
            f.AddRange(names);
            string line = Protocol.Line(f.ToArray()) + "\n";
            foreach (Conn c in conns.Values) SendRaw(c, line);
        }

        // Voice: "V <base64 audio>" from a person is passed on as "V <their id> <audio>"
        // to everyone else in the same voice channel. Sent outside the lock to keep chat snappy.
        void RelayVoice(Conn c, string[] f)
        {
            if (f.Length < 2) return;
            List<Conn> targets = new List<Conn>();
            lock (sync)
            {
                if (c.Name == null || c.VoiceChannel == null || c.Muted) return;
                foreach (Conn o in conns.Values)
                    if (o != c && o.VoiceChannel == c.VoiceChannel) targets.Add(o);
            }
            if (targets.Count == 0) return;
            string line = "V\t" + c.Id + "\t" + f[1] + "\n";
            foreach (Conn o in targets) SendRaw(o, line);
        }

        void Send(Conn c, params string[] fields) { SendRaw(c, Protocol.Line(fields) + "\n"); }

        void SendRaw(Conn c, string text)
        {
            lock (c.WriteLock)
            {
                try { c.Writer.Write(text); c.Writer.Flush(); }
                catch { try { c.Tcp.Close(); } catch { } }
            }
        }
    }
}
