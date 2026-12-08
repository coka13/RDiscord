// RDiscord: a simple Discord-like chat app for a local network.
// Start screen -> main window. If the connection is lost, back to the start screen.
using System;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("RDiscord")]
[assembly: System.Reflection.AssemblyProduct("RDiscord")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace RDiscord
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            ChatServer hosted = null;

            while (true)
            {
                ChatClient client;
                string name;
                using (LoginForm login = new LoginForm())
                {
                    if (login.ShowDialog() != DialogResult.OK) break;
                    client = login.Client;
                    name = login.Username;
                    if (login.HostedServer != null) hosted = login.HostedServer;
                }

                using (MainForm main = new MainForm(client, name, hosted))
                {
                    Application.Run(main);
                    if (!main.LostConnection) break; // the window was closed on purpose
                }
            }

            if (hosted != null) hosted.Stop();
        }
    }
}
