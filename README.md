# RDiscord (C# version)

A simple Discord-like chat app for a local network: servers, text and voice channels, real-time messages, and an online users list. It is written in C# with Windows Forms and builds with the C# compiler that is already part of Windows. **Nothing needs to be downloaded or installed, and it never uses the internet.**

![RDiscord voice chat](docs/screenshot-voice.png)

## Build the exe

1. Copy this folder to a Windows PC (Windows 8, 10 or 11).
2. Double-click `build.bat`.
3. After a few seconds you'll have `RDiscord.exe` in the same folder.

That's it. `RDiscord.exe` is a single small file. Copy it to every computer that will use the chat.

The build uses `csc.exe` from .NET Framework 4, which every Windows 8, 10 and 11 PC already has, in `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\`. On Windows 7, .NET Framework 4.5 or newer has to be installed first. If you'd rather build by hand, open Command Prompt in this folder and run:

```
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe /out:RDiscord.exe /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll src\*.cs
```

The compiler prints a note that it only supports C# 5. That's expected: the code is written for C# 5.

## Use it

1. One person opens RDiscord, types a username and clicks **Host on this computer**. Their app now runs the chat server. Their address (like `192.168.1.20:3000`) shows at the bottom left.
2. Everyone else opens RDiscord, types a username, and picks the host under **On your network**, then clicks **Join selected** (or double-clicks it). If the list stays empty, type the host's address in the box at the bottom and click **Join**.
3. Chat in text channels. Click a voice channel to talk. Use **Mute** and **X** at the bottom left to mute or leave.

The first time, Windows Firewall asks whether RDiscord may use the network. Tick **both** boxes (Private and Public) and click **Allow access**. Windows usually calls a network without internet "Public", so ticking only Private isn't enough.

If others can't find or reach the host, right-click `allow-firewall.bat` on the host and choose **Run as administrator**, with `RDiscord.exe` in the same folder. It allows:
- TCP port 3000 (chat and voice)
- UDP port 41234 (finding hosts on the network)

Everything is kept in the host's memory, so channels and messages reset when the host closes the app. If the host closes, everyone else goes back to the start screen.

## Voice

- Uses the default microphone and speakers in Windows sound settings.
- In Windows 10 and 11, voice needs **Settings > Privacy > Microphone > Let desktop apps access your microphone** turned on.
- Audio is 16 kHz mono, sent uncompressed through the host over the same connection as chat (about 350 kbit/s per person talking). That's tiny for a LAN and works well for small groups. If chat works, voice can get through too.
- Use headphones to avoid echo.

### If you can't hear each other

Look at the panel under **Voice connected** at the bottom left:
- **Mic [||||......]** moves when you talk: your microphone works. If it stays empty, check the microphone is the default device in Windows sound settings.
- **Receiving audio** appears while someone else talks: audio is arriving. If it does but you hear nothing, check your default speakers and volume.
- **A red message** explains what's wrong, for example the microphone privacy setting.

Click the panel for details (frames captured, sent and received). Each PC also writes a log to `%APPDATA%\RDiscord\voice-log.txt`. Paste the details or the log when reporting a problem.

## Files

- `build.bat` – builds `RDiscord.exe`
- `allow-firewall.bat` – lets RDiscord through Windows Firewall (run as administrator)
- `src/Program.cs` – starts the app
- `src/LoginForm.cs` – start screen (username, host or join), colors, small dialogs
- `src/MainForm.cs` – main chat window
- `src/ChatServer.cs` – the chat server that runs on the host (passes chat and voice between people)
- `src/Network.cs` – connecting to the host and finding hosts on the network
- `src/Audio.cs` – microphone and speakers through the Windows audio API (winmm.dll)
- `src/Protocol.cs` – shared settings and message format

## Electron version

The `electron-version` folder has an earlier version of RDiscord built with Electron and Node.js. It has the same features, but building it needs `npm install` with internet access once. See its own README.
