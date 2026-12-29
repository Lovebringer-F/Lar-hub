// LAR Hub - Cross-platform Node.js relay server and Web Dashboard (zero npm dependencies).
// Lovebringer's Animated Realms - https://www.patreon.com/larbattlemaps
// Repository: https://github.com/Lovebringer-F/Lar-hub

const http = require('http');
const https = require('https');
const fs = require('fs');
const path = require('path');
const os = require('os');
const crypto = require('crypto');
const { spawn } = require('child_process');

const HUB_VERSION = '1.0.5';
const HUB_NAME = 'LAR Hub';
const DEFAULT_PORT = 30001;
const CATALOG_URL = 'https://raw.githubusercontent.com/Lovebringer-F/Lar-hub/main/catalog.json';
const REPO_URL = 'https://github.com/Lovebringer-F/Lar-hub';
const RELEASES_URL = 'https://github.com/Lovebringer-F/Lar-hub/releases/latest';
const PATREON_URL = 'https://www.patreon.com/larbattlemaps';
const WS_GUID = '258EAFA5-E914-47DA-95CA-C5AB0DC85B11';
const COMPANION_PREFIX = '/modules/lar-daggerheart-irl/companion/';

const ROOT_DIR = path.resolve(__dirname, '..');
const HUB_DIR = path.join(ROOT_DIR, 'hub');
const DATA_DIR = path.join(os.homedir(), '.lar-hub');
const SETTINGS_PATH = path.join(DATA_DIR, 'settings.json');
const CACHE_PATH = path.join(DATA_DIR, 'catalog-cache.json');

try { fs.mkdirSync(DATA_DIR, { recursive: true }); } catch (_) {}

function loadSettings() {
    const s = { port: DEFAULT_PORT, openOnStart: true };
    try {
        if (fs.existsSync(SETTINGS_PATH)) {
            const parsed = JSON.parse(fs.readFileSync(SETTINGS_PATH, 'utf8'));
            const p = Number(parsed.port);
            if (Number.isInteger(p) && p >= 1024 && p <= 65535) s.port = p;
            if (typeof parsed.openOnStart === 'boolean') s.openOnStart = parsed.openOnStart;
        }
    } catch (_) {}
    const envP = Number(process.env.PORT);
    if (Number.isInteger(envP) && envP >= 1024 && envP <= 65535) s.port = envP;
    return s;
}

function saveSettings(s) {
    try { fs.writeFileSync(SETTINGS_PATH, JSON.stringify({ port: s.port, openOnStart: s.openOnStart }, null, 2), 'utf8'); } catch (_) {}
}

const settings = loadSettings();
const logs = [];
const MAX_LOGS = 250;

function appendLog(line) {
    const ts = new Date().toTimeString().slice(0, 8);
    const full = `[${ts}] ${line}`;
    logs.push(full);
    if (logs.length > MAX_LOGS) logs.shift();
    console.log(full);
}

function compareVersions(a, b) {
    const parse = (v) => String(v || '0').trim().replace(/^v/i, '').split('-')[0].split('.').map(n => parseInt(n, 10) || 0);
    const pa = parse(a);
    const pb = parse(b);
    const len = Math.max(pa.length, pb.length);
    for (let i = 0; i < len; i++) {
        const va = pa[i] || 0;
        const vb = pb[i] || 0;
        if (va !== vb) return va < vb ? -1 : 1;
    }
    return 0;
}

function fetchUrl(urlStr, timeoutMs = 8000, allowIpFallback = true) {
    return new Promise((resolve, reject) => {
        const u = new URL(urlStr);
        if (allowIpFallback && u.hostname.toLowerCase() === 'localhost') {
            u.hostname = '127.0.0.1';
        }
        const mod = u.protocol === 'https:' ? https : http;
        const req = mod.request({
            hostname: u.hostname,
            port: u.port || (u.protocol === 'https:' ? 443 : 80),
            path: u.pathname + u.search,
            method: 'GET',
            headers: { 'User-Agent': `LAR-Hub/${HUB_VERSION}` },
            timeout: timeoutMs,
            rejectUnauthorized: false
        }, (res) => {
            if (res.statusCode >= 300 && res.statusCode < 400 && res.headers.location) {
                res.resume();
                fetchUrl(new URL(res.headers.location, urlStr).toString(), timeoutMs).then(resolve, reject);
                return;
            }
            const chunks = [];
            res.on('data', c => chunks.push(c));
            res.on('end', () => resolve({ statusCode: res.statusCode, headers: res.headers, body: Buffer.concat(chunks) }));
        });
        req.on('timeout', () => { req.destroy(new Error('Request timed out')); });
        req.on('error', reject);
        req.end();
    });
}

let rawCatalog = null;
let catalogSource = 'local';
let lastChecked = '';
const remoteManifests = new Map();

function loadInitialCatalog() {
    for (const [p, src] of [[CACHE_PATH, 'cache'], [path.join(ROOT_DIR, 'catalog.json'), 'local']]) {
        try {
            if (fs.existsSync(p)) {
                rawCatalog = JSON.parse(fs.readFileSync(p, 'utf8'));
                catalogSource = src;
                return;
            }
        } catch (_) {}
    }
    rawCatalog = {
        hubLatestVersion: HUB_VERSION,
        hubDownloadUrl: RELEASES_URL,
        hubRepoUrl: REPO_URL,
        patreonUrl: PATREON_URL,
        modules: []
    };
}

async function refreshCatalogRemote() {
    try {
        const res = await fetchUrl(CATALOG_URL, 7000);
        if (res.statusCode >= 200 && res.statusCode < 300) {
            const text = res.body.toString('utf8');
            const parsed = JSON.parse(text);
            rawCatalog = parsed;
            catalogSource = 'remote';
            try { fs.writeFileSync(CACHE_PATH, text, 'utf8'); } catch (_) {}
            appendLog('[Catalog] Synced remote catalog.json from GitHub');
        }
    } catch (err) {
        appendLog(`[Catalog] Remote fetch skipped (${err.message}), using cached catalog`);
    }

    const mods = Array.isArray(rawCatalog?.modules) ? rawCatalog.modules : [];
    await Promise.all(mods.map(async (m) => {
        if (!m?.id || !m?.manifestUrl) return;
        try {
            const res = await fetchUrl(m.manifestUrl, 6000);
            if (res.statusCode >= 200 && res.statusCode < 300) {
                remoteManifests.set(m.id, JSON.parse(res.body.toString('utf8')));
            }
        } catch (_) {}
    }));
    lastChecked = new Date().toTimeString().slice(0, 5);
}

let foundrySocket = null;
const playerSockets = new Set();
let foundryOrigin = '';
let installedModules = new Map();
let cachedMindmapRaw = '';
let cachedState = {
    type: 'full_state',
    gmFear: 0,
    gmFearMax: 12,
    clientConfig: { joystickEnabled: true, mindmapEnabled: false },
    actors: []
};

function buildCatalogResponse() {
    const cat = rawCatalog || {};
    const hubLatest = String(cat.hubLatestVersion || HUB_VERSION);
    const modules = (Array.isArray(cat.modules) ? cat.modules : []).map(m => {
        const id = String(m.id || '');
        const rMan = remoteManifests.get(id) || null;
        const inst = installedModules.get(id) || null;
        const latestVersion = String(rMan?.version || m.version || '');
        const installedVersion = String(inst?.version || '');
        const updateAvailable = Boolean(inst && latestVersion && installedVersion && compareVersions(installedVersion, latestVersion) < 0);
        return {
            id,
            title: String(m.title || rMan?.title || id),
            badge: String(m.badge || ''),
            description: m.description ?? rMan?.description ?? '',
            manifestUrl: String(m.manifestUrl || ''),
            githubUrl: String(m.githubUrl || ''),
            marketplaceUrl: String(m.marketplaceUrl || ''),
            launchPath: String(m.launchPath || ''),
            launchLabel: m.launchLabel ?? null,
            latestVersion,
            installed: Boolean(inst),
            installedVersion,
            active: Boolean(inst?.active),
            updateAvailable
        };
    });

    return {
        hubCurrentVersion: HUB_VERSION,
        hubLatestVersion: hubLatest,
        hubUpdateAvailable: compareVersions(HUB_VERSION, hubLatest) < 0,
        hubDownloadUrl: String(cat.hubDownloadUrl || RELEASES_URL),
        hubRepoUrl: String(cat.hubRepoUrl || REPO_URL),
        patreonUrl: String(cat.patreonUrl || PATREON_URL),
        source: catalogSource,
        lastChecked,
        modules
    };
}

function getSortedLocalUrls(port) {
    const virtualHints = ['virtual', 'vmware', 'vbox', 'hyper-v', 'wsl', 'docker', 'tailscale', 'wireguard', 'zerotier', 'tun', 'tap', 'vpn'];
    const nets = os.networkInterfaces();
    const scored = [];
    const seen = new Set();

    for (const [name, list] of Object.entries(nets)) {
        const lower = name.toLowerCase();
        const isVirt = virtualHints.some(h => lower.includes(h));
        for (const info of (list || [])) {
            if (info.family !== 'IPv4' || info.internal) continue;
            if (info.address.startsWith('127.') || info.address.startsWith('169.254.')) continue;
            const url = `http://${info.address}:${port}`;
            if (seen.has(url)) continue;
            seen.add(url);
            let score = 50;
            if (isVirt) score += 100;
            if (info.address.startsWith('192.168.')) score -= 25;
            else if (info.address.startsWith('10.')) score -= 12;
            scored.push({ url, score });
        }
    }
    scored.sort((a, b) => a.score - b.score);
    const urls = scored.map(x => x.url);
    if (!urls.length) urls.push(`http://localhost:${port}`);
    return urls;
}

function getMime(filePath) {
    const ext = path.extname(filePath).toLowerCase();
    const map = {
        '.html': 'text/html; charset=utf-8',
        '.css': 'text/css; charset=utf-8',
        '.js': 'application/javascript; charset=utf-8',
        '.mjs': 'application/javascript; charset=utf-8',
        '.json': 'application/json; charset=utf-8',
        '.png': 'image/png',
        '.svg': 'image/svg+xml',
        '.jpg': 'image/jpeg',
        '.jpeg': 'image/jpeg',
        '.webp': 'image/webp',
        '.ico': 'image/x-icon'
    };
    return map[ext] || 'application/octet-stream';
}

function buildSafeFoundryPath(rawPath) {
    if (!rawPath) return null;
    const cleaned = String(rawPath).replace(/\\/g, '/').replace(/^\/+/, '');
    if (cleaned.startsWith('//')) return null;
    const parts = cleaned.split('/').filter(Boolean);
    if (!parts.length || parts.some(p => p === '.' || p === '..')) return null;
    return '/' + parts.map(p => encodeURIComponent(decodeURIComponent(p))).join('/');
}

function encodeWsFrame(text) {
    const payload = Buffer.from(text, 'utf8');
    let header;
    if (payload.length < 126) {
        header = Buffer.from([0x81, payload.length]);
    } else if (payload.length < 65536) {
        header = Buffer.alloc(4);
        header[0] = 0x81; header[1] = 126;
        header.writeUInt16BE(payload.length, 2);
    } else {
        header = Buffer.alloc(10);
        header[0] = 0x81; header[1] = 127;
        header.writeUInt32BE(0, 2);
        header.writeUInt32BE(payload.length, 6);
    }
    return Buffer.concat([header, payload]);
}

function sendWs(socket, text) {
    if (!socket || socket.destroyed) return;
    try { socket.write(encodeWsFrame(text)); } catch (_) {}
}

function attachWsReader(socket, onMessage, onClose) {
    let buf = Buffer.alloc(0);
    socket.on('data', (chunk) => {
        buf = Buffer.concat([buf, chunk]);
        while (buf.length >= 2) {
            const b0 = buf[0];
            const b1 = buf[1];
            const opcode = b0 & 0x0f;
            const masked = (b1 & 0x80) !== 0;
            let len = b1 & 0x7f;
            let offset = 2;
            if (len === 126) {
                if (buf.length < 4) return;
                len = buf.readUInt16BE(2);
                offset = 4;
            } else if (len === 127) {
                if (buf.length < 10) return;
                len = buf.readUInt32BE(6);
                offset = 10;
            }
            const maskLen = masked ? 4 : 0;
            if (buf.length < offset + maskLen + len) return;
            const mask = masked ? buf.slice(offset, offset + 4) : null;
            const payload = Buffer.from(buf.slice(offset + maskLen, offset + maskLen + len));
            buf = buf.slice(offset + maskLen + len);
            if (masked && mask) {
                for (let i = 0; i < payload.length; i++) payload[i] ^= mask[i % 4];
            }
            if (opcode === 0x8) { socket.end(); return; }
            if (opcode === 0x9) {
                try { socket.write(Buffer.concat([Buffer.from([0x8a, payload.length]), payload])); } catch (_) {}
                continue;
            }
            if (opcode === 0x1) onMessage(payload.toString('utf8'));
        }
    });
    socket.on('close', onClose);
    socket.on('error', () => { try { socket.destroy(); } catch (_) {} });
}

function processFoundryMessage(raw) {
    try {
        const msg = JSON.parse(raw);
        if (!msg || !msg.type) return true;
        if (msg.type === 'foundry_info') {
            if (msg.origin) {
                foundryOrigin = String(msg.origin).replace(/\/+$/, '');
                appendLog(`[Foundry] Origin: ${foundryOrigin}`);
            }
            if (Array.isArray(msg.installedModules)) {
                const map = new Map();
                for (const m of msg.installedModules) {
                    if (m?.id) map.set(String(m.id), m);
                }
                installedModules = map;
                appendLog(`[Foundry] Received installed modules (${map.size})`);
            }
            return false;
        }
        if (msg.type === 'full_state') {
            if (msg.foundryOrigin) foundryOrigin = String(msg.foundryOrigin).replace(/\/+$/, '');
            cachedState = msg;
        } else if (msg.type === 'client_config' && msg.clientConfig) {
            cachedState.clientConfig = msg.clientConfig;
        } else if (msg.type === 'roster_update' && Array.isArray(msg.actors)) {
            cachedState.actors = msg.actors;
        } else if (msg.type === 'fear_sync') {
            cachedState.gmFear = msg.gmFear;
            if (msg.gmFearMax) cachedState.gmFearMax = msg.gmFearMax;
        } else if (msg.type === 'actor_sync' && msg.actor?.id) {
            const idx = (cachedState.actors || []).findIndex(a => a.id === msg.actor.id);
            if (idx >= 0) cachedState.actors[idx] = msg.actor;
            else cachedState.actors.push(msg.actor);
        } else if (msg.type === 'mindmap_state') {
            cachedMindmapRaw = raw;
        }
    } catch (_) {}
    return true;
}

function readReqBody(req) {
    return new Promise((resolve) => {
        const chunks = [];
        req.on('data', c => chunks.push(c));
        req.on('end', () => resolve(Buffer.concat(chunks).toString('utf8')));
    });
}

function waitingHtml() {
    return `<!DOCTYPE html><html lang="ru"><head><meta charset="UTF-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta http-equiv="refresh" content="4"><title>LAR Hub</title><style>body{margin:0;min-height:100vh;display:flex;align-items:center;justify-content:center;background:#0e1016;color:#eae8f2;font-family:sans-serif;padding:20px;box-sizing:border-box}.card{max-width:380px;width:100%;text-align:center;background:#161924;border:1px solid rgba(212,168,79,0.45);border-radius:14px;padding:26px 22px}img{width:64px;height:64px;border-radius:12px;margin-bottom:12px}h1{margin:0 0 8px;color:#f3e6c4}p{font-size:13px;color:#9da3b8}a{display:inline-block;margin:6px 4px 0;padding:7px 12px;border-radius:8px;font-size:12px;font-weight:700;text-decoration:none;background:#d4a84f;color:#14151b}</style></head><body><div class="card"><img src="/hub/logo.png" alt="LAR"><h1>LAR Hub</h1><p>Waiting for Foundry VTT with <b>LAR - Daggerheart IRL</b>...</p><a href="/hub">LAR Hub</a><a href="${PATREON_URL}" target="_blank">Patreon</a></div></body></html>`;
}

let server = null;

function createServerInstance() {
    const srv = http.createServer(async (req, res) => {
        const u = new URL(req.url, `http://localhost:${settings.port}`);
        const pathname = u.pathname;

        if (req.method === 'POST') {
            const rawBody = await readReqBody(req);
            if (pathname === '/api/hub/check-updates') {
                await refreshCatalogRemote();
                res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' });
                res.end(JSON.stringify(buildCatalogResponse()));
                return;
            }
            if (pathname === '/api/hub/settings') {
                try {
                    const body = JSON.parse(rawBody || '{}');
                    const prevPort = settings.port;
                    const np = Number(body.port);
                    if (Number.isInteger(np) && np >= 1024 && np <= 65535) settings.port = np;
                    if (typeof body.openOnStart === 'boolean') settings.openOnStart = body.openOnStart;
                    saveSettings(settings);
                    res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' });
                    res.end('{"ok":true}');
                    if (settings.port !== prevPort) setTimeout(() => restartHttpServer(), 300);
                } catch (_) {
                    res.writeHead(400, { 'Content-Type': 'application/json; charset=utf-8' });
                    res.end('{"ok":false}');
                }
                return;
            }
            if (pathname === '/api/hub/restart') {
                res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' });
                res.end('{"ok":true}');
                setTimeout(() => restartHttpServer(), 250);
                return;
            }
            res.writeHead(404); res.end('Not Found');
            return;
        }

        // Hub static routes
        const hubFiles = {
            '/hub': 'index.html',
            '/hub/': 'index.html',
            '/hub/index.html': 'index.html',
            '/hub/hub.css': 'hub.css',
            '/hub/hub.js': 'hub.js',
            '/hub/logo.png': 'logo.png',
            '/favicon.ico': 'logo.png'
        };
        if (hubFiles[pathname]) {
            const fp = path.join(HUB_DIR, hubFiles[pathname]);
            if (fs.existsSync(fp)) {
                res.writeHead(200, { 'Content-Type': getMime(fp), 'Cache-Control': 'no-cache' });
                res.end(fs.readFileSync(fp));
                return;
            }
        }

        if (pathname === '/api/hub/status') {
            res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-cache' });
            res.end(JSON.stringify({
                hubName: HUB_NAME,
                hubVersion: HUB_VERSION,
                port: settings.port,
                foundryConnected: Boolean(foundrySocket && !foundrySocket.destroyed),
                playersCount: playerSockets.size,
                installedModulesCount: installedModules.size,
                urls: getSortedLocalUrls(settings.port)
            }));
            return;
        }
        if (pathname === '/api/hub/catalog') {
            res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-cache' });
            res.end(JSON.stringify(buildCatalogResponse()));
            return;
        }
        if (pathname === '/api/hub/logs') {
            res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-cache' });
            res.end(JSON.stringify({ logs }));
            return;
        }
        if (pathname === '/api/hub/settings') {
            res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-cache' });
            res.end(JSON.stringify({ port: settings.port, openOnStart: settings.openOnStart, supportsAutostart: false, autostart: false }));
            return;
        }
        if (pathname === '/health') {
            res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' });
            res.end(JSON.stringify({ ok: true, hubVersion: HUB_VERSION, port: settings.port, foundry: Boolean(foundrySocket), players: playerSockets.size }));
            return;
        }

        if (pathname === '/foundry-asset') {
            const safe = buildSafeFoundryPath(u.searchParams.get('path'));
            if (!safe) { res.writeHead(400); res.end('Bad path'); return; }
            const base = foundryOrigin || 'http://127.0.0.1:30000';
            try {
                const prox = await fetchUrl(base + safe, 8000);
                res.writeHead(prox.statusCode || 200, { 'Content-Type': prox.headers['content-type'] || getMime(safe), 'Cache-Control': 'public, max-age=300' });
                res.end(prox.body);
            } catch (_) {
                res.writeHead(502); res.end('Asset unavailable');
            }
            return;
        }

        // Generic multi-companion proxy: /c/<moduleId>/... -> Foundry /modules/<moduleId>/companion/...
        if (pathname.startsWith('/c/')) {
            const rest = pathname.slice(3);
            const slash = rest.indexOf('/');
            const modId = slash >= 0 ? rest.slice(0, slash) : rest;
            const subRest = slash >= 0 ? rest.slice(slash + 1) : '';
            if (modId && !modId.includes('.') && !modId.includes(':')) {
                const modIsHtml = !subRest || subRest.endsWith('/') || subRest.toLowerCase().endsWith('.html');
                const targetSub = (!subRest || subRest.endsWith('/')) ? `${subRest}index.html` : subRest;
                if (foundryOrigin) {
                    const safeMod = buildSafeFoundryPath(`/modules/${modId}/companion/${targetSub}`);
                    if (safeMod) {
                        try {
                            const prox = await fetchUrl(foundryOrigin + safeMod, 8000);
                            if (prox.statusCode >= 200 && prox.statusCode < 400) {
                                const expectedMime = getMime(targetSub);
                                const ct = expectedMime !== 'application/octet-stream' ? expectedMime : (prox.headers['content-type'] || 'application/octet-stream');
                                res.writeHead(200, { 'Content-Type': ct, 'Cache-Control': 'no-cache' });
                                res.end(prox.body);
                                return;
                            }
                        } catch (_) {}
                    }
                }
                if (modIsHtml) {
                    res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-cache' });
                    res.end(waitingHtml());
                    return;
                }
            }
        }

        // Companion pages proxied live from Foundry VTT
        const isHtml = pathname === '/' || pathname === '/index.html' || pathname === '/mindmap' || pathname === '/mindmap/';
        const sub = (pathname === '/' || pathname === '/index.html')
            ? 'index.html'
            : (pathname === '/mindmap' || pathname === '/mindmap/')
                ? 'mindmap.html'
                : pathname.replace(/^\/+/, '');

        if (foundryOrigin) {
            const safe = buildSafeFoundryPath(COMPANION_PREFIX + sub);
            if (safe) {
                try {
                    const prox = await fetchUrl(foundryOrigin + safe, 8000);
                    if (prox.statusCode >= 200 && prox.statusCode < 400) {
                        const expectedMime = getMime(sub);
                        const ct = expectedMime !== 'application/octet-stream' ? expectedMime : (prox.headers['content-type'] || 'application/octet-stream');
                        res.writeHead(200, { 'Content-Type': ct, 'Cache-Control': 'no-cache' });
                        res.end(prox.body);
                        return;
                    }
                } catch (_) {}
            }
        }

        if (isHtml) {
            res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-cache' });
            res.end(waitingHtml());
            return;
        }

        res.writeHead(404); res.end('Not Found');
    });

    srv.on('upgrade', (req, socket) => {
        const u = new URL(req.url, `http://localhost:${settings.port}`);
        if (u.pathname !== '/dh-companion') { socket.destroy(); return; }
        const key = req.headers['sec-websocket-key'];
        if (!key) { socket.destroy(); return; }
        const accept = crypto.createHash('sha1').update(key + WS_GUID).digest('base64');
        socket.write(`HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ${accept}\r\n\r\n`);

        const isFoundry = u.searchParams.get('role') === 'foundry';
        if (isFoundry) {
            foundrySocket = socket;
            appendLog('[Foundry] GM module connected');
            sendWs(socket, JSON.stringify({
                type: 'server_info',
                hubName: HUB_NAME,
                hubVersion: HUB_VERSION,
                port: settings.port,
                urls: getSortedLocalUrls(settings.port)
            }));
            attachWsReader(socket, (raw) => {
                if (processFoundryMessage(raw)) {
                    for (const p of playerSockets) sendWs(p, raw);
                }
            }, () => {
                if (foundrySocket === socket) foundrySocket = null;
                appendLog('[Foundry] GM module disconnected');
            });
        } else {
            playerSockets.add(socket);
            appendLog(`[Player] Connected (total: ${playerSockets.size})`);
            sendWs(socket, JSON.stringify(cachedState));
            if (cachedMindmapRaw) sendWs(socket, cachedMindmapRaw);
            attachWsReader(socket, (raw) => {
                if (foundrySocket) sendWs(foundrySocket, raw);
            }, () => {
                playerSockets.delete(socket);
                appendLog(`[Player] Disconnected (left: ${playerSockets.size})`);
            });
        }
    });

    return srv;
}

function openBrowserUrl(url) {
    const plat = process.platform;
    try {
        if (plat === 'darwin') spawn('open', [url], { detached: true, stdio: 'ignore' }).unref();
        else if (plat === 'win32') spawn('cmd', ['/c', 'start', '', url], { detached: true, stdio: 'ignore' }).unref();
        else spawn('xdg-open', [url], { detached: true, stdio: 'ignore' }).unref();
    } catch (_) {}
}

function startHttpServer(openHub) {
    server = createServerInstance();
    server.listen(settings.port, '0.0.0.0', () => {
        const urls = getSortedLocalUrls(settings.port);
        appendLog(`${HUB_NAME} v${HUB_VERSION} listening on port ${settings.port}`);
        appendLog(`Hub Dashboard: http://localhost:${settings.port}/hub`);
        appendLog(`Phone URL:     ${urls[0]}`);
        if (openHub && settings.openOnStart) openBrowserUrl(`http://localhost:${settings.port}/hub`);
    });
}

function restartHttpServer() {
    if (server) {
        try { server.close(); } catch (_) {}
        server = null;
    }
    startHttpServer(false);
}

loadInitialCatalog();
startHttpServer(true);
refreshCatalogRemote();
