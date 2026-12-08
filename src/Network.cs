// Client side networking: the chat connection and finding hosts on the network.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace RDiscord
{
    // A connection to the chat server. Lines arrive on a background thread.
    class ChatClient
    {
        TcpClient tcp;
        StreamWriter writer;
        readonly object writeLock = new object();

        public string Host { get; private set; }
        public int Port { get; private set; }

        public event Action<string[]> LineReceived;
        public event Action Disconnected;

        // Throws if the host can't be reached within a few seconds
        public void Connect(string host, int port)
        {
            Host = host;
            Port = port;
            tcp = new TcpClient(AddressFamily.InterNetwork);
            IAsyncResult ar = tcp.BeginConnect(host, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(4)))
            {
                tcp.Close();
                throw new IOException("No answer from " + host + ":" + port);
            }
            tcp.EndConnect(ar);
            tcp.NoDelay = true;
            NetworkStream stream = tcp.GetStream();
            writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.NewLine = "\n";
            Thread t = new Thread(delegate () { ReadLoop(stream); });
            t.IsBackground = true;
            t.Start();
        }

        void ReadLoop(NetworkStream stream)
        {
            try
            {
                StreamReader reader = new StreamReader(stream, new UTF8Encoding(false));
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    Action<string[]> h = LineReceived;
                    if (h != null) h(Protocol.Parse(line));
                }
            }
            catch { }
            Action d = Disconnected;
            if (d != null) d();
        }

        public void Send(params string[] fields)
        {
            lock (writeLock)
            {
                try { writer.Write(Protocol.Line(fields) + "\n"); writer.Flush(); }
                catch { }
            }
        }

        public void Close()
        {
            try { tcp.Close(); } catch { }
        }
    }

    class FoundHost
    {
        public string Name;
        public string Address;
        public int Port;
        public DateTime Seen;
        public override string ToString() { return Name + "    " + Address + ":" + Port; }
    }

    // Announces a host on the network every 2 seconds
    class Beacon
    {
        static readonly List<Beacon> running = new List<Beacon>(); // keeps beacons alive
        Timer timer;
        UdpClient udp;

        public void Start(string name, int port)
        {
            lock (running) running.Add(this);
            udp = new UdpClient();
            udp.EnableBroadcast = true;
            byte[] msg = Encoding.UTF8.GetBytes(Protocol.Line(Protocol.BeaconTag, name, port.ToString()));
            timer = new Timer(delegate
            {
                foreach (IPAddress a in Protocol.BroadcastAddresses())
                {
                    try { udp.Send(msg, msg.Length, new IPEndPoint(a, Protocol.DiscoveryPort)); } catch { }
                }
            }, null, 0, 2000);
        }

        public void Stop()
        {
            lock (running) running.Remove(this);
            if (timer != null) timer.Dispose();
            try { udp.Close(); } catch { }
        }
    }

    // Listens for hosts announcing themselves
    class Discovery
    {
        readonly Dictionary<string, FoundHost> found = new Dictionary<string, FoundHost>();
        UdpClient udp;
        volatile bool running;

        public string Error { get; private set; }

        public void Start()
        {
            try
            {
                udp = new UdpClient();
                udp.ExclusiveAddressUse = false;
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, Protocol.DiscoveryPort));
            }
            catch (Exception e)
            {
                Error = e.Message;
                return;
            }
            running = true;
            Thread t = new Thread(Loop);
            t.IsBackground = true;
            t.Start();
        }

        public void Stop()
        {
            running = false;
            try { udp.Close(); } catch { }
        }

        void Loop()
        {
            while (running)
            {
                try
                {
                    IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                    byte[] data = udp.Receive(ref from);
                    string[] f = Protocol.Parse(Encoding.UTF8.GetString(data));
                    int port;
                    if (f.Length < 3 || f[0] != Protocol.BeaconTag || !int.TryParse(f[2], out port)) continue;
                    string key = from.Address + ":" + port;
                    lock (found)
                    {
                        found[key] = new FoundHost
                        {
                            Name = Protocol.Clean(f[1], 40),
                            Address = from.Address.ToString(),
                            Port = port,
                            Seen = DateTime.UtcNow
                        };
                    }
                }
                catch { if (!running) return; }
            }
        }

        // Hosts heard from in the last 6 seconds
        public List<FoundHost> Hosts()
        {
            List<FoundHost> list = new List<FoundHost>();
            lock (found)
            {
                foreach (FoundHost h in found.Values)
                    if ((DateTime.UtcNow - h.Seen).TotalSeconds < 6) list.Add(h);
            }
            list.Sort(delegate (FoundHost a, FoundHost b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return list;
        }
    }
}
