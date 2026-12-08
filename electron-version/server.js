// RDiscord: a minimal Discord-like chat server.
// Everything is kept in memory, so data resets when the server restarts.
const fs = require('fs');
const os = require('os');
const path = require('path');
const http = require('http');
const https = require('https');
const express = require('express');
const { Server } = require('socket.io');
const selfsigned = require('selfsigned');

// When run on its own (npm run server), the server uses HTTPS so browsers allow the
// microphone. The desktop app starts it with plain HTTP instead: it doesn't need HTTPS.
const PORT = Number(process.env.PORT) || 3000;
const USE_HTTPS = !process.env.HTTP;
const MAX_HISTORY = 100;

const app = express();
// The desktop app loads its page from disk, so allow connections from any origin
const io = new Server({ cors: { origin: '*' } });

app.use(express.static(path.join(__dirname, 'public')));

// ---- In-memory data ----
let nextId = 1;
const newId = () => String(nextId++);

// servers: { id, name, channels: [{ id, name, type: 'text'|'voice', messages: [] }] }
const servers = [];

function createServer(name, textChannels = ['general'], voiceChannels = ['General']) {
  const s = { id: newId(), name, channels: [] };
  textChannels.forEach((c) => s.channels.push({ id: newId(), name: c, type: 'text', messages: [] }));
  voiceChannels.forEach((c) => s.channels.push({ id: newId(), name: c, type: 'voice', messages: [] }));
  servers.push(s);
  return s;
}

createServer('Lobby', ['general', 'random', 'help'], ['General', 'Chill']);
createServer('Gaming', ['general', 'lfg'], ['General']);

// Voice: "serverId:channelId" -> Map(socketId -> { id, name, muted })
const voiceRooms = new Map();
const voiceKey = (serverId, channelId) => `voice:${serverId}:${channelId}`;
const voiceMembers = (serverId, channelId) =>
  [...(voiceRooms.get(voiceKey(serverId, channelId))?.values() || [])];

const findServer = (id) => servers.find((s) => s.id === id);
const findChannel = (serverId, channelId) =>
  findServer(serverId)?.channels.find((c) => c.id === channelId);

// Public view of servers (no message history)
const serverList = () =>
  servers.map((s) => ({
    id: s.id,
    name: s.name,
    channels: s.channels.map((c) => ({
      id: c.id,
      name: c.name,
      type: c.type,
      ...(c.type === 'voice' && { voice: voiceMembers(s.id, c.id) }),
    })),
  }));

const clean = (str, max) => String(str ?? '').trim().slice(0, max);
const cleanName = (str) => clean(str, 32).toLowerCase().replace(/\s+/g, '-');

// Online users: socket.id -> username
const users = new Map();
const onlineList = () => [...new Set(users.values())].sort();

io.on('connection', (socket) => {
  let currentRoom = null;
  let currentVoice = null; // voice room key this socket is in

  function leaveVoice() {
    if (!currentVoice) return;
    const room = voiceRooms.get(currentVoice);
    room?.delete(socket.id);
    if (room && room.size === 0) voiceRooms.delete(currentVoice);
    socket.to(currentVoice).emit('voice:peer-left', socket.id);
    socket.leave(currentVoice);
    currentVoice = null;
    io.emit('servers', serverList());
  }

  socket.on('login', (username, ack) => {
    const name = clean(username, 24);
    if (!name) return ack?.({ error: 'Pick a username' });
    users.set(socket.id, name);
    ack?.({ ok: true, username: name, servers: serverList() });
    io.emit('users', onlineList());
  });

  // Every handler below requires login
  const requireUser = (fn) => (...args) => {
    if (!users.has(socket.id)) return;
    fn(...args);
  };

  socket.on('join', requireUser(({ serverId, channelId }, ack) => {
    const channel = findChannel(serverId, channelId);
    if (!channel || channel.type !== 'text') return ack?.({ error: 'Channel not found' });
    if (currentRoom) socket.leave(currentRoom);
    currentRoom = `${serverId}:${channelId}`;
    socket.join(currentRoom);
    ack?.({ ok: true, messages: channel.messages });
  }));

  socket.on('message', requireUser(({ serverId, channelId, text }) => {
    const channel = findChannel(serverId, channelId);
    const body = clean(text, 2000);
    if (!channel || channel.type !== 'text' || !body) return;
    const msg = {
      id: newId(),
      author: users.get(socket.id),
      text: body,
      time: Date.now(),
    };
    channel.messages.push(msg);
    if (channel.messages.length > MAX_HISTORY) channel.messages.shift();
    io.to(`${serverId}:${channelId}`).emit('message', { serverId, channelId, msg });
  }));

  socket.on('typing', requireUser(({ serverId, channelId }) => {
    socket.to(`${serverId}:${channelId}`).emit('typing', users.get(socket.id));
  }));

  socket.on('createServer', requireUser((name, ack) => {
    const n = clean(name, 32);
    if (!n) return ack?.({ error: 'Server name required' });
    const s = createServer(n);
    io.emit('servers', serverList());
    ack?.({ ok: true, serverId: s.id, channelId: s.channels[0].id });
  }));

  socket.on('createChannel', requireUser(({ serverId, name, type }, ack) => {
    const s = findServer(serverId);
    const kind = type === 'voice' ? 'voice' : 'text';
    const n = kind === 'voice' ? clean(name, 32) : cleanName(name);
    if (!s || !n) return ack?.({ error: 'Channel name required' });
    if (s.channels.some((c) => c.type === kind && c.name === n)) {
      return ack?.({ error: 'Channel already exists' });
    }
    const c = { id: newId(), name: n, type: kind, messages: [] };
    s.channels.push(c);
    io.emit('servers', serverList());
    ack?.({ ok: true, channelId: c.id });
  }));

  // ---- Voice (WebRTC signaling) ----
  // The newcomer gets the list of peers already in the channel and sends each an offer.
  socket.on('voice:join', requireUser(({ serverId, channelId }, ack) => {
    const channel = findChannel(serverId, channelId);
    if (!channel || channel.type !== 'voice') return ack?.({ error: 'Voice channel not found' });
    leaveVoice();
    currentVoice = voiceKey(serverId, channelId);
    if (!voiceRooms.has(currentVoice)) voiceRooms.set(currentVoice, new Map());
    const room = voiceRooms.get(currentVoice);
    const peers = [...room.values()];
    room.set(socket.id, { id: socket.id, name: users.get(socket.id), muted: false });
    socket.join(currentVoice);
    io.emit('servers', serverList());
    ack?.({ ok: true, peers });
  }));

  socket.on('voice:signal', requireUser(({ to, data }) => {
    // Only relay between sockets in the same voice channel
    if (!currentVoice || !voiceRooms.get(currentVoice)?.has(to)) return;
    io.to(to).emit('voice:signal', { from: socket.id, data });
  }));

  socket.on('voice:mute', requireUser((muted) => {
    const me = currentVoice && voiceRooms.get(currentVoice)?.get(socket.id);
    if (!me) return;
    me.muted = !!muted;
    io.emit('servers', serverList());
  }));

  socket.on('voice:leave', leaveVoice);

  socket.on('disconnect', () => {
    leaveVoice();
    if (users.delete(socket.id)) io.emit('users', onlineList());
  });
});

// ---- Startup ----
function lanAddresses() {
  return Object.values(os.networkInterfaces())
    .flat()
    .filter((i) => i && i.family === 'IPv4' && !i.internal)
    .map((i) => i.address);
}

// Create a self-signed certificate once and reuse it on later starts
async function loadCertificate(certDir) {
  const keyFile = path.join(certDir, 'key.pem');
  const certFile = path.join(certDir, 'cert.pem');
  if (fs.existsSync(keyFile) && fs.existsSync(certFile)) {
    return { key: fs.readFileSync(keyFile), cert: fs.readFileSync(certFile) };
  }
  console.log('Creating a self-signed certificate (first run only)...');
  const notAfter = new Date();
  notAfter.setFullYear(notAfter.getFullYear() + 10);
  const pems = await selfsigned.generate([{ name: 'commonName', value: 'rdiscord.local' }], {
    keySize: 2048,
    algorithm: 'sha256',
    notAfterDate: notAfter,
    extensions: [
      {
        name: 'subjectAltName',
        altNames: [
          { type: 2, value: 'localhost' },
          { type: 7, ip: '127.0.0.1' },
          ...lanAddresses().map((ip) => ({ type: 7, ip })),
        ],
      },
    ],
  });
  fs.mkdirSync(certDir, { recursive: true });
  fs.writeFileSync(keyFile, pems.private);
  fs.writeFileSync(certFile, pems.cert);
  return { key: pems.private, cert: pems.cert };
}

// Start the chat server. Resolves once it is listening.
async function startServer({ port = PORT, useHttps = false, certDir = path.join(__dirname, 'certs') } = {}) {
  const server = useHttps
    ? https.createServer(await loadCertificate(certDir), app)
    : http.createServer(app);
  await new Promise((resolve, reject) => {
    server.once('error', reject);
    server.listen(port, resolve);
  });
  io.attach(server);
  return { server, port: server.address().port, addresses: lanAddresses() };
}

module.exports = { startServer, lanAddresses };

// Run directly: web mode for browsers
if (require.main === module) {
  startServer({ port: PORT, useHttps: USE_HTTPS }).then(({ port, addresses }) => {
    const scheme = USE_HTTPS ? 'https' : 'http';
    console.log('\nRDiscord is running:');
    console.log(`  This computer:  ${scheme}://localhost:${port}`);
    addresses.forEach((ip) => console.log(`  Your network:   ${scheme}://${ip}:${port}`));
    if (USE_HTTPS) {
      console.log('\nThe certificate is self-signed, so browsers show a warning the first time.');
      console.log('Click "Advanced" and then "Proceed" (or "Accept the risk") to continue.\n');
    }
  });
}
