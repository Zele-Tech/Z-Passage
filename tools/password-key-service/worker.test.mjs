// SPDX-License-Identifier: GPL-2.0-or-later
import assert from "node:assert/strict";
import test from "node:test";
import { keyService } from "./worker.mjs";

test("only a verified Google identity can retrieve its stable, private account key", async () => {
  const algorithm = { name: "RSASSA-PKCS1-v1_5", hash: "SHA-256", modulusLength: 2048,
    publicExponent: Uint8Array.of(1, 0, 1) };
  const signing = await crypto.subtle.generateKey(algorithm, true, ["sign", "verify"]);
  const jwk = await crypto.subtle.exportKey("jwk", signing.publicKey);
  const env = {
    GOOGLE_DESKTOP_CLIENT_ID: "mock-z-passage.apps.googleusercontent.com",
    Z_PASSAGE_PASSWORD_ROOT_V1: Buffer.from(crypto.getRandomValues(new Uint8Array(32))).toString("base64url")
  };
  const service = keyService(async kid => kid === "fixture" ? jwk : null);
  const encode = obj => Buffer.from(JSON.stringify(obj)).toString("base64url");
  const now = Math.floor(Date.now() / 1000);
  async function token(overrides = {}) {
    const claim = { sub: "101", aud: env.GOOGLE_DESKTOP_CLIENT_ID, iss: "https://accounts.google.com",
      iat: now - 1, exp: now + 60, ...overrides };
    const message = encode({ alg: "RS256", kid: "fixture" }) + "." + encode(claim);
    const signature = await crypto.subtle.sign(algorithm, signing.privateKey, Buffer.from(message));
    return message + "." + Buffer.from(signature).toString("base64url");
  }
  const request = value => new Request("https://keys.example.test/v1/key", { method: "POST",
    headers: value ? { Authorization: "Bearer " + value } : {} });
  const fetch = (value, settings = env) => service.fetch(request(value), settings);
  const valid = await token();
  const [header,, signature] = valid.split(".");
  const [none, badAud, expired, badIssuer, forged, missingRoot] = await Promise.all([
    fetch(), fetch(await token({ aud: "foreign" })), fetch(await token({ exp: now - 1 })),
    fetch(await token({ iss: "https://example.test" })),
    fetch(header + "." + encode({ sub: "102", aud: env.GOOGLE_DESKTOP_CLIENT_ID, iss: "accounts.google.com",
      iat: now - 1, exp: now + 60 }) + "." + signature), fetch(valid, {})
  ]);
  for (const denied of [none, badAud, expired, badIssuer, forged]) assert.equal(denied.status, 401);
  assert.equal(missingRoot.status, 503);
  const result = await fetch(valid);
  assert.equal(result.status, 200);
  assert.match(result.headers.get("Cache-Control"), /no-store/);
  const key = Buffer.from(await result.arrayBuffer());
  assert.equal(key.length, 32);
  assert.deepEqual(key, Buffer.from(await (await fetch(await token({ iat: now - 2 }))).arrayBuffer()));
  assert.notDeepEqual(key, Buffer.from(await (await fetch(await token({ sub: "102" }))).arrayBuffer()));
});

// Exercise the real default Google key fetch path without network access.
test('manual redirects fail closed before processing Google keys', async () => {
  const original = globalThis.fetch;
  const encode = obj => Buffer.from(JSON.stringify(obj)).toString('base64url');
  const now = Math.floor(Date.now()/1000);
  const env = {GOOGLE_DESKTOP_CLIENT_ID:'fixture.apps.googleusercontent.com', Z_PASSAGE_PASSWORD_ROOT_V1:Buffer.alloc(32,1).toString('base64url')};
  const token=encode({alg:'RS256',kid:'redirect-fixture'})+'.'+encode({sub:'1',aud:env.GOOGLE_DESKTOP_CLIENT_ID,iss:'accounts.google.com',iat:now-1,exp:now+60})+'.'+Buffer.alloc(256,1).toString('base64url');
  let calls=0;
  try {
    for (const status of [301,302,303,307,308]) {
      globalThis.fetch=async (url,options) => {
        calls++;
        assert.equal(url,'https://www.googleapis.com/oauth2/v3/certs');
        assert.equal(options.redirect,'manual');
        return new Response(null,{status,headers:{Location:'https://example.invalid/never-follow'}});
      };
      const response=await keyService().fetch(new Request('https://keys.example.test/v1/key',{method:'POST',headers:{Authorization:'Bearer '+token}}),env);
      assert.equal(response.status,503);
    }
    assert.equal(calls,5);
  } finally {globalThis.fetch=original;}
});
