// The first window: pick a username, then host or join a server on the network.
using System;
using System.Drawing;
using System.Windows.Forms;

namespace RDiscord
{
    static class Theme
    {
        public static readonly Color Blurple = Color.FromArgb(88, 101, 242);
        public static readonly Color Green = Color.FromArgb(35, 165, 89);
        public static readonly Color Red = Color.FromArgb(242, 63, 67);
        public static readonly Color BgDark = Color.FromArgb(30, 31, 34);
        public static readonly Color BgSide = Color.FromArgb(43, 45, 49);
        public static readonly Color BgMain = Color.FromArgb(49, 51, 56);
        public static readonly Color BgInput = Color.FromArgb(56, 58, 64);
        public static readonly Color BgHover = Color.FromArgb(53, 55, 60);
        public static readonly Color BgSelected = Color.FromArgb(64, 66, 73);
        public static readonly Color BgFooter = Color.FromArgb(35, 36, 40);
        public static readonly Color ButtonGray = Color.FromArgb(78, 80, 88);
        public static readonly Color Text = Color.FromArgb(219, 222, 225);
        public static readonly Color TextBright = Color.FromArgb(242, 243, 245);
        public static readonly Color TextMuted = Color.FromArgb(148, 155, 164);

        public static readonly Font Normal = new Font("Segoe UI", 10f);
        public static readonly Font Bold = new Font("Segoe UI", 10f, FontStyle.Bold);
        public static readonly Font Small = new Font("Segoe UI", 8f);
        public static readonly Font SmallBold = new Font("Segoe UI", 8f, FontStyle.Bold);
        public static readonly Font Title = new Font("Segoe UI", 18f, FontStyle.Bold);

        static readonly Color[] avatarColors =
        {
            Color.FromArgb(88, 101, 242), Color.FromArgb(235, 69, 158), Color.FromArgb(35, 165, 89),
            Color.FromArgb(240, 178, 50), Color.FromArgb(242, 63, 67), Color.FromArgb(0, 168, 252),
            Color.FromArgb(155, 89, 182)
        };

        public static Color ColorFor(string name)
        {
            uint h = 0;
            foreach (char c in name) h = unchecked(h * 31 + c);
            return avatarColors[h % avatarColors.Length];
        }

        public static Button MakeButton(string text, Color back)
        {
            Button b = new Button();
            b.Text = text;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = back;
            b.ForeColor = Color.White;
            b.Font = Normal;
            b.Cursor = Cursors.Hand;
            b.Height = 36;
            return b;
        }

        public static TextBox MakeInput()
        {
            TextBox t = new TextBox();
            t.BorderStyle = BorderStyle.FixedSingle;
            t.BackColor = BgDark;
            t.ForeColor = Color.White;
            t.Font = new Font("Segoe UI", 11f);
            return t;
        }
    }

    class LoginForm : Form
    {
        readonly TextBox nameBox;
        readonly ListBox hostList;
        readonly TextBox addressBox;
        readonly Label status;
        readonly Discovery discovery = new Discovery();
        readonly Timer refresh = new Timer();

        // Filled in when the window closes with OK
        public string Username;
        public ChatServer HostedServer;   // set when this computer hosts
        public ChatClient Client;

        public LoginForm()
        {
            Text = "RDiscord";
            ClientSize = new Size(420, 520);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.BgMain;
            ForeColor = Theme.Text;
            Font = Theme.Normal;

            int x = 32, w = 356;
            Label title = new Label { Text = "RDiscord", Font = Theme.Title, ForeColor = Color.White, AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(x, 20, w, 40) };
            Label sub = new Label { Text = "Pick a username to jump in.", ForeColor = Theme.Text, AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(x, 62, w, 22) };
            nameBox = Theme.MakeInput();
            nameBox.MaxLength = 24;
            nameBox.Bounds = new Rectangle(x, 96, w, 30);
            nameBox.Text = Settings.Load("username");

            Label netLabel = new Label { Text = "ON YOUR NETWORK", Font = Theme.SmallBold, ForeColor = Theme.TextMuted, Bounds = new Rectangle(x, 142, w, 18) };
            hostList = new ListBox
            {
                Bounds = new Rectangle(x, 162, w, 130),
                BackColor = Theme.BgSide,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.None,
                IntegralHeight = false,
                ItemHeight = 22
            };
            hostList.DoubleClick += delegate { JoinSelected(); };

            Button joinSelected = Theme.MakeButton("Join selected", Theme.Blurple);
            joinSelected.Bounds = new Rectangle(x, 300, w, 36);
            joinSelected.Click += delegate { JoinSelected(); };

            Button hostButton = Theme.MakeButton("Host on this computer", Theme.ButtonGray);
            hostButton.Bounds = new Rectangle(x, 344, w, 36);
            hostButton.Click += delegate { HostHere(); };

            Label orLabel = new Label { Text = "OR TYPE THE HOST'S ADDRESS", Font = Theme.SmallBold, ForeColor = Theme.TextMuted, Bounds = new Rectangle(x, 394, w, 18) };
            addressBox = Theme.MakeInput();
            addressBox.Bounds = new Rectangle(x, 414, w - 86, 30);
            addressBox.Text = Settings.Load("address");
            addressBox.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; JoinAddress(); }
            };
            Button joinAddr = Theme.MakeButton("Join", Theme.ButtonGray);
            joinAddr.Bounds = new Rectangle(x + w - 78, 413, 78, 32);
            joinAddr.Click += delegate { JoinAddress(); };

            status = new Label { ForeColor = Theme.Red, AutoSize = false, Bounds = new Rectangle(x, 452, w, 56) };

            Controls.AddRange(new Control[] { title, sub, nameBox, netLabel, hostList, joinSelected, hostButton, orLabel, addressBox, joinAddr, status });

            discovery.Start();
            refresh.Interval = 1000;
            refresh.Tick += delegate { RefreshHosts(); };
            refresh.Start();
            RefreshHosts();
            FormClosed += delegate { refresh.Stop(); discovery.Stop(); };
        }

        void RefreshHosts()
        {
            object selected = hostList.SelectedItem;
            string selectedText = selected == null ? null : selected.ToString();
            hostList.BeginUpdate();
            hostList.Items.Clear();
            foreach (FoundHost h in discovery.Hosts()) hostList.Items.Add(h);
            if (hostList.Items.Count == 0)
                hostList.Items.Add(discovery.Error != null ? "(Can't search the network: " + discovery.Error + ")" : "Looking for servers...");
            for (int i = 0; i < hostList.Items.Count; i++)
                if (hostList.Items[i].ToString() == selectedText) hostList.SelectedIndex = i;
            if (hostList.SelectedIndex < 0 && hostList.Items[0] is FoundHost) hostList.SelectedIndex = 0;
            hostList.EndUpdate();
        }

        bool CheckName()
        {
            Username = Protocol.Clean(nameBox.Text, 24);
            if (Username.Length == 0)
            {
                status.Text = "Pick a username first.";
                nameBox.Focus();
                return false;
            }
            Settings.Save("username", Username);
            return true;
        }

        void JoinSelected()
        {
            FoundHost h = hostList.SelectedItem as FoundHost;
            if (h == null) { status.Text = "No server selected. Host one, or type an address below."; return; }
            if (CheckName()) Connect(h.Address, h.Port);
        }

        void JoinAddress()
        {
            if (!CheckName()) return;
            string text = addressBox.Text.Trim();
            if (text.Length == 0) { status.Text = "Type the host's address, like 192.168.1.20"; return; }
            string address = text;
            int port = Protocol.DefaultPort;
            int colon = text.LastIndexOf(':');
            if (colon > 0)
            {
                address = text.Substring(0, colon);
                if (!int.TryParse(text.Substring(colon + 1), out port)) port = Protocol.DefaultPort;
            }
            Settings.Save("address", text);
            Connect(address, port);
        }

        void HostHere()
        {
            if (!CheckName()) return;
            ChatServer server = new ChatServer();
            int port = Protocol.DefaultPort;
            string error = null;
            // If port 3000 is taken, try a few others
            for (int i = 0; i < 5; i++, port += 2)
            {
                try { server.Start(port); error = null; break; }
                catch (Exception e) { error = e.Message; }
            }
            if (error != null) { status.Text = "Couldn't start hosting: " + error; return; }
            new Beacon().Start(Username + "'s server", server.Port);
            HostedServer = server;
            Connect("127.0.0.1", server.Port);
        }

        void Connect(string address, int port)
        {
            status.ForeColor = Theme.TextMuted;
            status.Text = "Connecting to " + address + ":" + port + "...";
            Refresh();
            ChatClient client = new ChatClient();
            try
            {
                client.Connect(address, port);
            }
            catch (Exception e)
            {
                status.ForeColor = Theme.Red;
                status.Text = "Couldn't connect to " + address + ":" + port + ". " + e.Message;
                return;
            }
            Client = client;
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    // A small "type a name" dialog
    class PromptForm : Form
    {
        readonly TextBox box;

        PromptForm(string title)
        {
            Text = title;
            ClientSize = new Size(340, 110);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.BgMain;
            ForeColor = Theme.Text;
            box = Theme.MakeInput();
            box.MaxLength = 32;
            box.Bounds = new Rectangle(16, 16, 308, 30);
            Button ok = Theme.MakeButton("Create", Theme.Blurple);
            ok.Bounds = new Rectangle(164, 60, 76, 34);
            ok.DialogResult = DialogResult.OK;
            Button cancel = Theme.MakeButton("Cancel", Theme.ButtonGray);
            cancel.Bounds = new Rectangle(248, 60, 76, 34);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.AddRange(new Control[] { box, ok, cancel });
            AcceptButton = ok;
            CancelButton = cancel;
        }

        public static string Ask(IWin32Window owner, string title)
        {
            using (PromptForm f = new PromptForm(title))
            {
                if (f.ShowDialog(owner) != DialogResult.OK) return null;
                string v = f.box.Text.Trim();
                return v.Length == 0 ? null : v;
            }
        }
    }

    // Remembers a few values between runs, in a small text file next to the user profile
    static class Settings
    {
        static string FilePath(string key)
        {
            string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RDiscord");
            System.IO.Directory.CreateDirectory(dir);
            return System.IO.Path.Combine(dir, key + ".txt");
        }

        public static string Load(string key)
        {
            try { return System.IO.File.ReadAllText(FilePath(key)).Trim(); } catch { return ""; }
        }

        public static void Save(string key, string value)
        {
            try { System.IO.File.WriteAllText(FilePath(key), value); } catch { }
        }
    }
}
