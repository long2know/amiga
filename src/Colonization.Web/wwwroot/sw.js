// Minimal service worker: makes the app installable; always goes to the network (the game is streamed
// from the server, so there is nothing useful to cache offline).
self.addEventListener('install', () => self.skipWaiting());
self.addEventListener('activate', e => e.waitUntil(self.clients.claim()));
self.addEventListener('fetch', () => {});
