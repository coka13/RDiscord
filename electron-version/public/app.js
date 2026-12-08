const $ = (id) => document.getElementById(id);
const desktop = window.rdiscord; // set by the desktop app, undefined in a browser

// ---- Connection ----
// Event handlers are collected with on() and attached whenever we (re)connect.
let socket = null;
const handlers = {};
const on = (event, fn) => (handlers[event] = fn);
let pendingName = null;

function connect(url, name) {
  if (socket) {
    socket.removeAllListeners();
    socket.disconnect();
  }
  pendingName = name;
  $('login-error').textContent = '';
  // In a browser, io() connects to the page's own server. The desktop app passes a URL.
  socket = url ? io(url, { transports: ['websocket'] }) : io();
  for (const [event, fn] of Object.entries(handlers)) socket.on(event, fn);
  socket.on('connect_error', () => {
    if (!state.username) {
      $('login-error').textContent = `Can't reach ${url || 'the server'}. Still trying...`;
    }
  });
}

const state = {
  username: null,
  servers: [],
  serverId: null,
  channelId: null,
};

// ---- Helpers ----
const COLORS = ['#5865f2', '#eb459e', '#23a559', '#f0b232', '#f23f43', '#00a8fc', '#9b59b6'];
function colorFor(name) {
  let h = 0;
  for (const ch of name) h = (h * 31 + ch.charCodeAt(0)) >>> 0;
  return COLORS[h % COLORS.length];
}
function avatar(name) {
  const el = document.createElement('span');
  el.className = 'avatar';
  el.style.background = colorFor(name);
  el.textContent = name[0].toUpperCase();
  return el;
}
function initials(name) {
  return name.split(/\s+/).map((w) => w[0]).join('').slice(0, 3).toUpperCase();
}
function formatTime(t) {
  const d = new Date(t);
  const sameDay = d.toDateString() === new Date().toDateString();
  const time = d.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
  return sameDay ? `Today at ${time}` : `${d.toLocaleDateString()} ${time}`;
}
const firstText = (s) => s.channels.find((c) => c.type === 'text');
const currentServer = () => state.servers.find((s) => s.id === state.serverId);
const currentChannel = () => currentServer()?.channels.find((c) => c.id === state.channelId);

// ---- Login ----
function login(name) {
  socket.emit('login', name, (res) => {
    if (res.error) return ($('login-error').textContent = res.error);
    state.username = res.username;
    state.servers = res.servers;
    $('login').classList.add('hidden');
    $('app').classList.remove('hidden');
    $('me-name').textContent = res.username;
    $('me-avatar').replaceWith(Object.assign(avatar(res.username), { id: 'me-avatar' }));
    const s = currentServer() || state.servers[0];
    selectChannel(s.id, (currentChannel() || firstText(s)).id);
  });
}

function chosenName() {
  const name = $('username').value.trim();
  if (!name) {
    $('login-error').textContent = 'Pick a username first';
    $('username').focus();
    return null;
  }
  localStorage.setItem('rdiscord-username', name);
  return name;
}

$('login-form').addEventListener('submit', (e) => {
  e.preventDefault();
  if (desktop) return; // the desktop app uses the host list below instead
  const name = chosenName();
  if (name) connect(null, name);
});
$('username').value = localStorage.getItem('rdiscord-username') || '';

// Log in when connected, and again automatically if the connection drops and comes back
on('connect', () => {
  leaveVoice(); // old voice connections are tied to the old connection
  login(state.username || pendingName);
});

// ---- Desktop app: host or join a server on the local network ----
function joinAddress(address, port = 3000) {
  const name = chosenName();
  if (!name) return;
  connect(`http://${address}:${port}`, name);
}

if (desktop) {
  $('continue-btn').classList.add('hidden');
  $('desktop-join').classList.remove('hidden');

  const renderHosts = (list) => {
    const ul = $('host-list');
    ul.innerHTML = '';
    if (!list.length) {
      ul.innerHTML = '<li class="searching">Looking for servers on your network...</li>';
      return;
    }
    for (const h of list) {
      const li = document.createElement('li');
      const b = document.createElement('button');
      b.type = 'button';
      const title = document.createElement('span');
      title.textContent = h.name;
      const addr = document.createElement('span');
      addr.className = 'host-addr';
      addr.textContent = `${h.address}:${h.port}`;
      b.append(title, addr);
      b.onclick = () => joinAddress(h.address, h.port);
      li.appendChild(b);
      ul.appendChild(li);
    }
  };
  renderHosts([]);
  desktop.onHosts(renderHosts);

  $('host-btn').onclick = async () => {
    const name = chosenName();
    if (!name) return;
    $('host-btn').disabled = true;
    try {
      const info = await desktop.host(`${name}'s server`);
      const where = info.addresses.map((a) => `${a}:${info.port}`).join(', ');
      $('me-host').textContent = where ? `Hosting at ${where}` : 'Hosting';
      connect(`http://localhost:${info.port}`, name);
    } catch (err) {
      $('login-error').textContent = 'Could not start hosting: ' + err.message;
      $('host-btn').disabled = false;
    }
  };

  // "192.168.1.20" or "192.168.1.20:3000"
  const joinManual = () => {
    const [address, port] = $('manual-addr').value.trim().split(':');
    if (address) joinAddress(address, Number(port) || 3000);
  };
  $('manual-join').onclick = joinManual;
  $('manual-addr').addEventListener('keydown', (e) => {
    if (e.key === 'Enter') {
      e.preventDefault();
      joinManual();
    }
  });
}

// ---- Rendering ----
function renderServers() {
  const nav = $('server-list');
  nav.innerHTML = '';
  for (const s of state.servers) {
    const b = document.createElement('button');
    b.className = 'server-icon' + (s.id === state.serverId ? ' active' : '');
    b.title = s.name;
    b.textContent = initials(s.name);
    b.onclick = () => selectChannel(s.id, firstText(s).id);
    nav.appendChild(b);
  }
  const add = document.createElement('button');
  add.className = 'server-icon add';
  add.title = 'Create server';
  add.textContent = '+';
  add.onclick = () => {
    const name = prompt('Server name');
    if (!name) return;
    socket.emit('createServer', name, (res) => {
      if (res.error) return alert(res.error);
      selectChannel(res.serverId, res.channelId);
    });
  };
  nav.appendChild(add);
}

function renderChannels() {
  const s = currentServer();
  $('server-name').textContent = s.name;
  const ul = $('channel-list');
  ul.innerHTML = '';
  for (const c of s.channels.filter((c) => c.type === 'text')) {
    const li = document.createElement('li');
    li.textContent = c.name;
    if (c.id === state.channelId) li.className = 'active';
    li.onclick = () => selectChannel(s.id, c.id);
    ul.appendChild(li);
  }

  const vl = $('voice-list');
  vl.innerHTML = '';
  for (const c of s.channels.filter((c) => c.type === 'voice')) {
    const li = document.createElement('li');
    const name = document.createElement('div');
    name.className = 'voice-name';
    if (voice.serverId === s.id && voice.channelId === c.id) name.classList.add('joined');
    name.textContent = c.name;
    name.onclick = () => joinVoice(s.id, c.id);
    const members = document.createElement('ul');
    members.className = 'voice-users';
    for (const m of c.voice || []) {
      const row = document.createElement('li');
      const av = avatar(m.name);
      av.dataset.voiceId = m.id;
      if (voice.speaking.has(m.id)) av.classList.add('speaking');
      const label = document.createElement('span');
      label.textContent = m.name;
      row.append(av, label);
      if (m.muted) {
        const icon = document.createElement('span');
        icon.className = 'muted-icon';
        icon.textContent = '🔇';
        row.appendChild(icon);
      }
      members.appendChild(row);
    }
    li.append(name, members);
    vl.appendChild(li);
  }
}

let lastAuthor = null;
let lastTime = 0;
function addMessage(msg) {
  const box = $('messages');
  box.querySelector('.empty')?.remove();
  const atBottom = box.scrollHeight - box.scrollTop - box.clientHeight < 60;

  const el = document.createElement('div');
  // Group consecutive messages from the same person within 5 minutes
  const grouped = msg.author === lastAuthor && msg.time - lastTime < 5 * 60 * 1000;
  el.className = 'msg' + (grouped ? ' cont' : '');
  el.appendChild(avatar(msg.author));

  const body = document.createElement('div');
  const head = document.createElement('div');
  head.className = 'msg-head';
  const author = document.createElement('span');
  author.className = 'msg-author';
  author.textContent = msg.author;
  author.style.color = colorFor(msg.author);
  const time = document.createElement('span');
  time.className = 'msg-time';
  time.textContent = formatTime(msg.time);
  head.append(author, time);
  const text = document.createElement('div');
  text.className = 'msg-text';
  text.textContent = msg.text;
  body.append(head, text);
  el.appendChild(body);
  box.appendChild(el);

  lastAuthor = msg.author;
  lastTime = msg.time;
  if (atBottom || msg.author === state.username) box.scrollTop = box.scrollHeight;
}

function selectChannel(serverId, channelId) {
  socket.emit('join', { serverId, channelId }, (res) => {
    if (res.error) return;
    state.serverId = serverId;
    state.channelId = channelId;
    renderServers();
    renderChannels();
    const name = currentChannel().name;
    $('channel-name').textContent = name;
    $('message-input').placeholder = `Message #${name}`;
    $('typing').textContent = '';

    const box = $('messages');
    box.innerHTML = '';
    lastAuthor = null;
    if (!res.messages.length) {
      box.innerHTML = `<div class="empty">This is the start of #${name}. Say hi!</div>`;
    }
    res.messages.forEach(addMessage);
    box.scrollTop = box.scrollHeight;
    $('message-input').focus();
  });
}

// ---- Sending ----
let lastTypingSent = 0;
$('message-form').addEventListener('submit', (e) => {
  e.preventDefault();
  const input = $('message-input');
  const text = input.value.trim();
  if (!text) return;
  socket.emit('message', { serverId: state.serverId, channelId: state.channelId, text });
  input.value = '';
});
$('message-input').addEventListener('input', () => {
  if (Date.now() - lastTypingSent > 2000) {
    lastTypingSent = Date.now();
    socket.emit('typing', { serverId: state.serverId, channelId: state.channelId });
  }
});

$('add-channel').onclick = () => {
  const name = prompt('Text channel name');
  if (!name) return;
  socket.emit('createChannel', { serverId: state.serverId, name, type: 'text' }, (res) => {
    if (res.error) return alert(res.error);
    selectChannel(state.serverId, res.channelId);
  });
};
$('add-voice').onclick = () => {
  const name = prompt('Voice channel name');
  if (!name) return;
  socket.emit('createChannel', { serverId: state.serverId, name, type: 'voice' }, (res) => {
    if (res.error) alert(res.error);
  });
};

// ---- Incoming events ----
on('message', ({ serverId, channelId, msg }) => {
  if (serverId === state.serverId && channelId === state.channelId) {
    addMessage(msg);
    $('typing').textContent = '';
  }
});

let typingTimer;
on('typing', (name) => {
  $('typing').textContent = `${name} is typing...`;
  clearTimeout(typingTimer);
  typingTimer = setTimeout(() => ($('typing').textContent = ''), 3000);
});

on('servers', (servers) => {
  state.servers = servers;
  if (!state.serverId) return;
  renderServers();
  renderChannels();
});

on('users', (list) => {
  const ul = $('user-list');
  ul.innerHTML = '';
  for (const name of list) {
    const li = document.createElement('li');
    const span = document.createElement('span');
    span.textContent = name;
    li.append(avatar(name), span);
    ul.appendChild(li);
  }
});

// ---- Voice (WebRTC mesh: every member connects directly to every other) ----
// No STUN/TURN servers: on a local network computers connect directly, with no internet needed
const ICE_SERVERS = [];
const voice = {
  serverId: null,
  channelId: null,
  stream: null, // our microphone
  peers: new Map(), // socketId -> RTCPeerConnection
  muted: false,
  speaking: new Set(), // socket ids currently talking
  meters: new Map(), // socketId -> { analyser, data, source }
  audioCtx: null,
};

async function joinVoice(serverId, channelId) {
  if (voice.serverId === serverId && voice.channelId === channelId) return;
  if (!voice.stream) {
    if (!navigator.mediaDevices?.getUserMedia) {
      return alert('Voice needs a secure page. Open the app using its https:// address.');
    }
    try {
      voice.stream = await navigator.mediaDevices.getUserMedia({ audio: true, video: false });
    } catch (err) {
      return alert('Could not access your microphone: ' + err.message);
    }
    voice.audioCtx = new AudioContext();
    voice.stream.getAudioTracks().forEach((t) => (t.enabled = !voice.muted));
  }
  closePeers();
  socket.emit('voice:join', { serverId, channelId }, async (res) => {
    if (res.error) return alert(res.error);
    voice.serverId = serverId;
    voice.channelId = channelId;
    addMeter(socket.id, voice.stream);
    const server = state.servers.find((s) => s.id === serverId);
    const channel = server?.channels.find((c) => c.id === channelId);
    $('voice-where').textContent = `${channel?.name} / ${server?.name}`;
    $('voice-bar').classList.remove('hidden');
    // We're the newcomer, so we call everyone already in the channel
    for (const p of res.peers) {
      const pc = createPeer(p.id);
      const offer = await pc.createOffer();
      await pc.setLocalDescription(offer);
      socket.emit('voice:signal', { to: p.id, data: { sdp: pc.localDescription } });
    }
    renderChannels();
  });
}

function createPeer(peerId) {
  const pc = new RTCPeerConnection({ iceServers: ICE_SERVERS });
  voice.peers.set(peerId, pc);
  voice.stream.getTracks().forEach((t) => pc.addTrack(t, voice.stream));
  pc.onicecandidate = (e) => {
    if (e.candidate) socket.emit('voice:signal', { to: peerId, data: { candidate: e.candidate } });
  };
  pc.ontrack = (e) => {
    let audio = document.getElementById('audio-' + peerId);
    if (!audio) {
      audio = document.createElement('audio');
      audio.id = 'audio-' + peerId;
      audio.autoplay = true;
      $('audio-sinks').appendChild(audio);
    }
    audio.srcObject = e.streams[0];
    addMeter(peerId, e.streams[0]);
  };
  pc.onconnectionstatechange = () => {
    if (pc.connectionState === 'failed') removePeer(peerId);
  };
  return pc;
}

function removePeer(peerId) {
  voice.peers.get(peerId)?.close();
  voice.peers.delete(peerId);
  document.getElementById('audio-' + peerId)?.remove();
  removeMeter(peerId);
}

function closePeers() {
  [...voice.peers.keys()].forEach(removePeer);
  [...voice.meters.keys()].forEach(removeMeter);
}

function leaveVoice() {
  if (!voice.channelId) return;
  socket.emit('voice:leave');
  closePeers();
  voice.stream?.getTracks().forEach((t) => t.stop());
  voice.audioCtx?.close();
  Object.assign(voice, { serverId: null, channelId: null, stream: null, audioCtx: null });
  $('voice-bar').classList.add('hidden');
  if (state.serverId) renderChannels();
}

on('voice:signal', async ({ from, data }) => {
  if (!voice.channelId) return;
  let pc = voice.peers.get(from);
  if (data.sdp) {
    if (data.sdp.type === 'offer') {
      if (!pc) pc = createPeer(from);
      await pc.setRemoteDescription(data.sdp);
      const answer = await pc.createAnswer();
      await pc.setLocalDescription(answer);
      socket.emit('voice:signal', { to: from, data: { sdp: pc.localDescription } });
    } else if (pc) {
      await pc.setRemoteDescription(data.sdp);
    }
  } else if (data.candidate && pc) {
    try { await pc.addIceCandidate(data.candidate); } catch {}
  }
});

on('voice:peer-left', removePeer);

$('voice-leave').onclick = leaveVoice;
$('voice-mute').onclick = () => {
  voice.muted = !voice.muted;
  voice.stream?.getAudioTracks().forEach((t) => (t.enabled = !voice.muted));
  const btn = $('voice-mute');
  btn.textContent = voice.muted ? '🔇' : '🎤';
  btn.title = voice.muted ? 'Unmute' : 'Mute';
  btn.classList.toggle('on', voice.muted);
  socket.emit('voice:mute', voice.muted);
};

// Speaking indicator: measure the volume of each stream
function addMeter(id, stream) {
  if (!voice.audioCtx || voice.meters.has(id)) return;
  const source = voice.audioCtx.createMediaStreamSource(stream);
  const analyser = voice.audioCtx.createAnalyser();
  analyser.fftSize = 512;
  source.connect(analyser);
  voice.meters.set(id, { analyser, source, data: new Uint8Array(analyser.fftSize) });
}
function removeMeter(id) {
  voice.meters.get(id)?.source.disconnect();
  voice.meters.delete(id);
  voice.speaking.delete(id);
}
setInterval(() => {
  if (voice.audioCtx?.state === 'suspended') voice.audioCtx.resume();
  for (const [id, m] of voice.meters) {
    m.analyser.getByteTimeDomainData(m.data);
    let sum = 0;
    for (const v of m.data) sum += (v - 128) ** 2;
    const loud = Math.sqrt(sum / m.data.length) > 4 && !(id === socket.id && voice.muted);
    if (loud) m.lastLoud = Date.now();
    // Hold the ring briefly so it doesn't flicker between words
    if (Date.now() - (m.lastLoud || 0) < 400) voice.speaking.add(id);
    else voice.speaking.delete(id);
  }
  document.querySelectorAll('[data-voice-id]').forEach((el) => {
    el.classList.toggle('speaking', voice.speaking.has(el.dataset.voiceId));
  });
}, 150);
