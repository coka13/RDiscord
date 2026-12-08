// Voice: microphone capture and speaker playback using Windows' built-in
// waveIn/waveOut API (winmm.dll), and the voice session that sends audio to the host.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace RDiscord
{
    // Writes voice events to %APPDATA%\RDiscord\voice-log.txt to help with troubleshooting
    static class VoiceLog
    {
        static readonly object sync = new object();

        public static string FilePath
        {
            get
            {
                string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RDiscord");
                System.IO.Directory.CreateDirectory(dir);
                return System.IO.Path.Combine(dir, "voice-log.txt");
            }
        }

        public static void Write(string text)
        {
            try
            {
                lock (sync)
                {
                    string path = FilePath;
                    if (System.IO.File.Exists(path) && new System.IO.FileInfo(path).Length > 1000000) System.IO.File.Delete(path);
                    System.IO.File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + text + Environment.NewLine);
                }
            }
            catch { }
        }
    }

    static class WinMM
    {
        public const int WAVE_MAPPER = -1;
        public const uint WHDR_DONE = 1;
        public const uint WHDR_PREPARED = 2;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        public static readonly int HeaderSize = Marshal.SizeOf(typeof(WAVEHDR));
        public static readonly int FlagsOffset = Marshal.OffsetOf(typeof(WAVEHDR), "dwFlags").ToInt32();
        public static readonly int RecordedOffset = Marshal.OffsetOf(typeof(WAVEHDR), "dwBytesRecorded").ToInt32();

        public static WAVEFORMATEX Format()
        {
            WAVEFORMATEX f = new WAVEFORMATEX();
            f.wFormatTag = 1; // PCM
            f.nChannels = 1;
            f.nSamplesPerSec = Protocol.SampleRate;
            f.wBitsPerSample = 16;
            f.nBlockAlign = 2;
            f.nAvgBytesPerSec = Protocol.SampleRate * 2;
            f.cbSize = 0;
            return f;
        }

        // Allocates a header plus its data buffer in unmanaged memory
        public static IntPtr NewHeader(int bytes)
        {
            WAVEHDR h = new WAVEHDR();
            h.lpData = Marshal.AllocHGlobal(bytes);
            h.dwBufferLength = (uint)bytes;
            IntPtr p = Marshal.AllocHGlobal(HeaderSize);
            Marshal.StructureToPtr(h, p, false);
            return p;
        }

        public static void FreeHeader(IntPtr p)
        {
            WAVEHDR h = (WAVEHDR)Marshal.PtrToStructure(p, typeof(WAVEHDR));
            Marshal.FreeHGlobal(h.lpData);
            Marshal.FreeHGlobal(p);
        }

        public static IntPtr DataOf(IntPtr p) { return Marshal.ReadIntPtr(p, 0); }
        public static uint FlagsOf(IntPtr p) { return (uint)Marshal.ReadInt32(p, FlagsOffset); }
        public static void SetFlags(IntPtr p, uint v) { Marshal.WriteInt32(p, FlagsOffset, (int)v); }
        public static int RecordedOf(IntPtr p) { return Marshal.ReadInt32(p, RecordedOffset); }

        [DllImport("winmm.dll")] public static extern int waveInOpen(out IntPtr h, int dev, ref WAVEFORMATEX fmt, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] public static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveInStart(IntPtr h);
        [DllImport("winmm.dll")] public static extern int waveInReset(IntPtr h);
        [DllImport("winmm.dll")] public static extern int waveInClose(IntPtr h);

        [DllImport("winmm.dll")] public static extern int waveOutOpen(out IntPtr h, int dev, ref WAVEFORMATEX fmt, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] public static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] public static extern int waveOutClose(IntPtr h);

        public static void Check(int result, string what)
        {
            if (result == 0) return;
            string meaning;
            switch (result)
            {
                case 2: meaning = "no audio device found"; break;
                case 4: meaning = "the device is already in use by another app"; break;
                case 6: meaning = "no driver for the device"; break;
                case 32: meaning = "the device doesn't support the audio format"; break;
                default: meaning = "error code " + result; break;
            }
            string msg = what + " failed: " + meaning + " (Windows audio error " + result + ").";
            VoiceLog.Write(msg);
            throw new Exception(msg);
        }
    }

    // Records the microphone in 40 ms frames
    class Recorder
    {
        const int BufferCount = 4;
        IntPtr handle;
        IntPtr[] headers;
        Thread thread;
        volatile bool running;

        public event Action<byte[]> FrameCaptured; // raised on a background thread
        public event Action<string> Failed;

        public void Start()
        {
            WinMM.WAVEFORMATEX fmt = WinMM.Format();
            WinMM.Check(WinMM.waveInOpen(out handle, WinMM.WAVE_MAPPER, ref fmt, IntPtr.Zero, IntPtr.Zero, 0), "Opening the microphone");
            headers = new IntPtr[BufferCount];
            for (int i = 0; i < BufferCount; i++)
            {
                headers[i] = WinMM.NewHeader(Protocol.FrameBytes);
                WinMM.Check(WinMM.waveInPrepareHeader(handle, headers[i], WinMM.HeaderSize), "Preparing the microphone");
                WinMM.Check(WinMM.waveInAddBuffer(handle, headers[i], WinMM.HeaderSize), "Starting the microphone");
            }
            WinMM.Check(WinMM.waveInStart(handle), "Starting the microphone");
            VoiceLog.Write("Microphone opened (16 kHz mono, " + IntPtr.Size * 8 + "-bit process)");
            running = true;
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Start();
        }

        void Loop()
        {
            try
            {
                int next = 0;
                while (running)
                {
                    IntPtr h = headers[next];
                    if ((WinMM.FlagsOf(h) & WinMM.WHDR_DONE) == 0) { Thread.Sleep(5); continue; }
                    int n = WinMM.RecordedOf(h);
                    if (n > 0)
                    {
                        byte[] frame = new byte[n];
                        Marshal.Copy(WinMM.DataOf(h), frame, 0, n);
                        Action<byte[]> cb = FrameCaptured;
                        if (cb != null) cb(frame);
                    }
                    if (!running) break;
                    WinMM.SetFlags(h, WinMM.FlagsOf(h) & ~WinMM.WHDR_DONE);
                    int r = WinMM.waveInAddBuffer(handle, h, WinMM.HeaderSize);
                    if (r != 0) throw new Exception("The microphone stopped (Windows audio error " + r + ").");
                    next = (next + 1) % BufferCount;
                }
            }
            catch (Exception e)
            {
                VoiceLog.Write("Microphone error: " + e);
                Action<string> f = Failed;
                if (f != null) f(e.Message);
            }
        }

        public void Stop()
        {
            if (!running) return;
            running = false;
            thread.Join(500);
            WinMM.waveInReset(handle);
            foreach (IntPtr h in headers)
            {
                WinMM.waveInUnprepareHeader(handle, h, WinMM.HeaderSize);
                WinMM.FreeHeader(h);
            }
            WinMM.waveInClose(handle);
        }
    }

    // Plays audio from everyone else in the channel, mixed together.
    // The sound card's pace drives the loop: each time it finishes a buffer, we mix
    // the next 40 ms frame from each speaker's queue and hand it over.
    class Player
    {
        const int BufferCount = 3; // about 120 ms of latency
        IntPtr handle;
        IntPtr[] headers;
        Thread thread;
        volatile bool running;
        readonly Dictionary<int, Queue<short[]>> queues = new Dictionary<int, Queue<short[]>>();
        readonly Dictionary<int, bool> started = new Dictionary<int, bool>();
        public event Action<string> Failed;

        public void Start()
        {
            WinMM.WAVEFORMATEX fmt = WinMM.Format();
            WinMM.Check(WinMM.waveOutOpen(out handle, WinMM.WAVE_MAPPER, ref fmt, IntPtr.Zero, IntPtr.Zero, 0), "Opening the speakers");
            headers = new IntPtr[BufferCount];
            for (int i = 0; i < BufferCount; i++)
            {
                headers[i] = WinMM.NewHeader(Protocol.FrameBytes);
                WinMM.Check(WinMM.waveOutPrepareHeader(handle, headers[i], WinMM.HeaderSize), "Preparing the speakers");
                Write(headers[i], new byte[Protocol.FrameBytes]); // start with silence
            }
            VoiceLog.Write("Speakers opened");
            running = true;
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Start();
        }

        void Write(IntPtr h, byte[] data)
        {
            Marshal.Copy(data, 0, WinMM.DataOf(h), data.Length);
            WinMM.SetFlags(h, WinMM.FlagsOf(h) & ~WinMM.WHDR_DONE);
            int r = WinMM.waveOutWrite(handle, h, WinMM.HeaderSize);
            if (r != 0) throw new Exception("The speakers stopped (Windows audio error " + r + ").");
        }

        // Called when audio from another person arrives
        public void Add(int speaker, byte[] pcm, int offset)
        {
            int samples = (pcm.Length - offset) / 2;
            short[] frame = new short[samples];
            Buffer.BlockCopy(pcm, offset, frame, 0, samples * 2);
            lock (queues)
            {
                Queue<short[]> q;
                if (!queues.TryGetValue(speaker, out q)) { q = new Queue<short[]>(); queues[speaker] = q; }
                q.Enqueue(frame);
                while (q.Count > 6) q.Dequeue(); // too far behind: drop old audio
            }
        }

        public void Remove(int speaker)
        {
            lock (queues) { queues.Remove(speaker); started.Remove(speaker); }
        }

        byte[] Mix()
        {
            int[] sum = new int[Protocol.FrameSamples];
            lock (queues)
            {
                foreach (KeyValuePair<int, Queue<short[]>> kv in queues)
                {
                    Queue<short[]> q = kv.Value;
                    bool on;
                    started.TryGetValue(kv.Key, out on);
                    // Wait for 2 frames before starting a speaker, to smooth out network jitter
                    if (!on) { if (q.Count >= 2) { on = true; started[kv.Key] = true; } else continue; }
                    if (q.Count == 0) { started[kv.Key] = false; continue; }
                    short[] f = q.Dequeue();
                    for (int i = 0; i < f.Length && i < sum.Length; i++) sum[i] += f[i];
                }
            }
            byte[] outBytes = new byte[Protocol.FrameBytes];
            for (int i = 0; i < sum.Length; i++)
            {
                int v = Math.Max(short.MinValue, Math.Min(short.MaxValue, sum[i]));
                outBytes[i * 2] = (byte)(v & 0xFF);
                outBytes[i * 2 + 1] = (byte)((v >> 8) & 0xFF);
            }
            return outBytes;
        }

        void Loop()
        {
            try
            {
                int next = 0;
                while (running)
                {
                    IntPtr h = headers[next];
                    if ((WinMM.FlagsOf(h) & WinMM.WHDR_DONE) == 0) { Thread.Sleep(5); continue; }
                    if (!running) break;
                    Write(h, Mix());
                    next = (next + 1) % BufferCount;
                }
            }
            catch (Exception e)
            {
                VoiceLog.Write("Speaker error: " + e);
                Action<string> f = Failed;
                if (f != null) f(e.Message);
            }
        }

        public void Stop()
        {
            if (!running) return;
            running = false;
            thread.Join(500);
            WinMM.waveOutReset(handle);
            foreach (IntPtr h in headers)
            {
                WinMM.waveOutUnprepareHeader(handle, h, WinMM.HeaderSize);
                WinMM.FreeHeader(h);
            }
            WinMM.waveOutClose(handle);
        }
    }

    // Sends our microphone to the host and plays what the host passes on from others.
    // Audio travels over the chat connection, so there are no extra ports to open.
    class VoiceSession
    {
        readonly int myId;
        readonly Action<byte[]> send;
        Recorder recorder;
        Player player;
        volatile bool running;
        readonly Dictionary<int, DateTime> lastLoud = new Dictionary<int, DateTime>();

        public volatile bool Muted;

        // Diagnostics, shown in the voice panel
        public volatile string LastError;
        public long FramesCaptured, PacketsSent, PacketsReceived;
        public volatile int MicLevel;            // 0-100, loudness of the last captured frame
        public DateTime StartedAt, LastNonSilentMic, LastReceived;

        public VoiceSession(int myId, Action<byte[]> send)
        {
            this.myId = myId;
            this.send = send;
        }

        public void Start()
        {
            StartedAt = DateTime.UtcNow;
            VoiceLog.Write("Joining voice, my id: " + myId);
            player = new Player();
            recorder = new Recorder();
            player.Failed += delegate (string m) { LastError = m; };
            recorder.Failed += delegate (string m) { LastError = m; };
            running = true;
            try
            {
                player.Start();
                recorder.FrameCaptured += OnFrame;
                recorder.Start();
            }
            catch
            {
                Stop();
                throw;
            }
        }

        void OnFrame(byte[] pcm)
        {
            FramesCaptured++;
            if (FramesCaptured == 1) VoiceLog.Write("First microphone frame captured (" + pcm.Length + " bytes)");
            int peak = 0;
            for (int i = 0; i + 1 < pcm.Length; i += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(pcm, i)));
            MicLevel = Math.Min(100, peak * 100 / 16000);
            if (peak > 0) LastNonSilentMic = DateTime.UtcNow;
            if (Muted || !running) return;
            MarkLevel(myId, pcm, 0);
            send(pcm);
            PacketsSent++;
            if (PacketsSent == 1) VoiceLog.Write("First audio sent to the host");
        }

        // Audio from someone else, passed on by the host
        public void Receive(int speaker, byte[] pcm)
        {
            if (!running) return;
            PacketsReceived++;
            LastReceived = DateTime.UtcNow;
            if (PacketsReceived == 1) VoiceLog.Write("First audio received (from id " + speaker + ")");
            player.Add(speaker, pcm, 0);
            MarkLevel(speaker, pcm, 0);
        }

        // Remember when each person last made a sound, for the "speaking" highlight
        void MarkLevel(int id, byte[] pcm, int offset)
        {
            long sum = 0;
            int n = (pcm.Length - offset) / 2;
            if (n == 0) return;
            for (int i = 0; i < n; i++)
            {
                short s = BitConverter.ToInt16(pcm, offset + i * 2);
                sum += (long)s * s;
            }
            double rms = Math.Sqrt((double)sum / n);
            if (rms > 300)
                lock (lastLoud) lastLoud[id] = DateTime.UtcNow;
        }

        public bool IsSpeaking(int id)
        {
            if (id == myId && Muted) return false;
            lock (lastLoud)
            {
                DateTime t;
                return lastLoud.TryGetValue(id, out t) && (DateTime.UtcNow - t).TotalMilliseconds < 400;
            }
        }

        public void RemovePeer(int id) { if (player != null) player.Remove(id); }

        public void Stop()
        {
            if (running)
                VoiceLog.Write("Leaving voice. Captured " + FramesCaptured + " frames, sent " + PacketsSent + ", received " + PacketsReceived + ".");
            running = false;
            try { if (recorder != null) recorder.Stop(); } catch { }
            try { if (player != null) player.Stop(); } catch { }
        }
    }
}
