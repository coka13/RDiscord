// Gives the page a small, safe API for desktop-only features.
const { contextBridge, ipcRenderer } = require('electron');

contextBridge.exposeInMainWorld('rdiscord', {
  desktop: true,
  // Start the chat server on this computer. Resolves to { port, addresses }.
  host: (name) => ipcRenderer.invoke('host', name),
  // Called with the list of RDiscord hosts found on the local network.
  onHosts: (cb) => ipcRenderer.on('hosts', (_e, list) => cb(list)),
});
