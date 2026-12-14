# Z-Passage servis za ključeve

Zaseban Cloudflare Worker za Z-Passage V1.00.15. Iz potvrđene Google prijave izvodi isti ključ za isti račun na svim računalima. Na Driveu su samo šifrirani zapisi lozinki. Worker ne prima PLC lozinke ni tokene za pristup Driveu. Nema baze podataka.

## Postojeci produkcijski servis

Kod koristi `redirect: "manual"` i odbija svaki HTTP odgovor koji nije uspjesan. Ne treba nova compatibility zastavica. Ne mijenjati produkcijske tajne ni Google client ID pri nadogradnji.

## Aktivacija

1. Na Cloudflare računu otvori zaseban Worker `z-passage-password-keys`. Objavi `worker.mjs` s priloženim `wrangler.toml` ili kopiraj sadržaj modula u uređivač tog Workera. Dodijeli mu Custom Domain `z-passage-keys.zele-tech.com`.
2. U **Settings → Variables and Secrets** dodaj tekstualnu varijablu `GOOGLE_DESKTOP_CLIENT_ID`. Vrijednost je `installed.client_id` iz Google Desktop OAuth konfiguracije kojom je izgrađen instalater.
3. Samo pri prvoj instalaciji novog servisa u upravitelju tajni generiraj **32 nasumična bajta** i pohrani ih kao Base64URL. Spremi istu vrijednost kao Cloudflare Secret `Z_PASSAGE_PASSWORD_ROOT_V1`. Zadrži sigurnosnu kopiju izvan Cloudflarea. Na drugim računalima potreban je isti ključ za već pohranjene lozinke. Ponovna generacija vrijednosti prekinula bi njihovo dešifriranje.
4. Provjeri da `GET /healthz` vraća HTTP 204, a `POST /v1/key` bez prijave HTTP 401. Potom na dva računala provjeri prijavu istim Google računom i prijenos testne PLC lozinke.

Lokalni test servisa pokreće se s `node --test worker.test.mjs`. Koristi privremeni testni potpis i izmišljene Google identitete.
