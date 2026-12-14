// Verify the signed stable release before changing any download link.
'use strict';
const releaseOrigin = 'https://z-passage.zele-tech.com/updates/';
const releaseRepo = 'https://github.com/Zele-Tech/Z-Passage';
const releaseKey = 'MIIBojANBgkqhkiG9w0BAQEFAAOCAY8AMIIBigKCAYEA0PoGt2k8Xqe4WLAWLfUMGItgNiWRpK/mmx5kVEO6F/ncr2DPvVGKOHdDy+zrsQLw9TWNPN8SjCxulX+teAl3SuLXu1uZd/Ce0T94SN08h1j7iHK0Q8SdAwXNWLgpRQmjXp4q40GJ7SQ5qD1B4M0iFHiGRbViAF8c/2lTUPCL2sYS5InNAFi6jgId9ukn7/xCN2FQ2oNVO2tb/ByjVF+Wv7MDRXs7vsEbnn9SBNGPji/M/WG07JDvgMaWjXRCkU/f6xsFzlvHdKPNDDsUOJrbARL5xg+o+t9oeC93xYjrGDKzP0meh9B1Np8HNgJUwlA72JjdzYG/2jf9hTam+qEnL6J5TMOPpOnhs5FRwNfHafRDeccTrc7fvJnu4TIRAliN/8+U++waUwfEjMw0fS1fzWdSjnGzmkxsqzz2wS4htOnMntl/T/EyI8O2I3XbUJf22XQZkFpXyQgJ0B7ZuIhx6yf1CsUU0RUo8s/KEJF7M8uJk2G63TMmrMXIJv7Swn49AgMBAAE=';
function releaseBytes(value) {
  if (typeof value !== 'string') throw Error('Invalid base64');
  return Uint8Array.from(atob(value), c => c.charCodeAt(0));
}
async function verifyRelease(bundle) {
  const manifest = releaseBytes(bundle.manifest), signature = releaseBytes(bundle.signature);
  if (!manifest.length || manifest.length > 262144 || !signature.length || signature.length > 1024) throw Error('Invalid size');
  const key = await crypto.subtle.importKey('spki', releaseBytes(releaseKey), {name:'RSA-PSS', hash:'SHA-256'}, false, ['verify']);
  if (!await crypto.subtle.verify({name:'RSA-PSS',saltLength:32}, key, signature, manifest)) throw Error('Invalid signature');
  const m = JSON.parse(new TextDecoder('utf-8',{fatal:true}).decode(manifest));
  if (m.schema !== 1 || m.product !== 'Z-Passage' || m.channel !== 'stable' || typeof m.version !== 'string' || !/^(0|[1-9][0-9]{0,3})(\.(0|[1-9][0-9]{0,3})){2}$/.test(m.version)) throw Error('Invalid release');
  const [major,minor,patch] = m.version.split('.').map(Number);
  if (major*100000000 + minor*10000 + patch < 100000015) throw Error('Older than bundled release');
  const display = `${major}.${String(minor).padStart(2,'0')}${patch ? '.'+patch : ''}`;
  const canonical = patch ? m.version : `${major}.${minor}`;
  if (!Array.isArray(m.assets) || m.assets.length !== 2) throw Error('Invalid assets');
  const assets = {};
  for (const a of m.assets) {
    if (!['ARM64','x64'].includes(a.architecture) || assets[a.architecture]) throw Error('Invalid architecture');
    const filename = `Z-Passage-V${canonical}-Setup-${a.architecture}.exe`;
    if (a.filename !== filename || a.url !== releaseOrigin+filename || !Number.isSafeInteger(a.size) || a.size < 1 || a.size > 536870912 || typeof a.sha256 !== 'string' || !/^[0-9a-fA-F]{64}$/.test(a.sha256)) throw Error('Invalid asset');
    assets[a.architecture] = a;
  }
  return {version:m.version,display,assets};
}
async function refreshRelease() {
  try {
    const res = await fetch('/updates/stable.bundle.json',{cache:'no-store',redirect:'error',signal:AbortSignal.timeout(10000)});
    if (!res.ok) throw Error('Release unavailable');
    const raw = await res.text(); if (raw.length > 393216) throw Error('Bundle too large');
    const {version,display,assets} = await verifyRelease(JSON.parse(raw));
    const each = (selector, callback) => document.querySelectorAll(selector).forEach(callback);
    each('[data-release-version]',e=>e.textContent='Z-Passage V'+display);
    each('[data-release-asset]',e=>e.href=assets[e.dataset.releaseAsset].url);
    each('[data-release-hash]',e=>e.textContent=assets[e.dataset.releaseHash].sha256);
    each('[data-release-github]',e=>e.href=`${releaseRepo}/releases/download/v${version}/Z-Passage-V${display}-Setup-${e.dataset.releaseGithub}.exe`);
    each('[data-release-source]',e=>e.href=`${releaseRepo}/releases/download/v${version}/Z-Passage-V${version}-${e.dataset.releaseSource}.zip`);
    each('[data-release-tag]',e=>e.href=`${releaseRepo}/releases/tag/v${version}`);
    each('[data-release-license]',e=>e.href=`${releaseRepo}/blob/v${version}/${e.dataset.releaseLicense}`);
  } catch { document.querySelectorAll('[data-release-status]').forEach(e=>e.hidden=false); }
}
if (typeof document !== 'undefined') refreshRelease();
