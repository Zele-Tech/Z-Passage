// SPDX-License-Identifier: GPL-2.0-or-later
// Z-Passage update route: integrate into the existing Worker, never replace its website.
const hostname = 'z-passage.zele-tech.com';
const installerName = /^Z-Passage-V(?:0|[1-9][0-9]{0,3})\.(?:0|[1-9][0-9]{0,3})(?:\.[1-9][0-9]{0,3})?-Setup-(?:ARM64|x64)\.exe$/;
const maxInstaller = 512 * 1024 * 1024;
const error = (status, headers = {}) => new Response(null, {status, headers: {'Cache-Control': 'no-store', ...headers}});

// Returns null for unrelated routes so the original home/privacy/terms Worker stays intact.
export async function serveZPassageUpdates(request, env) {
  const url = new URL(request.url);
  if (!url.pathname.startsWith('/updates/')) return null;
  if (url.protocol !== 'https:' || url.hostname !== hostname || url.port || url.search || url.username || url.password) return error(404);
  if (request.method !== 'GET' && request.method !== 'HEAD') return error(405, {'Allow': 'GET, HEAD'});
  const name = url.pathname.slice('/updates/'.length);
  const bundleName = 'stable.bundle.json';
  const meta = name === 'stable.json' || name === 'stable.sig' || name === bundleName;
  if (!meta && !installerName.test(name)) return error(404);
  if (!env?.ZPASSAGE_UPDATES) return error(503);
  try {
    const bucket = env.ZPASSAGE_UPDATES;
    // The bucket is private; only these explicitly allowed keys are exposed.
    if (meta) {
      const bundle = await bucket.get(bundleName);
      if (bundle) {
        if (!Number.isSafeInteger(bundle.size) || bundle.size < 1 || bundle.size > 384 * 1024) return error(503);
        const raw = await new Response(bundle.body).text();
        const pair = JSON.parse(raw);
        const manifest = Uint8Array.from(atob(pair.manifest), char => char.charCodeAt(0));
        const signature = Uint8Array.from(atob(pair.signature), char => char.charCodeAt(0));
        if (manifest.length < 1 || manifest.length > 256 * 1024 || signature.length < 1 || signature.length > 1024) return error(503);
        const payload = name === bundleName ? new TextEncoder().encode(raw) : name === 'stable.json' ? manifest : signature;
        return new Response(request.method === 'HEAD' ? null : payload, {headers: {
          'Content-Type': name === 'stable.sig' ? 'application/octet-stream' : 'application/json; charset=utf-8',
          'Content-Length': String(payload.byteLength), 'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff'
        }});
      }
      if (name === bundleName) return error(404);
    }
    const object = request.method === 'HEAD' ? await bucket.head(name) : await bucket.get(name);
    if (!object) return error(404);
    const limit = name === 'stable.json' ? 256 * 1024 : name === 'stable.sig' ? 1024 : maxInstaller;
    if (!Number.isSafeInteger(object.size) || object.size <= 0 || object.size > limit) return error(503);
    const headers = new Headers({
      'Content-Type': name === 'stable.json' ? 'application/json; charset=utf-8' : 'application/octet-stream',
      'Content-Length': String(object.size),
      'Cache-Control': meta ? 'no-store' : 'public, max-age=31536000, immutable, no-transform',
      'X-Content-Type-Options': 'nosniff',
      'Referrer-Policy': 'no-referrer',
    });
    if (!meta) headers.set('Content-Disposition', `attachment; filename="${name}"`);
    if (object.httpEtag) headers.set('ETag', object.httpEtag);
    // Stream the object without modifying bytes. No credentials or request data stored.
    return new Response(request.method === 'HEAD' ? null : object.body, {status:200, headers});
  } catch { return error(503); }
}
