/**
 * Last Page By: static site, Stripe checkout and download delivery.
 *
 *   POST /api/create-checkout  -> Stripe Checkout Session
 *   POST /api/webhook          -> verify signature, email the download links (Resend)
 *   GET  /api/session-link     -> verify a paid session, return download links
 *   GET  /api/download?token=  -> check the 48 hour token, stream the file
 *   GET  /api/healthz
 *
 * All configuration comes from the environment: see .env.sample. No database.
 */

import http from 'node:http';
import crypto from 'node:crypto';
import fs from 'node:fs';
import fsp from 'node:fs/promises';
import path from 'node:path';
import { pipeline } from 'node:stream';
import Stripe from 'stripe';

const REQUIRED = [
  'STRIPE_SECRET_KEY', 'STRIPE_WEBHOOK_SECRET', 'PRICE_ID', 'RESEND_API_KEY', 'FROM_EMAIL', 'SUPPORT_EMAIL',
  'DOWNLOAD_HMAC_SECRET', 'ANDROID_PATH', 'WINDOWS_PATH',
];
const missing = REQUIRED.filter((name) => !process.env[name]);
if (missing.length) {
  // Better not to start than to take money and fail to deliver.
  console.error(`Missing settings: ${missing.join(', ')}`);
  process.exit(1);
}

const {
  STRIPE_SECRET_KEY, STRIPE_WEBHOOK_SECRET, PRICE_ID, RESEND_API_KEY, FROM_EMAIL, SUPPORT_EMAIL,
  DOWNLOAD_HMAC_SECRET, ANDROID_PATH, WINDOWS_PATH,
  PUBLIC_BASE_URL = 'https://lastpageby.com',
  SITE_DIR = '/data/site',
  STRIPE_CONSENT_TOS = 'true',
  PORT = '8080',
} = process.env;

const PRODUCT = 'lastpageby';
const DOWNLOADS = {
  android: { file: ANDROID_PATH, type: 'application/vnd.android.package-archive' },
  windows: { file: WINDOWS_PATH, type: 'application/zip' },
};

const stripe = new Stripe(STRIPE_SECRET_KEY, { apiVersion: '2024-06-20' });
const ORIGIN = PUBLIC_BASE_URL.replace(/\/$/, '');
const SITE_ROOT = path.resolve(SITE_DIR);
const TOKEN_TTL_SECONDS = 48 * 60 * 60;

// --- HTTP helpers ---

function send(res, status, body, headers = {}) {
  res.writeHead(status, { 'Cache-Control': 'no-store', ...headers });
  res.end(body);
}
function json(res, status, obj) {
  send(res, status, JSON.stringify(obj), { 'Content-Type': 'application/json' });
}
function readBody(req, limitBytes = 1_000_000) {
  return new Promise((resolve, reject) => {
    const chunks = [];
    let size = 0;
    req.on('data', (c) => {
      size += c.length;
      if (size > limitBytes) { reject(new Error('body too large')); req.destroy(); return; }
      chunks.push(c);
    });
    req.on('end', () => resolve(Buffer.concat(chunks)));
    req.on('error', reject);
  });
}
function streamFile(file, res) {
  pipeline(fs.createReadStream(file), res, (err) => {
    if (err && err.code !== 'ERR_STREAM_PREMATURE_CLOSE') console.error('stream:', err.message);
  });
}

// --- Rate limit, in memory, per client IP ---

const hits = new Map();
// Only the reverse proxy can reach this port. The last X-Forwarded-For entry is the one it added.
function rateLimited(req, route) {
  const forwarded = String(req.headers['x-forwarded-for'] || '').split(',').pop().trim();
  const key = `${route}|${forwarded || req.socket.remoteAddress}`;
  const now = Date.now();
  const entry = hits.get(key);
  if (!entry || now >= entry.resetAt) {
    hits.set(key, { count: 1, resetAt: now + 60_000 });
    return false;
  }
  entry.count += 1;
  return entry.count > 10;
}
setInterval(() => {
  const now = Date.now();
  for (const [key, entry] of hits) if (now >= entry.resetAt) hits.delete(key);
}, 60_000).unref();

// --- Signed download tokens ---

const hmacHex = (message) => crypto.createHmac('sha256', DOWNLOAD_HMAC_SECRET).update(message).digest('hex');

function downloadLinks() {
  const exp = Math.floor(Date.now() / 1000) + TOKEN_TTL_SECONDS;
  return Object.fromEntries(Object.keys(DOWNLOADS).map((platform) => {
    const payload = Buffer.from(JSON.stringify({ product: PRODUCT, platform, exp })).toString('base64url');
    return [platform, `${ORIGIN}/api/download?token=${payload}.${hmacHex(payload)}`];
  }));
}

function readToken(token) {
  const [payload, mac, extra] = token.split('.');
  if (!payload || !mac || extra !== undefined) throw new Error('malformed');
  const expected = Buffer.from(hmacHex(payload));
  const actual = Buffer.from(mac);
  if (actual.length !== expected.length || !crypto.timingSafeEqual(actual, expected)) throw new Error('bad signature');
  const data = JSON.parse(Buffer.from(payload, 'base64url').toString());
  if (data.product !== PRODUCT || !Object.hasOwn(DOWNLOADS, data.platform)) throw new Error('wrong product');
  if (!data.exp || Date.now() / 1000 > data.exp) throw new Error('expired');
  return data;
}

// --- Email ---

async function sendDownloadEmail(to) {
  const links = downloadLinks();
  const button = (href, label) =>
    `<p><a href="${href}" style="display:inline-block;background:#24504A;color:#fff;text-decoration:none;padding:12px 24px;border-radius:8px">${label}</a></p>`;
  const html = `<!DOCTYPE html><html><body style="font-family:Arial,sans-serif;background:#F6F3EC;color:#1F2423;padding:24px">
<div style="max-width:520px;margin:0 auto;background:#fff;border-radius:12px;padding:32px">
<h1 style="color:#24504A;font-size:22px">Thank you for buying Last Page By</h1>
<p>One payment of &pound;3.99. Both versions are yours.</p>
${button(links.android, 'Download for Android')}
${button(links.windows, 'Download for Windows')}
<p><strong>Android:</strong> open the downloaded file and allow your browser to install apps when asked.</p>
<p><strong>Windows:</strong> unzip the folder and run LastPageBy.App.exe. If Windows warns about an unrecognised app, choose More info, then Run anyway.</p>
<p>These links last 48 hours. Reply to this email for new ones, or if anything goes wrong.</p>
<p><a href="${ORIGIN}/refund">Refunds and cancellation</a></p>
</div></body></html>`;

  const r = await fetch('https://api.resend.com/emails', {
    method: 'POST',
    headers: { Authorization: `Bearer ${RESEND_API_KEY}`, 'Content-Type': 'application/json' },
    body: JSON.stringify({ from: FROM_EMAIL, to: [to], reply_to: SUPPORT_EMAIL, subject: 'Your Last Page By downloads', html }),
  });
  if (!r.ok) throw new Error(`Resend ${r.status}: ${await r.text()}`);
}

// --- API ---

// The Stripe account may sell other things, so only sessions this site created count.
const isOurs = (session) => session.metadata?.product === PRODUCT;

async function handleCreateCheckout(res) {
  try {
    const params = {
      mode: 'payment',
      line_items: [{ price: PRICE_ID, quantity: 1 }],
      metadata: { product: PRODUCT },
      success_url: `${ORIGIN}/?success=true&session_id={CHECKOUT_SESSION_ID}`,
      cancel_url: `${ORIGIN}/#buy`,
    };
    if (STRIPE_CONSENT_TOS === 'true') {
      params.consent_collection = { terms_of_service: 'required' };
      params.custom_text = {
        terms_of_service_acceptance: {
          message: 'I agree to the Last Page By Terms and Refund Policy, and I consent to my download being made available immediately, which ends my 14-day right to cancel.',
        },
      };
    }
    const session = await stripe.checkout.sessions.create(params);
    json(res, 200, { url: session.url });
  } catch (err) {
    console.error('create-checkout:', err.message);
    json(res, 500, { error: 'Payment setup failed.' });
  }
}

async function handleWebhook(req, res) {
  let event;
  try {
    event = stripe.webhooks.constructEvent(await readBody(req), req.headers['stripe-signature'], STRIPE_WEBHOOK_SECRET);
  } catch (err) {
    console.error('webhook verify:', err.message);
    return send(res, 400, 'Bad signature');
  }
  const session = event.data.object;
  const paid =
    (event.type === 'checkout.session.completed' && session.payment_status === 'paid') ||
    event.type === 'checkout.session.async_payment_succeeded';
  if (!paid || !isOurs(session)) return json(res, 200, { received: true });

  // Stripe ids only in the log, never the buyer's address.
  const ref = `event=${event.id} session=${session.id}`;
  const email = session.customer_details?.email;
  if (!email) {
    console.error(`delivery SKIPPED, no email on session: ${ref}`);
    return json(res, 200, { received: true });
  }
  try {
    await sendDownloadEmail(email);
    console.log(`delivery sent: ${ref}`);
  } catch (err) {
    console.error(`delivery FAILED: ${ref} reason=${err.message}`);
    return json(res, 500, { error: 'delivery failed' }); // Stripe retries anything but 2xx
  }
  json(res, 200, { received: true });
}

async function handleSessionLink(res, url) {
  const id = url.searchParams.get('session_id');
  if (!id || !/^cs_[A-Za-z0-9_]+$/.test(id)) return json(res, 400, { error: 'bad session_id' });
  try {
    const session = await stripe.checkout.sessions.retrieve(id);
    if (session.payment_status !== 'paid' || !isOurs(session)) return json(res, 409, { error: 'not paid' });
    json(res, 200, downloadLinks());
  } catch (err) {
    console.error('session-link:', err.message);
    json(res, 502, { error: 'could not verify payment' });
  }
}

async function handleDownload(res, url) {
  let download;
  try {
    download = DOWNLOADS[readToken(url.searchParams.get('token') ?? '').platform];
  } catch {
    return send(res, 403, 'This download link is invalid or has expired.', { 'Content-Type': 'text/plain' });
  }
  let stat;
  try {
    stat = await fsp.stat(download.file);
  } catch {
    console.error('file missing:', download.file);
    return send(res, 500, 'Download temporarily unavailable. Please contact support.', { 'Content-Type': 'text/plain' });
  }
  res.writeHead(200, {
    'Content-Type': download.type,
    'Content-Length': stat.size,
    'Content-Disposition': `attachment; filename="${path.basename(download.file)}"`,
    'Cache-Control': 'no-store',
    'X-Content-Type-Options': 'nosniff',
  });
  streamFile(download.file, res);
}

// --- Static site ---

const MIME = {
  '.html': 'text/html; charset=utf-8', '.css': 'text/css; charset=utf-8', '.js': 'text/javascript; charset=utf-8',
  '.svg': 'image/svg+xml', '.png': 'image/png', '.xml': 'application/xml; charset=utf-8', '.txt': 'text/plain; charset=utf-8',
};
const SECURITY_HEADERS = {
  'Strict-Transport-Security': 'max-age=31536000; includeSubDomains',
  'X-Frame-Options': 'DENY',
  'X-Content-Type-Options': 'nosniff',
  'Referrer-Policy': 'strict-origin-when-cross-origin',
  'Permissions-Policy': 'camera=(), microphone=(), geolocation=()',
  'Content-Security-Policy':
    "default-src 'self'; script-src 'self'; style-src 'self' https://fonts.googleapis.com; " +
    "font-src https://fonts.gstatic.com; img-src 'self' data:; connect-src 'self'; " +
    "frame-ancestors 'none'; base-uri 'self'; form-action 'self'",
  'Cross-Origin-Opener-Policy': 'same-origin',
};

/** Finds the file for a path, never leaving the site folder. "/privacy" serves privacy.html. */
async function resolveStaticFile(pathname) {
  let relative;
  try {
    relative = decodeURIComponent(pathname);
  } catch {
    return null;
  }
  if (relative.includes('\0')) return null;
  if (relative.endsWith('/')) relative += 'index.html';
  const absolute = path.resolve(SITE_ROOT, '.' + relative);
  if (!absolute.startsWith(SITE_ROOT + path.sep)) return null;

  for (const file of path.extname(absolute) ? [absolute] : [absolute + '.html', path.join(absolute, 'index.html')]) {
    try {
      const stat = await fsp.stat(file);
      if (stat.isFile()) return { file, size: stat.size };
    } catch { /* try the next one */ }
  }
  return null;
}

async function handleStatic(res, pathname) {
  const found = await resolveStaticFile(pathname);
  const hit = found ?? await resolveStaticFile('/404.html');
  if (!hit) return send(res, 404, 'Not found', { ...SECURITY_HEADERS, 'Content-Type': 'text/plain' });

  const ext = path.extname(hit.file).toLowerCase();
  res.writeHead(found ? 200 : 404, {
    ...SECURITY_HEADERS,
    'Content-Type': MIME[ext] || 'application/octet-stream',
    'Content-Length': hit.size,
    'Cache-Control': 'no-cache',
  });
  streamFile(hit.file, res);
}

// --- Router ---

const server = http.createServer(async (req, res) => {
  try {
    let url;
    try {
      url = new URL(req.url, ORIGIN);
    } catch {
      return send(res, 400, 'Bad request');
    }
    const { pathname } = url;
    if ((pathname === '/api/create-checkout' || pathname === '/api/session-link') && rateLimited(req, pathname)) {
      return json(res, 429, { error: 'Too many requests. Please wait a minute.' });
    }
    if (pathname === '/api/healthz') return json(res, 200, { ok: true });
    if (pathname === '/api/create-checkout' && req.method === 'POST') return await handleCreateCheckout(res);
    if (pathname === '/api/webhook' && req.method === 'POST') return await handleWebhook(req, res);
    if (pathname === '/api/session-link' && req.method === 'GET') return await handleSessionLink(res, url);
    if (pathname === '/api/download' && req.method === 'GET') return await handleDownload(res, url);
    if (pathname.startsWith('/api/')) return json(res, 404, { error: 'not found' });
    if (req.method === 'GET' || req.method === 'HEAD') return await handleStatic(res, pathname);
    return send(res, 405, 'Method not allowed');
  } catch (err) {
    console.error('unhandled:', err);
    if (!res.headersSent) send(res, 500, 'Internal error');
  }
});

server.listen(Number(PORT), () => console.log(`lastpageby on :${PORT}  site=${SITE_ROOT}`));
