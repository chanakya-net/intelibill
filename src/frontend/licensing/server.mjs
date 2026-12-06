// Runtime server for the admin web image. Node built-ins only, so the image
// ships no node_modules.
//
// It serves the ADMIN production build (client-side routes answer with the
// shell) and forwards exactly one reserved path segment, /api/admin and its
// descendants, to the licensing API named by API_ORIGIN. Nothing else under
// /api or /hubs is forwarded: the admin origin must never become a route to the
// merchant API, and a merchant session in the same browser confers nothing here.
//
//   PORT        listening port (default 4000)
//   API_ORIGIN           licensing API origin, e.g. http://licensing-api:8080
//   ADMIN_PUBLIC_ORIGIN  public console HTTPS origin when the private ingress routes by Host
import { createReadStream } from 'node:fs';
import { stat } from 'node:fs/promises';
import http from 'node:http';
import https from 'node:https';
import { extname, join, resolve, sep } from 'node:path';
import { fileURLToPath, urlToHttpOptions } from 'node:url';

const CONTENT_TYPES = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.ico': 'image/x-icon',
  '.woff': 'font/woff',
  '.woff2': 'font/woff2',
  '.ttf': 'font/ttf',
  '.txt': 'text/plain; charset=utf-8',
};
const SECURITY_HEADERS = {
  'X-Content-Type-Options': 'nosniff',
  'X-Frame-Options': 'DENY',
  'Referrer-Policy': 'no-referrer',
};
const HOP_BY_HOP = new Set([
  'connection', 'keep-alive', 'proxy-authenticate', 'proxy-authorization',
  'te', 'trailer', 'transfer-encoding', 'upgrade', 'host',
]);
const PROXY_TIMEOUT_MS = 15_000;
const ADMIN_API = /^\/api\/admin(\/|$)/;
const RESERVED = /^\/(api|hubs)(\/|$)/;

export function parseApiOrigin(value, setting = 'API_ORIGIN') {
  let url;
  try {
    url = new URL(value ?? '');
  } catch {
    throw new Error(`${setting} must be an absolute http(s) origin.`);
  }
  const bare = url.pathname === '/' && !url.search && !url.hash && !url.username && !url.password;
  if (!['http:', 'https:'].includes(url.protocol) || !bare || String(value).replace(/\/$/, '') !== url.origin) {
    throw new Error(`${setting} must be a bare http(s) origin without credentials, path or query.`);
  }
  return url;
}

function plain(response, status, cacheControl = 'no-store') {
  response.writeHead(status, { ...SECURITY_HEADERS, 'Content-Type': 'text/plain; charset=utf-8', 'Cache-Control': cacheControl });
  response.end(http.STATUS_CODES[status]);
}

// Decodes and confines a request path to the web root; null when it escapes,
// is malformed, or names a dot-segment.
function confine(root, pathname) {
  let decoded;
  try {
    decoded = decodeURIComponent(pathname);
  } catch {
    return null;
  }
  if (decoded.includes('\0') || decoded.split(/[/\\]/).some((part) => part === '..')) {
    return null;
  }
  const file = resolve(root, `.${decoded}`);
  if (file === root) return root;
  if (!file.startsWith(root + sep)) return null;
  return file;
}

async function isFile(path) {
  try {
    return (await stat(path)).isFile();
  } catch {
    return false;
  }
}

async function serveStatic(root, request, response, pathname) {
  if (request.method !== 'GET' && request.method !== 'HEAD') {
    response.setHeader('Allow', 'GET, HEAD');
    plain(response, 405);
    return;
  }
  const file = confine(root, pathname === '/' ? '/index.html' : pathname);
  if (file === null) {
    plain(response, 404);
    return;
  }
  let target = file;
  if (!(await isFile(file))) {
    // Client-side routes have no extension; a missing asset is a real 404.
    if (extname(pathname)) {
      plain(response, 404);
      return;
    }
    target = join(root, 'index.html');
  }
  const html = target.endsWith('.html');
  response.writeHead(200, {
    ...SECURITY_HEADERS,
    'Content-Type': CONTENT_TYPES[extname(target)] ?? 'application/octet-stream',
    'Cache-Control': html ? 'no-cache' : 'public, max-age=3600',
  });
  if (request.method === 'HEAD') {
    response.end();
    return;
  }
  createReadStream(target).pipe(response);
}

function forward(upstreamOrigin, targetPath, request, response, host) {
  const headers = Object.fromEntries(
    Object.entries(request.headers).filter(([name]) => !HOP_BY_HOP.has(name.toLowerCase())),
  );
  if (host) headers.host = host;
  headers['x-forwarded-proto'] = 'http';
  headers['x-forwarded-for'] = request.socket.remoteAddress ?? '';
  const client = upstreamOrigin.protocol === 'https:' ? https : http;
  // Scheme, host and port come only from the configured origin; the request supplies just the checked path.
  const upstream = client.request(
    { ...urlToHttpOptions(upstreamOrigin), path: targetPath, method: request.method, headers, timeout: PROXY_TIMEOUT_MS },
    (answer) => {
      const forwarded = Object.fromEntries(
        Object.entries(answer.headers).filter(([name]) => !HOP_BY_HOP.has(name) && name !== 'cache-control'),
      );
      response.writeHead(answer.statusCode ?? 502, { ...forwarded, ...SECURITY_HEADERS, 'Cache-Control': 'no-store' });
      answer.pipe(response);
    },
  );
  const failed = () => {
    if (!response.headersSent) {
      plain(response, 502);
    } else {
      response.destroy();
    }
  };
  upstream.on('timeout', () => upstream.destroy(new Error('timeout')));
  upstream.on('error', failed);
  request.pipe(upstream);
}

// The path and query to forward to the API, or null when the request is not an admin API call.
function adminTargetPath(rawPath, requestUrl, apiOrigin) {
  if (!ADMIN_API.test(rawPath) || /\\|%2e|%2f|%5c/i.test(rawPath)) return null;
  if (rawPath.split('/').some((part) => part === '.' || part === '..')) return null;
  const target = new URL(requestUrl, apiOrigin);
  return target.origin === apiOrigin.origin && ADMIN_API.test(target.pathname) ? `${target.pathname}${target.search}` : null;
}

export function createAdminServer({ root, apiOrigin, publicOrigin }) {
  const webRoot = resolve(root);
  const upstream = parseApiOrigin(typeof apiOrigin === 'string' ? apiOrigin : apiOrigin?.origin);
  const consoleOrigin = publicOrigin === undefined ? null : parseApiOrigin(publicOrigin, 'ADMIN_PUBLIC_ORIGIN');
  if (consoleOrigin && consoleOrigin.protocol !== 'https:') {
    throw new Error('ADMIN_PUBLIC_ORIGIN must use HTTPS.');
  }
  const acceptsHost = request => !consoleOrigin || request.headers.host?.toLowerCase() === consoleOrigin.host;
  const upstreamHost = request => consoleOrigin ? upstream.host : request.headers.host;
  const server = http.createServer((request, response) => {
    const rawPath = (request.url ?? '/').split('?')[0];
    if (!rawPath.startsWith('/')) {
      plain(response, 400);
      return;
    }
    if (RESERVED.test(rawPath)) {
      const targetPath = adminTargetPath(rawPath, request.url, upstream);
      if (targetPath && acceptsHost(request)) {
        forward(upstream, targetPath, request, response, upstreamHost(request));
      } else {
        plain(response, 404);
      }
      return;
    }
    serveStatic(webRoot, request, response, rawPath).catch(() => {
      if (!response.headersSent) plain(response, 500);
    });
  });
  server.on('upgrade', (request, socket, head) => {
    if (!acceptsHost(request)) {
      socket.end('HTTP/1.1 404 Not Found\r\nConnection: close\r\n\r\n');
      return;
    }
    forwardLiveSocket(upstream, request, socket, head, upstreamHost(request));
  });
  return server;
}

const LIVE_PATHS = new Set(['/api/admin/live/registered-shops', '/api/admin/live/finance']);

function forwardLiveSocket(upstream, request, socket, head, host) {
  if (!LIVE_PATHS.has(request.url) || request.method !== 'GET' || request.headers.upgrade?.toLowerCase() !== 'websocket') {
    socket.end('HTTP/1.1 404 Not Found\r\nConnection: close\r\n\r\n');
    return;
  }
  const target = new URL(request.url, upstream);
  const client = upstream.protocol === 'https:' ? https : http;
  const headers = { upgrade: 'websocket', connection: 'Upgrade' };
  if (host) headers.host = host;
  for (const name of ['cookie', 'origin', 'sec-websocket-key', 'sec-websocket-version', 'sec-websocket-protocol', 'sec-websocket-extensions']) {
    if (request.headers[name]) headers[name] = request.headers[name];
  }
  const outgoing = client.request(target, { headers, timeout: PROXY_TIMEOUT_MS });
  socket.on('error', () => outgoing.destroy());
  socket.on('close', () => outgoing.destroy());
  outgoing.on('timeout', () => outgoing.destroy());
  outgoing.on('error', () => socket.destroy());
  outgoing.on('response', response => {
    response.resume();
    socket.end(`HTTP/1.1 ${response.statusCode} Rejected\r\nConnection: close\r\nCache-Control: no-store\r\n\r\n`);
  });
  outgoing.on('upgrade', (answer, peer, upstreamHead) => {
    peer.setTimeout(0);
    peer.on('error', () => socket.destroy());
    peer.on('close', () => socket.destroy());
    socket.on('close', () => peer.destroy());
    const response = ['HTTP/1.1 101 Switching Protocols'];
    for (let i = 0; i < answer.rawHeaders.length; i += 2)
      response.push(answer.rawHeaders[i] + ': ' + answer.rawHeaders[i + 1]);
    socket.write(response.join('\r\n') + '\r\n\r\n');
    if (head.length) peer.write(head);
    if (upstreamHead.length) socket.write(upstreamHead);
    socket.pipe(peer).pipe(socket);
  });
  outgoing.end();
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const port = Number.parseInt(process.env.PORT ?? '4000', 10);
  const root = process.env.ADMIN_WEB_ROOT ?? join(fileURLToPath(new URL('.', import.meta.url)), 'browser');
  const server = createAdminServer({ root, apiOrigin: process.env.API_ORIGIN, publicOrigin: process.env.ADMIN_PUBLIC_ORIGIN });
  server.listen(port, () => console.log(`Admin web listening on ${port}`));
  const stop = () => server.close(() => process.exit(0));
  process.on('SIGTERM', stop);
  process.on('SIGINT', stop);
}
