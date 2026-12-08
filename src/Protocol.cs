// Shared constants and helpers for the RDiscord network protocol.
//
// Chat and voice use one TCP connection: one line per message, fields separated by tabs.
// Voice lines carry 40 ms of 16-bit PCM audio as base64.
// Hosts announce themselves on the network with a UDP broadcast.
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace RDiscord
{
    static class Protocol
    {
        public const int DefaultPort = 3000;      // TCP port for chat and voice
        public const int DiscoveryPort = 41234;   // UDP broadcast port for finding hosts
        public const string BeaconTag = "RDISCORD1";

        // Audio format: 16 kHz, 16-bit, mono, sent in 40 ms frames
        public const int SampleRate = 16000;
        public const int FrameSamples = 640;
        public const int FrameBytes = FrameSamples * 2;

        public static string Escape(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (c == '\\') sb.Append("\\\\");
                else if (c == '\t') sb.Append("\\t");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else sb.Append(c);
            }
            return sb.ToString();
        }

        public static string Unescape(string s)
        {
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\' && i + 1 < s.Length)
                {
                    char n = s[++i];
                    if (n == 't') sb.Append('\t');
                    else if (n == 'n') sb.Append('\n');
                    else if (n == 'r') sb.Append('\r');
                    else sb.Append(n);
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }

        public static string Line(params string[] fields)
        {
            string[] parts = new string[fields.Length];
            for (int i = 0; i < fields.Length; i++) parts[i] = Escape(fields[i]);
            return string.Join("\t", parts);
        }

        public static string[] Parse(string line)
        {
            string[] parts = line.Split('\t');
            for (int i = 0; i < parts.Length; i++) parts[i] = Unescape(parts[i]);
            return parts;
        }

        public static string Clean(string s, int max)
        {
            if (s == null) return "";
            s = s.Trim();
            return s.Length > max ? s.Substring(0, max) : s;
        }

        public static long NowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        // IPv4 addresses of this computer's network adapters (not loopback)
        public static List<IPAddress> LanAddresses()
        {
            List<IPAddress> list = new List<IPAddress>();
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (UnicastIPAddressInformation a in ni.GetIPProperties().UnicastAddresses)
                {
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address))
                        list.Add(a.Address);
                }
            }
            return list;
        }

        // Broadcast addresses for every local network, plus the global one
        public static List<IPAddress> BroadcastAddresses()
        {
            List<IPAddress> list = new List<IPAddress>();
            list.Add(IPAddress.Broadcast);
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                foreach (UnicastIPAddressInformation a in ni.GetIPProperties().UnicastAddresses)
                {
                    if (a.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(a.Address)) continue;
                    if (a.IPv4Mask == null) continue;
                    byte[] ip = a.Address.GetAddressBytes();
                    byte[] mask = a.IPv4Mask.GetAddressBytes();
                    if (mask.Length != 4) continue;
                    byte[] b = new byte[4];
                    for (int i = 0; i < 4; i++) b[i] = (byte)(ip[i] | (~mask[i] & 255));
                    IPAddress bc = new IPAddress(b);
                    if (!list.Contains(bc)) list.Add(bc);
                }
            }
            return list;
        }
    }
}
