const fs=require('fs'),vm=require('vm'),assert=require('node:assert/strict'),{webcrypto}=require('node:crypto');
(async()=>{
const key=await webcrypto.subtle.generateKey({name:'RSA-PSS',modulusLength:2048,publicExponent:new Uint8Array([1,0,1]),hash:'SHA-256'},true,['sign','verify']);
const spki=Buffer.from(await webcrypto.subtle.exportKey('spki',key.publicKey)).toString('base64');
const code=fs.readFileSync(require('node:path').join(__dirname,'../docs/site-public/release.js'),'utf8').replace(/const releaseKey = '[^']+';/,`const releaseKey = '${spki}';`);
const context=vm.createContext({crypto:webcrypto,atob,TextDecoder,Uint8Array,console});vm.runInContext(code,context);
const manifest={schema:1,product:'Z-Passage',channel:'stable',version:'1.0.16',assets:['ARM64','x64'].map(architecture=>({architecture,filename:`Z-Passage-V1.0.16-Setup-${architecture}.exe`,url:`https://z-passage.zele-tech.com/updates/Z-Passage-V1.0.16-Setup-${architecture}.exe`,size:1000,sha256:'a'.repeat(64)}))};
async function sign(m){let b=Buffer.from(JSON.stringify(m));return {manifest:b.toString('base64'),signature:Buffer.from(await webcrypto.subtle.sign({name:'RSA-PSS',saltLength:32},key.privateKey,b)).toString('base64')};}
let pair=await sign(manifest);assert.equal((await context.verifyRelease(pair)).display,'1.00.16');
await assert.rejects(()=>context.verifyRelease({...pair,signature:Buffer.alloc(256).toString('base64')}));
manifest.assets[0].url='https://example.invalid/';pair=await sign(manifest);await assert.rejects(()=>context.verifyRelease(pair));
console.log('PASS: signed future release, tampered signature and invalid download URL');
})().catch(e=>{console.error(e);process.exitCode=1});
