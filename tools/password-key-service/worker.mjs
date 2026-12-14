// SPDX-License-Identifier: GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
const googleKeys = "https://www.googleapis.com/oauth2/v3/certs";
const googleIssuers = new Set(["https://accounts.google.com", "accounts.google.com"]);
const text = new TextEncoder();
const decoder = new TextDecoder("utf-8", { fatal: true });
let cache = { expires: 0, fetched: 0, keys: [] };

function decodeBase64Url(value) {
  if (typeof value !== "string" || !/^[A-Za-z0-9_-]+$/.test(value)) throw new TypeError("invalid encoding");
  const bytes = atob(value.replaceAll("-", "+").replaceAll("_", "/"));
  return Uint8Array.from(bytes, char => char.charCodeAt(0));
}

async function getGoogleKey(kid) {
  const now = Date.now();
  const known = cache.keys.find(key => key.kid === kid);
  if (known && now < cache.expires) return known;
  // Bound the upstream traffic from unknown key IDs during Google key rotation.
  if (now < cache.expires && now - cache.fetched < 30_000) return null;
  const response = await fetch(googleKeys, { redirect: "manual", signal: AbortSignal.timeout(5000) });
  if (!response.ok) throw new Error("issuer unavailable");
  const { keys } = await response.json();
  if (!Array.isArray(keys) || keys.length === 0 || keys.length > 32) throw new Error("issuer keys invalid");
  const maxAge = Number(/(?:^|,\s*)max-age=(\d+)/i.exec(response.headers.get("cache-control") ?? "")?.[1] ?? 60);
  cache = { fetched: now, expires: now + Math.min(3600, maxAge) * 1000,
    keys: keys.filter(key => key.kty === "RSA" && key.alg === "RS256" && key.use === "sig") };
  return cache.keys.find(key => key.kid === kid) ?? null;
}

export async function verifyIdentity(token, audience, getKey = getGoogleKey, now = Math.floor(Date.now() / 1000)) {
  if (typeof token !== "string" || token.length > 16_384) return null;
  const fields = token.split(".");
  if (fields.length !== 3) return null;
  let header, claims, signature;
  try {
    header = JSON.parse(decoder.decode(decodeBase64Url(fields[0])));
    claims = JSON.parse(decoder.decode(decodeBase64Url(fields[1])));
    signature = decodeBase64Url(fields[2]);
  } catch { return null; }
  if (header?.alg !== "RS256" || "crit" in header || typeof header.kid !== "string" ||
      !/^[a-zA-Z0-9_-]{1,128}$/.test(header.kid) || !googleIssuers.has(claims?.iss) ||
      claims.aud !== audience || (claims.azp !== undefined && claims.azp !== audience) ||
      typeof claims.sub !== "string" || !/^[A-Za-z0-9_-]{1,255}$/.test(claims.sub) ||
      !Number.isSafeInteger(claims.iat) || !Number.isSafeInteger(claims.exp) ||
      claims.iat > now + 60 || claims.exp <= now || claims.exp <= claims.iat ||
      claims.exp - claims.iat > 3660 ||
      (claims.nbf !== undefined && (!Number.isSafeInteger(claims.nbf) || claims.nbf > now))) return null;
  const jwk = await getKey(header.kid);
  if (!jwk) return null;
  const algorithm = { name: "RSASSA-PKCS1-v1_5", hash: "SHA-256" };
  const key = await crypto.subtle.importKey("jwk", jwk, algorithm, false, ["verify"]);
  const verified = await crypto.subtle.verify(algorithm, key, signature, text.encode(fields[0] + "." + fields[1]));
  return verified ? claims.sub : null;
}

export async function accountKey(root, audience, subject) {
  const key = await crypto.subtle.importKey("raw", root, { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
  return crypto.subtle.sign("HMAC", key, text.encode("Z-Passage.PasswordKey.v1\n" + audience + "\n" + subject));
}

function reply(status, bytes = null) {
  return new Response(bytes, { status, headers: {
    "Cache-Control": "private, no-store",
    "X-Content-Type-Options": "nosniff",
    "Content-Type": "application/octet-stream"
  } });
}

export function keyService(getKey) {
  return {
    async fetch(request, env) {
      const url = new URL(request.url);
      if (url.pathname !== "/v1/key" && url.pathname !== "/healthz") return reply(404);
      let root;
      try {
        if (typeof env.GOOGLE_DESKTOP_CLIENT_ID !== "string" ||
            !/^[a-zA-Z0-9_-]+\.apps\.googleusercontent\.com$/.test(env.GOOGLE_DESKTOP_CLIENT_ID))
          return reply(503);
        root = decodeBase64Url(env.Z_PASSAGE_PASSWORD_ROOT_V1);
        if (root.length !== 32) return reply(503);
        if (url.pathname === "/healthz") return reply(request.method === "GET" ? 204 : 405);
        if (request.method !== "POST") return reply(405);
        const auth = request.headers.get("Authorization");
        if (!auth?.startsWith("Bearer ")) return reply(401);
        const subject = await verifyIdentity(auth.slice(7), env.GOOGLE_DESKTOP_CLIENT_ID, getKey);
        if (subject === null) return reply(401);
        return reply(200, await accountKey(root, env.GOOGLE_DESKTOP_CLIENT_ID, subject));
      } catch { return reply(503); }
      finally { root?.fill(0); }
    }
  };
}

export default keyService();
