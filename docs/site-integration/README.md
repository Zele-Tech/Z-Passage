# Cloudflare R2 update integration

`updates.mjs` is a module for the existing website Worker, not a replacement for that Worker. It serves `/updates/` routes and returns `null` for unrelated paths. Use a private R2 bucket named `z-passage-releases` (or explicitly pass a different configured bucket to PUBLISH.cmd). Bind it as `ZPASSAGE_UPDATES` in the website Worker. Do not expose bucket write access to clients.

In an ES-module Worker, import `serveZPassageUpdates` from `./updates.mjs` and call it at the beginning of `fetch`: `const update = await serveZPassageUpdates(request, env); if (update !== null) return update;`. Preserve all existing routes. Review the deployed Worker code before making changes.

Alternatively, deploy a separate ES-module Worker named `z-passage-updates` with the same binding and route `z-passage.zele-tech.com/updates/*`. Append `export default { async fetch(request, env) { return (await serveZPassageUpdates(request, env)) ?? new Response(null, { status: 404 }); } };` to the module. Keep the website Worker and password-key Worker separate. The owner has configured this separate route.

Publish with the instructions in [PUBLISH.md](../PUBLISH.md). The stable manifest and signature are stored together in `stable.bundle.json`; legacy public `stable.json` and `stable.sig` paths are served by the module. Do not overwrite versioned installers. Respect no-store headers for stable metadata. Verify with `python tools/Verify-UpdateRelease.py --public-key branding/update-public.pem --remote`.

Local fixture test: `node tests/cloudflare_updates_test.mjs`. This is not a test of deployed infrastructure. Do not deploy the website or updater until corresponding release checks are complete. The password-key Worker is separate and must not be replaced.
