// The main chat window: servers on the left, then channels, chat, and who's online.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Net;
using System.Windows.Forms;

namespace RDiscord
{
    class MainForm : Form
    {
        class VoiceUser { public int Id; public string Name; public bool Muted; }
        class Channel
        {
            public string Id, ServerId, Type, Name;
            public List<VoiceUser> Voice = new List<VoiceUser>();
        }
        class Server
        {
            public string Id, Name;
            public List<Channel> Channels = new List<Channel>();
        }

        readonly ChatClient client;
        readonly string username;
        readonly ChatServer hostedServer;

        // State from the server
        List<Server> servers = new List<Server>();
        List<Server> incoming;
        int myId;
        string serverId;      // selected server
        string channelId;     // selected text channel
        string voiceChannelId;
        volatile VoiceSession voice;
        HashSet<int> voicePeers = new HashSet<int>();

        // Message grouping
        string lastAuthor;
        long lastTime;
        DateTime lastTypingSent = DateTime.MinValue;

        // Controls
        FlowLayoutPanel serverBar;
        Label serverTitle;
        FlowLayoutPanel channelList;
        Panel voiceBar;
        Label voiceWhere;
        Label voiceStatus;
        string lastShownError;
        readonly ToolTip voiceTip = new ToolTip();
        Button muteButton;
        Label channelTitle;
        RichTextBox messages;
        Label typingLabel;
        TextBox input;
        ListBox userList;
        readonly Dictionary<int, Label> voiceLabels = new Dictionary<int, Label>();
        readonly Timer speakingTimer = new Timer();
        readonly Timer typingTimer = new Timer();

        public bool LostConnection { get; private set; }

        public MainForm(ChatClient client, string username, ChatServer hostedServer)
        {
            this.client = client;
            this.username = username;
            this.hostedServer = hostedServer;
            Text = "RDiscord - " + username;
            ClientSize = new Size(1200, 720);
            MinimumSize = new Size(900, 560);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.BgMain;
            ForeColor = Theme.Text;
            Font = Theme.Normal;
            BuildLayout();

            client.LineReceived += delegate (string[] f)
            {
                // Voice audio is handled right here on the network thread, everything else on the UI thread
                if (f[0] == "V") { OnVoice(f); return; }
                RunOnUi(delegate { OnLine(f); });
            };
            client.Disconnected += delegate { RunOnUi(OnDisconnected); };
            client.Send("LOGIN", username);

            speakingTimer.Interval = 150;
            speakingTimer.Tick += delegate { UpdateSpeaking(); };
            speakingTimer.Start();
            typingTimer.Interval = 3000;
            typingTimer.Tick += delegate { typingLabel.Text = ""; typingTimer.Stop(); };

            FormClosing += delegate
            {
                speakingTimer.Stop();
                StopVoice();
                client.Close();
            };
        }

        void RunOnUi(MethodInvoker fn)
        {
            if (IsDisposed || Disposing) return;
            try { BeginInvoke(fn); } catch (InvalidOperationException) { }
        }

        // ---------------- Layout ----------------

        void BuildLayout()
        {
            // Servers column
            serverBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Left,
                Width = 72,
                BackColor = Theme.BgDark,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(12, 12, 0, 0)
            };

            // Channels column
            Panel channels = new Panel { Dock = DockStyle.Left, Width = 240, BackColor = Theme.BgSide };
            serverTitle = Header("");
            channelList = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(8, 8, 0, 8)
            };

            voiceBar = new Panel { Dock = DockStyle.Bottom, Height = 104, BackColor = Theme.BgFooter, Visible = false };
            voiceStatus = new Label { Font = Theme.Small, ForeColor = Theme.TextMuted, Bounds = new Rectangle(10, 50, 224, 50), Cursor = Cursors.Hand };
            voiceStatus.Click += delegate { ShowVoiceDetails(); };
            voiceBar.Controls.Add(voiceStatus);
            Label connected = new Label { Text = "Voice connected", ForeColor = Theme.Green, Font = Theme.Bold, Bounds = new Rectangle(10, 8, 150, 20) };
            voiceWhere = new Label { ForeColor = Theme.TextMuted, Font = Theme.Small, Bounds = new Rectangle(10, 28, 150, 18) };
            muteButton = Theme.MakeButton("Mute", Theme.BgFooter);
            muteButton.Font = Theme.Small;
            muteButton.Bounds = new Rectangle(160, 11, 40, 32);
            muteButton.Click += delegate { ToggleMute(); };
            Button leave = Theme.MakeButton("X", Theme.BgFooter);
            leave.Bounds = new Rectangle(202, 11, 32, 32);
            leave.Click += delegate { LeaveVoice(); };
            voiceBar.Controls.AddRange(new Control[] { connected, voiceWhere, muteButton, leave });

            Panel me = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Theme.BgFooter };
            Panel meAvatar = Avatar(username, 32);
            meAvatar.Location = new Point(10, 10);
            Label meName = new Label { Text = username, Font = Theme.Bold, ForeColor = Theme.TextBright, Bounds = new Rectangle(50, 8, 185, 20) };
            Label meHost = new Label { Font = Theme.Small, ForeColor = Theme.TextMuted, Bounds = new Rectangle(50, 28, 185, 18) };
            if (hostedServer != null)
            {
                List<string> addrs = new List<string>();
                foreach (IPAddress a in Protocol.LanAddresses()) addrs.Add(a + ":" + hostedServer.Port);
                meHost.Text = addrs.Count > 0 ? "Hosting at " + string.Join(", ", addrs.ToArray()) : "Hosting";
            }
            else meHost.Text = "Connected to " + client.Host;
            me.Controls.AddRange(new Control[] { meAvatar, meName, meHost });

            channels.Controls.Add(channelList);
            channels.Controls.Add(voiceBar);
            channels.Controls.Add(me);
            channels.Controls.Add(serverTitle);

            // Members column
            Panel members = new Panel { Dock = DockStyle.Right, Width = 220, BackColor = Theme.BgSide };
            userList = new ListBox
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.BgSide,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.None,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 44,
                IntegralHeight = false,
                SelectionMode = SelectionMode.None
            };
            userList.DrawItem += DrawUser;
            members.Controls.Add(userList);
            members.Controls.Add(Header("Online"));

            // Chat column
            Panel chat = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgMain };
            channelTitle = Header("");
            messages = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = Theme.BgMain,
                ForeColor = Theme.Text,
                Font = new Font("Segoe UI", 10.5f),
                DetectUrls = false,
                ScrollBars = RichTextBoxScrollBars.Vertical
            };
            Panel messagesWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 8, 8, 0) };
            messagesWrap.Controls.Add(messages);

            Panel composer = new Panel { Dock = DockStyle.Bottom, Height = 70, Padding = new Padding(16, 0, 16, 16) };
            typingLabel = new Label { Dock = DockStyle.Top, Height = 20, Font = Theme.Small, ForeColor = Theme.TextMuted };
            Panel inputBack = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgInput, Padding = new Padding(12, 8, 12, 4) };
            input = new TextBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BackColor = Theme.BgInput,
                ForeColor = Theme.Text,
                Font = new Font("Segoe UI", 11f),
                MaxLength = 2000
            };
            input.KeyDown += OnInputKey;
            input.TextChanged += delegate { SendTyping(); };
            inputBack.Controls.Add(input);
            composer.Controls.Add(inputBack);
            composer.Controls.Add(typingLabel);

            chat.Controls.Add(messagesWrap);
            chat.Controls.Add(composer);
            chat.Controls.Add(channelTitle);

            // Docking order: the last added is placed first
            Controls.Add(chat);
            Controls.Add(members);
            Controls.Add(channels);
            Controls.Add(serverBar);
        }

        static Label Header(string text)
        {
            Label l = new Label
            {
                Text = text,
                Dock = DockStyle.Top,
                Height = 48,
                Padding = new Padding(16, 0, 0, 0),
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                ForeColor = Theme.TextBright
            };
            l.Paint += delegate (object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Theme.BgDark)) e.Graphics.DrawLine(p, 0, l.Height - 1, l.Width, l.Height - 1);
            };
            return l;
        }

        // A colored circle with the first letter of a name
        static Panel Avatar(string name, int size)
        {
            Panel p = new Panel { Size = new Size(size, size), BackColor = Color.Transparent };
            p.Paint += delegate (object s, PaintEventArgs e) { DrawAvatar(e.Graphics, name, new Rectangle(0, 0, size - 1, size - 1)); };
            return p;
        }

        static void DrawAvatar(Graphics g, string name, Rectangle r)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush b = new SolidBrush(Theme.ColorFor(name))) g.FillEllipse(b, r);
            using (Font f = new Font("Segoe UI", r.Height * 0.4f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(name.Substring(0, 1).ToUpperInvariant(), f, Brushes.White, r, sf);
        }

        void DrawUser(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            string name = userList.Items[e.Index].ToString();
            using (SolidBrush bg = new SolidBrush(Theme.BgSide)) e.Graphics.FillRectangle(bg, e.Bounds);
            DrawAvatar(e.Graphics, name, new Rectangle(e.Bounds.X + 16, e.Bounds.Y + 6, 32, 32));
            TextRenderer.DrawText(e.Graphics, name, Theme.Normal, new Rectangle(e.Bounds.X + 58, e.Bounds.Y, e.Bounds.Width - 60, e.Bounds.Height),
                Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        // ---------------- Messages from the server ----------------

        void OnLine(string[] f)
        {
            switch (f[0])
            {
                case "WELCOME":
                    int.TryParse(f[1], out myId);
                    break;
                case "TREEBEGIN":
                    incoming = new List<Server>();
                    break;
                case "SRV":
                    if (incoming != null) incoming.Add(new Server { Id = f[1], Name = f[2] });
                    break;
                case "CH":
                    if (incoming != null && incoming.Count > 0)
                        incoming[incoming.Count - 1].Channels.Add(new Channel { ServerId = f[1], Id = f[2], Type = f[3], Name = f[4] });
                    break;
                case "VU":
                    if (incoming != null && incoming.Count > 0)
                    {
                        Server s = incoming[incoming.Count - 1];
                        Channel c = s.Channels[s.Channels.Count - 1];
                        c.Voice.Add(new VoiceUser { Id = int.Parse(f[2]), Name = f[3], Muted = f[4] == "1" });
                    }
                    break;
                case "TREEEND":
                    if (incoming == null) break;
                    servers = incoming;
                    incoming = null;
                    OnTreeChanged();
                    break;
                case "HIST":
                    if (f[1] == channelId) { messages.Clear(); lastAuthor = null; }
                    break;
                case "M":
                    if (f[1] == channelId)
                    {
                        long t;
                        long.TryParse(f[3], out t);
                        AppendMessage(f[2], t, f[4]);
                        if (typingLabel.Text.StartsWith(f[2] + " ")) typingLabel.Text = "";
                    }
                    break;
                case "TYPING":
                    if (f[1] == channelId)
                    {
                        typingLabel.Text = f[2] + " is typing...";
                        typingTimer.Stop();
                        typingTimer.Start();
                    }
                    break;
                case "USERS":
                    userList.BeginUpdate();
                    userList.Items.Clear();
                    for (int i = 1; i < f.Length; i++) userList.Items.Add(f[i]);
                    userList.EndUpdate();
                    break;
                case "CREATED":
                    Channel created = FindChannel(f[2]);
                    if (created != null && created.Type == "text") SelectChannel(f[1], f[2]);
                    break;
                case "ERR":
                    MessageBox.Show(this, f.Length > 1 ? f[1] : "Something went wrong", "RDiscord");
                    break;
            }
        }

        // "V <speaker id> <base64 audio>", on the network thread
        void OnVoice(string[] f)
        {
            VoiceSession v = voice;
            if (v == null || f.Length < 3) return;
            int speaker;
            if (!int.TryParse(f[1], out speaker)) return;
            byte[] pcm;
            try { pcm = Convert.FromBase64String(f[2]); } catch { return; }
            v.Receive(speaker, pcm);
        }

        void OnDisconnected()
        {
            if (IsDisposed) return;
            LostConnection = true;
            StopVoice();
            MessageBox.Show(this, "Lost the connection to the host. You can join again from the start screen.", "RDiscord");
            Close();
        }

        Server CurrentServer()
        {
            foreach (Server s in servers) if (s.Id == serverId) return s;
            return null;
        }

        Channel FindChannel(string id)
        {
            foreach (Server s in servers)
                foreach (Channel c in s.Channels)
                    if (c.Id == id) return c;
            return null;
        }

        static Channel FirstText(Server s)
        {
            foreach (Channel c in s.Channels) if (c.Type == "text") return c;
            return null;
        }

        void OnTreeChanged()
        {
            // First time, or our server disappeared: pick the first one
            if (CurrentServer() == null && servers.Count > 0)
            {
                Server s = servers[0];
                Channel c = FirstText(s);
                SelectChannel(s.Id, c == null ? null : c.Id);
                return;
            }
            // Stop playing audio from people who left our voice channel
            if (voice != null)
            {
                Channel vc = FindChannel(voiceChannelId);
                HashSet<int> now = new HashSet<int>();
                if (vc != null) foreach (VoiceUser u in vc.Voice) now.Add(u.Id);
                foreach (int id in voicePeers) if (!now.Contains(id)) voice.RemovePeer(id);
                voicePeers = now;
            }
            RenderServers();
            RenderChannels();
        }

        // ---------------- Rendering ----------------

        void RenderServers()
        {
            serverBar.SuspendLayout();
            serverBar.Controls.Clear();
            foreach (Server s in servers)
            {
                Server srv = s;
                Button b = RoundButton(Initials(s.Name), s.Id == serverId ? Theme.Blurple : Theme.BgMain);
                new ToolTip().SetToolTip(b, s.Name);
                b.Click += delegate
                {
                    Channel c = FirstText(srv);
                    SelectChannel(srv.Id, c == null ? null : c.Id);
                };
                serverBar.Controls.Add(b);
            }
            Button add = RoundButton("+", Theme.BgMain);
            add.ForeColor = Theme.Green;
            add.Font = new Font("Segoe UI", 16f);
            new ToolTip().SetToolTip(add, "Create server");
            add.Click += delegate
            {
                string name = PromptForm.Ask(this, "New server name");
                if (name != null) client.Send("NEWSERVER", name);
            };
            serverBar.Controls.Add(add);
            serverBar.ResumeLayout();
        }

        static Button RoundButton(string text, Color back)
        {
            Button b = Theme.MakeButton(text, back);
            b.Size = new Size(48, 48);
            b.Margin = new Padding(0, 0, 0, 8);
            b.Font = Theme.Bold;
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddEllipse(0, 0, 48, 48);
                b.Region = new Region(p);
            }
            return b;
        }

        static string Initials(string name)
        {
            string r = "";
            foreach (string w in name.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (r.Length < 3) r += char.ToUpperInvariant(w[0]);
            return r;
        }

        void RenderChannels()
        {
            Server s = CurrentServer();
            if (s == null) return;
            serverTitle.Text = s.Name;
            channelList.SuspendLayout();
            channelList.Controls.Clear();
            voiceLabels.Clear();

            channelList.Controls.Add(SectionHeader("TEXT CHANNELS", delegate
            {
                string name = PromptForm.Ask(this, "New text channel");
                if (name != null) client.Send("NEWCHAN", serverId, "text", name);
            }));
            foreach (Channel c in s.Channels)
            {
                if (c.Type != "text") continue;
                Channel ch = c;
                Label l = ChannelLabel("#  " + c.Name, c.Id == channelId);
                l.Click += delegate { SelectChannel(ch.ServerId, ch.Id); };
                channelList.Controls.Add(l);
            }

            channelList.Controls.Add(SectionHeader("VOICE CHANNELS", delegate
            {
                string name = PromptForm.Ask(this, "New voice channel");
                if (name != null) client.Send("NEWCHAN", serverId, "voice", name);
            }));
            foreach (Channel c in s.Channels)
            {
                if (c.Type != "voice") continue;
                Channel ch = c;
                Label l = ChannelLabel("\u266A  " + c.Name, c.Id == voiceChannelId);
                l.Click += delegate { JoinVoice(ch); };
                channelList.Controls.Add(l);
                foreach (VoiceUser u in c.Voice)
                {
                    Label m = new Label
                    {
                        Text = "\u25CF  " + u.Name + (u.Muted ? "   (muted)" : ""),
                        AutoSize = false,
                        Size = new Size(200, 24),
                        Margin = new Padding(28, 0, 0, 0),
                        ForeColor = Theme.TextMuted,
                        TextAlign = ContentAlignment.MiddleLeft
                    };
                    voiceLabels[u.Id] = m;
                    channelList.Controls.Add(m);
                }
            }
            channelList.ResumeLayout();
        }

        Control SectionHeader(string text, MethodInvoker onAdd)
        {
            Panel p = new Panel { Size = new Size(222, 30), Margin = new Padding(0, 8, 0, 2) };
            Label l = new Label { Text = text, Font = Theme.SmallBold, ForeColor = Theme.TextMuted, Bounds = new Rectangle(4, 8, 180, 18) };
            Label add = new Label { Text = "+", Font = new Font("Segoe UI", 12f), ForeColor = Theme.TextMuted, Bounds = new Rectangle(196, 2, 22, 26), Cursor = Cursors.Hand, TextAlign = ContentAlignment.MiddleCenter };
            new ToolTip().SetToolTip(add, "Create channel");
            add.Click += delegate { onAdd(); };
            p.Controls.Add(l);
            p.Controls.Add(add);
            return p;
        }

        static Label ChannelLabel(string text, bool active)
        {
            Label l = new Label
            {
                Text = text,
                AutoSize = false,
                Size = new Size(222, 32),
                Margin = new Padding(0, 1, 0, 1),
                Padding = new Padding(8, 0, 0, 0),
                TextAlign = ContentAlignment.MiddleLeft,
                Cursor = Cursors.Hand,
                ForeColor = active ? Color.White : Theme.TextMuted,
                BackColor = active ? Theme.BgSelected : Theme.BgSide
            };
            if (!active)
            {
                l.MouseEnter += delegate { l.BackColor = Theme.BgHover; l.ForeColor = Theme.Text; };
                l.MouseLeave += delegate { l.BackColor = Theme.BgSide; l.ForeColor = Theme.TextMuted; };
            }
            return l;
        }

        void SelectChannel(string sid, string cid)
        {
            serverId = sid;
            channelId = cid;
            messages.Clear();
            lastAuthor = null;
            typingLabel.Text = "";
            Channel c = FindChannel(cid);
            channelTitle.Text = c == null ? "" : "#  " + c.Name;
            if (c != null) client.Send("JOIN", cid);
            RenderServers();
            RenderChannels();
            input.Focus();
        }

        void AppendMessage(string author, long timeMs, string text)
        {
            bool grouped = author == lastAuthor && timeMs - lastTime < 5 * 60 * 1000;
            messages.SelectionStart = messages.TextLength;
            if (!grouped)
            {
                if (messages.TextLength > 0) Append("\n", Theme.Text, Theme.Small);
                Append(author, Theme.ColorFor(author), Theme.Bold);
                DateTime t = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(timeMs).ToLocalTime();
                string when = t.Date == DateTime.Today ? "Today at " + t.ToShortTimeString() : t.ToShortDateString() + " " + t.ToShortTimeString();
                Append("   " + when + "\n", Theme.TextMuted, Theme.Small);
            }
            Append(text + "\n", Theme.Text, messages.Font);
            lastAuthor = author;
            lastTime = timeMs;
            messages.SelectionStart = messages.TextLength;
            messages.ScrollToCaret();
        }

        void Append(string text, Color color, Font font)
        {
            messages.SelectionStart = messages.TextLength;
            messages.SelectionLength = 0;
            messages.SelectionColor = color;
            messages.SelectionFont = font;
            messages.AppendText(text);
        }

        // ---------------- Sending ----------------

        void OnInputKey(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            string text = input.Text.Trim();
            if (text.Length == 0 || channelId == null) return;
            client.Send("MSG", channelId, text);
            input.Clear();
        }

        void SendTyping()
        {
            if (input.TextLength == 0 || channelId == null) return;
            if ((DateTime.UtcNow - lastTypingSent).TotalSeconds < 2) return;
            lastTypingSent = DateTime.UtcNow;
            client.Send("TYPING", channelId);
        }

        // ---------------- Voice ----------------

        void JoinVoice(Channel c)
        {
            if (c.Id == voiceChannelId) return;
            if (voice == null)
            {
                try
                {
                    VoiceSession v = new VoiceSession(myId, delegate (byte[] pcm) { client.Send("V", Convert.ToBase64String(pcm)); });
                    v.Start();
                    voice = v;
                }
                catch (Exception e)
                {
                    voice = null;
                    MessageBox.Show(this, "Couldn't start voice: " + e.Message + "\n\nCheck that a microphone and speakers are connected.", "RDiscord");
                    return;
                }
                voice.Muted = false;
                UpdateMuteButton();
            }
            voicePeers.Clear();
            voiceChannelId = c.Id;
            lastShownError = null;
            Server s = null;
            foreach (Server x in servers) if (x.Id == c.ServerId) s = x;
            voiceWhere.Text = c.Name + " / " + (s == null ? "" : s.Name);
            voiceBar.Visible = true;
            client.Send("VJOIN", c.Id);
        }

        void LeaveVoice()
        {
            if (voiceChannelId == null) return;
            client.Send("VLEAVE");
            StopVoice();
            RenderChannels();
        }

        void StopVoice()
        {
            if (voice != null) voice.Stop();
            voice = null;
            voiceChannelId = null;
            voicePeers.Clear();
            voiceBar.Visible = false;
        }

        void ToggleMute()
        {
            if (voice == null) return;
            voice.Muted = !voice.Muted;
            client.Send("VMUTE", voice.Muted ? "1" : "0");
            UpdateMuteButton();
        }

        void UpdateMuteButton()
        {
            bool muted = voice != null && voice.Muted;
            muteButton.Text = muted ? "Unmute" : "Mute";
            muteButton.ForeColor = muted ? Theme.Red : Color.White;
        }

        // Live voice diagnostics under "Voice connected"
        void UpdateVoiceStatus()
        {
            if (voice == null) return;
            double secs = (DateTime.UtcNow - voice.StartedAt).TotalSeconds;
            string problem = null;
            if (voice.LastError != null) problem = voice.LastError;
            else if (secs > 2 && voice.FramesCaptured == 0) problem = "No sound is coming from your microphone. Check it's plugged in and set as the default device.";
            else if (secs > 3 && (DateTime.UtcNow - voice.LastNonSilentMic).TotalSeconds > 3)
                problem = "Your microphone only sends silence. In Windows turn on Settings > Privacy > Microphone > Let desktop apps access your microphone.";

            if (problem != null)
            {
                voiceStatus.ForeColor = Theme.Red;
                voiceStatus.Text = problem;
                voiceTip.SetToolTip(voiceStatus, "Click for details");
                if (problem != lastShownError)
                {
                    lastShownError = problem;
                    VoiceLog.Write("Shown to user: " + problem);
                }
                return;
            }
            int bars = voice.Muted ? 0 : Math.Min(10, (voice.MicLevel + 9) / 10);
            string meter = new string('|', bars) + new string('.', 10 - bars);
            bool hearing = (DateTime.UtcNow - voice.LastReceived).TotalSeconds < 1;
            voiceStatus.ForeColor = Theme.TextMuted;
            voiceStatus.Text = "Mic [" + meter + "]" + (voice.Muted ? " muted" : "") + "\n" +
                (hearing ? "Receiving audio" : (voice.PacketsReceived > 0 ? "Nobody talking right now" : "No audio received yet")) +
                "\nClick for details";
            voiceTip.SetToolTip(voiceStatus, "Click for details");
        }

        void ShowVoiceDetails()
        {
            if (voice == null) return;
            string text =
                "My id: " + myId + "\n" +
                "Microphone frames captured: " + voice.FramesCaptured + "\n" +
                "Microphone level now: " + voice.MicLevel + "%\n" +
                "Audio frames sent: " + voice.PacketsSent + "\n" +
                "Audio frames received: " + voice.PacketsReceived + "\n" +
                "Last error: " + (voice.LastError ?? "none") + "\n\n" +
                "A log is saved in:\n" + VoiceLog.FilePath;
            MessageBox.Show(this, text, "Voice details");
        }

        void UpdateSpeaking()
        {
            UpdateVoiceStatus();
            foreach (KeyValuePair<int, Label> kv in voiceLabels)
            {
                bool speaking = voice != null && voice.IsSpeaking(kv.Key);
                Color c = speaking ? Theme.Green : Theme.TextMuted;
                if (kv.Value.ForeColor != c) kv.Value.ForeColor = c;
            }
        }
    }
}
