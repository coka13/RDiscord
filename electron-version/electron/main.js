// RDiscord desktop app. One person clicks "Host" and their app runs the chat server;
// everyone else on the same network sees it in the list and joins with one click.
const path = require('path');
const os = require('os');
const dgram = require('dgram');
const { app, BrowserWindow, ipcMain, session, shell } = require('electron');
const { startServer } = require('../server');

const APP_PORT = 3000;
const DISCOVERY_PORT = 41234; // UDP port used to announce and find hosts
const BEACON_EVERY_MS = 2000;
const HOST_TIMEOUT_MS = 6000;

let win = null;
let hosting = null; // { port, addresses } once this computer is hosting

function createWindow() {
  win = new BrowserWindow({
    width: 1280,
    height: 800,
    minWidth: 900,
    minHeight: 600,
    title: 'RDiscord',
    backgroundColor: '#313338',
    autoHideMenuBar: true,
    webPreferences: { preload: path.join(__dirname, 'preload.js') },
  });
  win.loadFile(path.join(__dirname, '..', 'public', 'index.html'));
  // Open links in the normal browser, not inside the app
  win.webContents.setWindowOpenHandler(({ url }) => {
    shell.openExternal(url);
    return { action: 'deny' };
  });
}

// Broadcast addresses for every local network this computer is on
function broadcastAddresses() {
  const list = new Set(['255.255.255.255']);
  for (const i of Object.values(os.networkInterfaces()).flat()) {
    if (!i || i.family !== 'IPv4' || i.internal) continue;
    const ip = i.address.split('.').map(Number);
    const mask = i.netmask.split('.').map(Number);
    list.add(ip.map((b, n) => (b | (~mask[n] & 255))).join('.'));
  }
  return [...list];
}

// ---- Hosting: run the server and announce it on the network ----
async function host(name) {
  if (hosting) return hosting;
  let result;
  try {
    result = await startServer({ port: APP_PORT });
  } catch (err) {
    if (err.code !== 'EADDRINUSE') throw err;
    result = await startServer({ port: 0 }); // port 3000 busy: pick any free one
  }
  hosting = { port: result.port, addresses: result.addresses };

  const beacon = dgram.createSocket('udp4');
  beacon.bind(() => {
    beacon.setBroadcast(true);
    const message = Buffer.from(JSON.stringify({ app: 'rdiscord', name, port: hosting.port }));
    const send = () => {
      for (const addr of broadcastAddresses()) {
        beacon.send(message, DISCOVERY_PORT, addr, () => {});
      }
    };
    send();
    setInterval(send, BEACON_EVERY_MS);
  });
  return hosting;
}

// ---- Discovery: listen for other hosts' announcements ----
function startDiscovery() {
  const found = new Map(); // "ip:port" -> { name, address, port, seen }
  const listener = dgram.createSocket({ type: 'udp4', reuseAddr: true });
  listener.on('message', (buf, rinfo) => {
    try {
      const msg = JSON.parse(buf.toString());
      if (msg.app !== 'rdiscord' || !msg.port) return;
      const name = String(msg.name || 'RDiscord').slice(0, 40);
      found.set(`${rinfo.address}:${msg.port}`, {
        name,
        address: rinfo.address,
        port: msg.port,
        seen: Date.now(),
      });
    } catch {}
  });
  listener.on('error', (err) => console.warn('Discovery unavailable:', err.message));
  listener.bind(DISCOVERY_PORT);

  setInterval(() => {
    for (const [key, h] of found) if (Date.now() - h.seen > HOST_TIMEOUT_MS) found.delete(key);
    const list = [...found.values()].map(({ name, address, port }) => ({ name, address, port }));
    win?.webContents.send('hosts', list);
  }, 1000);
}

app.whenReady().then(() => {
  // Allow microphone access for voice channels; deny everything else
  session.defaultSession.setPermissionRequestHandler((_wc, permission, cb) => cb(permission === 'media'));
  session.defaultSession.setPermissionCheckHandler((_wc, permission) => permission === 'media');

  ipcMain.handle('host', (_e, name) => host(String(name || 'RDiscord').slice(0, 40)));
  startDiscovery();
  createWindow();
});

app.on('window-all-closed', () => app.quit());
