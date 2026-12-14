// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Net;
using System.Text;
namespace ZPassage;
internal static class GoogleOAuthPage
{
    private static string Logo()
    {
        using var stream=typeof(GoogleOAuthPage).Assembly.GetManifestResourceStream("ZPassage.OAuthLogo.png");
        if(stream is null || stream.Length is <=0 or >262144) return "";
        using var buffer=new MemoryStream();stream.CopyTo(buffer);
        return "<img width=\"80\" height=\"80\" alt=\"\" src=\"data:image/png;base64,"+Convert.ToBase64String(buffer.ToArray())+"\">";
    }
    internal static byte[] Response(bool success, bool matched, string? language)
    {
        success = success && matched;
        string lang=UiLanguage.Resolve(language), dir=UiLanguage.IsRightToLeft(lang)?"rtl":"ltr";
        string title=success?UiLanguage.Translate(lang,"Prijava na vaš Google račun je uspješna.","Sign-in to your Google account was successful."):UiLanguage.Translate(lang,"Prijava nije dovršena. Pokušaj ponovno.","Sign-in was not completed. Try again.");
        string detail=success?UiLanguage.Translate(lang,"Možete zatvoriti ovu karticu i nastaviti koristiti Z-Passage.","You can close this tab and continue using Z-Passage."):UiLanguage.Translate(lang,"Vratite se u Z-Passage i pokušajte ponovno.","Return to Z-Passage and try again.");
        string mark=success?"✓":"!", status=success?"ok":"warn";
        string html=$$"""
<!doctype html><html lang="{{lang}}" dir="{{dir}}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Z-Passage</title><style>
:root { color-scheme:light dark; --bg:#f3f6fa; --card:#fff; --ink:#172638; --muted:#52647a; --line:#dce5ef; --ok:#12834b; --warn:#9a6400; }
@media(prefers-color-scheme:dark) { :root { --bg:#10151d; --card:#1b2430; --ink:#edf3fa; --muted:#b8c3d1; --line:#344356; --ok:#43c989; --warn:#f3c352; } }
* { box-sizing:border-box; } body { margin:0; background:var(--bg); color:var(--ink); font-family:system-ui,sans-serif; min-height:100vh; display:grid; place-items:center; padding:24px; }
main { background:var(--card); border:1px solid var(--line); border-radius:24px; padding:clamp(24px,6vw,56px); width:min(100%,620px); text-align:center; } img { display:block; margin:0 auto 16px; object-fit:contain; } .brand { font-size:26px; font-weight:650; }
.mark { margin:32px auto 18px; display:grid; place-items:center; width:58px; height:58px; border:2px solid currentColor; border-radius:50%; font-size:36px; font-weight:600; } .ok { color:var(--ok); } .warn { color:var(--warn); } h1 { font-size:clamp(20px,4vw,26px); line-height:1.4; } p { color:var(--muted); line-height:1.6; } footer { margin-top:32px; border-top:1px solid var(--line); padding-top:20px; color:var(--muted); font-size:13px; }
</style></head><body><main>{{Logo()}}<div class="brand" dir="ltr">Z-Passage</div><div class="mark {{status}}" aria-hidden="true">{{mark}}</div><h1>{{WebUtility.HtmlEncode(title)}}</h1><p>{{WebUtility.HtmlEncode(detail)}}</p><footer dir="ltr">Solutions by Ivan Zelenika<br>zele-tech.com</footer></main></body></html>
""";
        // UTF-8 byte length, not UTF-16 character count. No callback fields or external resources.
        byte[] body=Encoding.UTF8.GetBytes(html);
        byte[] header=Encoding.ASCII.GetBytes($"HTTP/1.1 {(matched?"200 OK":"400 Bad Request")}\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'none'; img-src data:; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        return header.Concat(body).ToArray();
    }
}
