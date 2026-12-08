# RDiscord

A simple Discord-like desktop app for chatting with people on the same network: servers, text and voice channels, real-time messages, and an online users list. Built with Electron, Node.js and Socket.IO. It works on a fully offline network: nothing is downloaded or loaded from the internet while installing or running the prebuilt app. No accounts: you just pick a username.

## How it works

One person clicks **Host on this computer**. Their app runs the chat server. Everyone else on the same Wi-Fi or LAN opens the app and sees that host in the **On your network** list, and joins with one click. If the list stays empty (some routers block discovery), type the host's address shown at the bottom left of their app, like `192.168.1.20`, and click **Join**.

## Install

Copy the file for your system to each computer (a USB stick works fine). No installation or internet needed.

- **Windows:** run `RDiscord-1.0.0-portable.exe` (a single file). Or unzip `RDiscord-1.0.0-win.zip` anywhere and run `RDiscord.exe` inside, which starts a little faster.
- **Linux:** run `RDiscord-1.0.0.AppImage` (you may need `chmod +x` first).

The first time you host or open the app, Windows Firewall asks whether RDiscord may use the network. Tick **Private networks** and click **Allow**, otherwise others can't find or reach you.

**From source (Windows, Mac or Linux):** you need Node.js 18 or newer, and `npm install` needs internet once. After that it runs offline. To make your own `.exe`, see "Build the Windows .exe yourself" below.

```bash
npm install
npm start
```

## Network requirements

All computers must be on the same network (same router or switch). Allow these through the firewall on the host:
- TCP port 3000 (the chat server)
- UDP port 41234 (so others can find the host automatically)

If automatic discovery is blocked, join by typing the host's IP address instead.

## Build the Windows .exe yourself

### What you need

- **Node.js 18 or newer** (the LTS installer from nodejs.org). Tick "Add to PATH" during setup.
- **Internet access for the first build only.** Building downloads the tools and Electron for Windows. Once the `.exe` is built, it runs fully offline.

If the build PC itself can't reach the internet, see "Building on an offline PC" below.

### Steps (on a Windows PC)

1. Unzip the source folder, for example to `C:\rdiscord`.
2. Open **Command Prompt** or **PowerShell** in that folder (in File Explorer, type `cmd` in the address bar and press Enter).
3. Install the dependencies:
   ```
   npm install
   ```
4. Optional: try the app first with `npm start`.
5. Build the exe:
   ```
   npm run dist:win
   ```
6. When it finishes, the `dist` folder contains:
   - `RDiscord 1.0.0.exe`: a single portable file to copy to each PC
   - `RDiscord-1.0.0-win.zip`: the same app as a folder (unzip and run `RDiscord.exe`), which starts a bit faster
   - `win-unpacked\`: the unzipped app, handy for testing

Other build commands:
- `npm run dist` builds the default targets for the system you're on: a Windows installer and portable exe, a Mac `.dmg`, or a Linux AppImage.
- `npx electron-builder --win nsis` builds only a regular Windows installer (`RDiscord Setup 1.0.0.exe`).

To change the app's name or version, edit `productName` and `version` in `package.json`. To use your own icon, put a 256x256 `icon.ico` in a `build` folder next to `package.json`.

### Building on an offline PC

The build downloads these from the internet:
- npm packages into `node_modules` (by `npm install`)
- Electron for Windows into `%LOCALAPPDATA%\electron\Cache`
- the packaging tools (NSIS, 7-Zip, winCodeSign) into `%LOCALAPPDATA%\electron-builder\Cache`

To build offline, do the steps above once on a Windows PC that has internet. Then copy these three folders to the offline PC, in the same places:
- the whole project folder, including `node_modules`
- `%LOCALAPPDATA%\electron\Cache`
- `%LOCALAPPDATA%\electron-builder\Cache`

After that, `npm run dist:win` works on the offline PC without internet. Copying `node_modules` from Mac or Linux to Windows doesn't work, so prepare it on Windows.

### Common build problems

- **"npm is not recognized":** Node.js isn't on PATH. Reinstall Node.js and tick "Add to PATH", then open a new Command Prompt.
- **Errors about symbolic links or `winCodeSign`:** run the Command Prompt as Administrator, or turn on Windows Developer Mode, and build again.
- **Antivirus deletes or blocks the exe:** the exe isn't code-signed, so some antivirus tools flag it. Add an exception for the `dist` folder.

## Features

- Pick a username (remembered between runs)
- Finds hosts on your network automatically
- Server list with two starter servers; click **+** to create a new one
- Text channels per server; click **+** next to "Text channels" to add one
- Voice channels: click one to join, with mute, disconnect and a green ring around whoever is talking
- Real-time messages with avatars, timestamps and message grouping
- "Someone is typing..." indicator
- Online users list
- Last 100 messages kept per channel

Everything is stored in the host's memory, so servers, channels and messages reset when the host closes the app.

## Voice notes

- Voice uses WebRTC, so audio goes directly between computers. The host only helps them connect. No STUN or TURN servers are used, so it never contacts the internet.
- Everyone in a voice channel connects to everyone else, which works well for small groups (up to about 6-8 people).
- Use headphones to avoid echo.

## Browser mode (optional)

You can also run just the server and use a web browser instead of the app:

```bash
npm run server
```

It prints the addresses to open. It uses HTTPS with a self-signed certificate because browsers only allow the microphone on secure pages, so each browser shows a "not secure" warning the first time: click **Advanced**, then **Proceed**. `HTTP=1 npm run server` uses plain HTTP (voice then only works at `localhost`), and `PORT=4000` changes the port.

## Files

- `electron/main.js` – desktop app: window, hosting, and finding hosts on the network (UDP port 41234)
- `electron/preload.js` – the small bridge between the app window and the desktop features
- `server.js` – Express + Socket.IO chat server and in-memory data (TCP port 3000, listening on all network interfaces)
- `public/` – the user interface (HTML, CSS and JavaScript). The Socket.IO client is bundled in `public/vendor`, and only system fonts are used.
