// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using ZPassage;
using System.Security.Cryptography;
using System.Text;
static void Check(bool condition, string name) { if (!condition) throw new Exception(name); Console.WriteLine("PASS: " + name); }
string root = Path.Combine(Path.GetTempPath(), "ZPassageTests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    foreach (string ip in new[] { "192.168.1.100", "0.0.0.0", "255.255.255.255", "001.002.003.004", "2001:db8::1" })
        Check(PlcProfile.TryNormalizeAddress(ip,out var parsedIp) && System.Net.IPAddress.TryParse(parsedIp,out _), "valid IP: " + ip);
    Check(PlcProfile.TryNormalizeAddress("010.000.001.002",out var decimalIp) && decimalIp=="10.0.1.2", "decimal octets never octal");
    foreach (string ip in new[] { "192.168.1", "256.1.2.3", "192..1.1", "192.168.1.1.1", "0x7f.0.0.1", "2130706433", "192.168.1.-1", "1.2.3.4:5900", "" })
        Check(!PlcProfile.TryNormalizeAddress(ip,out _), "reject malformed IP: " + ip);
    Check(new AdvancedViewerPreferences().Arguments().Contains("-Maximize=0") && new AdvancedViewerPreferences { StartMaximized=true }.Arguments().Contains("-Maximize=1"), "maximized Windows preference is independent of fullscreen");
    UpdateScheduleTests.Run();
    await UpdateReleaseTests.RunAsync(root);
    foreach (var language in UiLanguage.Codes.Where(c => c != "system")) {
        const string raw = "PRIVATE_EXCEPTION_FIXTURE";
        var shown = UserFacingError.Describe(new IOException(raw), language);
        Check(!shown.Contains(raw) && shown.StartsWith(UiLanguage.Translate(language, "Radnja nije uspjela.", "The operation failed.")), "localized unexpected error: " + language);
        var known = UiLanguage.Translate(language, "Prvo zatvori HMI prozor.", "Close the HMI window first.");
        Check(UserFacingError.Describe(new UserFacingError(known), language) == known, "localized authored error retained: " + language);
    }
    await DriveTransportTests.RunAsync();
    SyncMergeTests.Run();
    await PasswordSyncTests.RunAsync(root);
    SyncStateTests.Run(root);
    FinalizationTests.Run(root);
    CommitGraphTests.Run();
    await ConfigRetentionTests.RunAsync(root);
    BranchMergeTests.Run(root);
    await CoordinatorTests.RunAsync(root);
    await PreviewSyncTests.RunAsync(root);
    Check(GoogleDesktopClient.Load(new ProfileStore(Path.Combine(root, "google-config"))) is null, "Google not configured by default");
    try { GoogleDesktopClient.Parse(Encoding.UTF8.GetBytes("{\"web\":{}}")); throw new Exception("Web OAuth accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: desktop OAuth only"); }
    var client = GoogleDesktopClient.Parse(Encoding.UTF8.GetBytes("{\"installed\":{\"client_id\":\"123-example.apps.googleusercontent.com\",\"client_secret\":\"test-only\",\"token_uri\":\"https://example.invalid/token\"}}"));
    Check(client.ClientId == "123-example.apps.googleusercontent.com" && GoogleDesktopClient.TokenEndpoint == "https://oauth2.googleapis.com/token", "desktop config uses fixed Google endpoints");
    var importStore = new ProfileStore(Path.Combine(root,"google-config-import"));
    var desktopJson = Path.Combine(root,"desktop-test.json");
    File.WriteAllText(desktopJson,"{\"installed\":{\"client_id\":\"123-example.apps.googleusercontent.com\",\"client_secret\":\"test-only\"}}");
    Check(GoogleDesktopClient.ImportLocal(importStore,desktopJson).ClientId==client.ClientId && GoogleDesktopClient.Load(importStore)?.ClientId==client.ClientId,"desktop OAuth import persists locally");
    File.WriteAllText(desktopJson,"{\"web\":{}}");
    try { GoogleDesktopClient.ImportLocal(importStore,desktopJson); throw new Exception("Invalid OAuth import accepted"); } catch(InvalidDataException) { Console.WriteLine("PASS: invalid OAuth import rejected"); }
    Check(GoogleDesktopClient.Load(importStore)?.ClientId==client.ClientId,"invalid OAuth import preserves existing configuration");
    GoogleTokenStore.Save(importStore,client,"test-refresh-import");
    try { GoogleDesktopClient.ImportLocal(importStore,desktopJson); throw new Exception("OAuth import with token accepted"); } catch(InvalidOperationException) { Console.WriteLine("PASS: connected account blocks OAuth client replacement"); }
    GoogleTokenStore.Delete(importStore);
    var cloudLocal = new Configuration { Profiles = new() { new PlcProfile { Name = "Test PLC", Ip = "192.0.2.1", ProtectedPassword = new byte[] { 1, 2, 3 }, Window = System.Text.Json.JsonSerializer.SerializeToElement(new { monitor = "PRIVATE-MONITOR" }) } } };
    var cloudBytes = CloudConfiguration.FromLocal(cloudLocal).Serialize();
    var cloudText = Encoding.UTF8.GetString(cloudBytes);
    Check(!cloudText.Contains("password", StringComparison.OrdinalIgnoreCase) && !cloudText.Contains("AQID") && !cloudText.Contains("PRIVATE-MONITOR"), "cloud payload excludes local password and placement");
    Check(CloudConfiguration.Parse(cloudBytes).Profiles[0].Id == cloudLocal.Profiles[0].Id, "cloud stable profile ID");
    try { CloudConfiguration.Parse(Encoding.UTF8.GetBytes(cloudText.Replace("\"port\":5900", "\"port\":5900,\"protected_password\":\"AQID\""))); throw new Exception("Unexpected cloud password field accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: reject unexpected cloud password field"); }
    Check(GoogleOAuth.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk") == "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", "PKCE RFC 7636 example");
    var authUri = GoogleOAuth.AuthorizationUri(client, "http://127.0.0.1:12345/oauth2callback", "state-value", "verifier-value");
    Check(authUri.Host == "accounts.google.com" && authUri.Query.Contains("code_challenge_method=S256") && !authUri.Query.Contains("test-only"), "Google authorize URI uses PKCE and omits client secret");
    Check(GoogleOAuth.ParseCallback("/oauth2callback?code=abc&state=state-value", "state-value") == (true, "abc"), "OAuth accepts matching state");
    Check(!GoogleOAuth.ParseCallback("/oauth2callback?code=abc&state=wrong", "state-value").Matched, "OAuth rejects wrong state");
    Check(!GoogleOAuth.ParseCallback("/oauth2callback?code=abc&state=state-value&state=state-value", "state-value").Matched, "OAuth rejects duplicate state");
    Check(!GoogleOAuth.ParseCallback("/other?code=abc&state=state-value", "state-value").Matched, "OAuth rejects wrong path");
    Check(GoogleOAuth.ParseCallback("/oauth2callback?error=access_denied&state=state-value", "state-value") == (true, null), "OAuth consent denial");
    foreach(var lang in UiLanguage.Codes.Where(c=>c!="system")) {
        foreach(var state in new[]{(true,true),(false,true),(true,false)}) {
            byte[] page=GoogleOAuthPage.Response(state.Item1,state.Item2,lang);
            string text=Encoding.UTF8.GetString(page);int split=text.IndexOf("\r\n\r\n",StringComparison.Ordinal);
            string header=text[..split],body=text[(split+4)..];
            Check(header.Contains("Content-Length: "+Encoding.UTF8.GetByteCount(body)+"\r\n",StringComparison.Ordinal)||header.EndsWith("Content-Length: "+Encoding.UTF8.GetByteCount(body),StringComparison.Ordinal),"OAuth UTF-8 byte length: "+lang);
            Check(body.Contains("data:image/png;base64,")&&body.Contains("Solutions by Ivan Zelenika")&&body.Contains("lang=\""+lang+"\""),"OAuth localized embedded logo: "+lang);
            Check(body.Contains("class=\"mark "+(state.Item1&&state.Item2?"ok":"warn")+"\""),"OAuth truthful status: "+lang);
            Check(header.Contains("Referrer-Policy: no-referrer")&&header.Contains("Cache-Control: no-store")&&header.Contains("default-src 'none'")&&!body.Contains("<script")&&!body.Contains("https://"),"OAuth private offline page: "+lang);
            Check(body.Contains("dir=\""+(UiLanguage.IsRightToLeft(lang)?"rtl":"ltr")+"\""),"OAuth direction: "+lang);
        }
    }
    var googleStore = new ProfileStore(Path.Combine(root, "google-test"));
    Check(!GoogleTokenStore.Exists(googleStore) && !GooglePreviewPreference.Load(googleStore), "Google token and preview sharing default off");
    GoogleTokenStore.Save(googleStore, client, "test-refresh-only");
    Check(GoogleTokenStore.Load(googleStore, client) == "test-refresh-only", "DPAPI Google token round trip");
    Check(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(googleStore.Root, "oauth-tokens", "refresh.bin"))).Contains("test-refresh-only"), "Google token not plaintext on disk");
    var accountDisplay=new GoogleDriveTransport.AccountProfile("test-account","Test User","test@example.invalid",new Uri("https://lh3.googleusercontent.com/test"));
    var lastConfirmed=DateTimeOffset.UtcNow;
    GoogleAccountPresentation.Save(googleStore,accountDisplay,lastConfirmed);
    var cachedDisplay=GoogleAccountPresentation.Load(googleStore);
    Check(cachedDisplay?.Profile==accountDisplay&&cachedDisplay.LastSync==lastConfirmed,"account display and confirmed sync persisted locally");
    GoogleTokenStore.Save(googleStore,client,"other-refresh-token");
    Check(GoogleAccountPresentation.Load(googleStore) is null,"changed authorization never displays previous account cache");
    GoogleTokenStore.Delete(googleStore);
    Check(GoogleAccountPresentation.Load(googleStore) is null,"signed out account display unavailable");
    GoogleAccountPresentation.Clear(googleStore);
    Check(!GoogleTokenStore.Exists(googleStore), "Google local token removal");
    Check(GoogleOAuth.IsInvalidGrant(Encoding.UTF8.GetBytes("{\"error\":\"invalid_grant\"}")),"revoked refresh grant requires reconnect");
    Check(!GoogleOAuth.IsInvalidGrant(Encoding.UTF8.GetBytes("{\"error\":\"temporarily_unavailable\"}")),"temporary Google error does not require reconnect");
    Check(!GoogleOAuth.IsInvalidGrant(Encoding.UTF8.GetBytes("unavailable")),"malformed network response does not require reconnect");
    GooglePreviewPreference.Save(googleStore, true);
    Check(GooglePreviewPreference.Load(googleStore), "preview preference persisted");
    var previewProfile = cloudLocal.Profiles[0];
    byte[] previewPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAIAAAB7QOjdAAAAD0lEQVR4nGP4z8DA8J8BAAf/Af8Bf4mnAAAAAElFTkSuQmCC");
    ProfileStore.AtomicWrite(googleStore.PreviewPath(previewProfile.Id), previewPng);
    Check(CloudPreview.ReadLocal(googleStore, previewProfile, true) is null, "legacy preview without capture endpoint is not uploaded");
    ProfileStore.AtomicWrite(googleStore.PreviewPath(previewProfile), previewPng);
    Check(CloudPreview.ReadLocal(googleStore, previewProfile, false) is null, "preview opt-in required");
    var cloudPreview = CloudPreview.ReadLocal(googleStore, previewProfile, true)!;
    Check(cloudPreview is not null && cloudPreview.Png.SequenceEqual(previewPng), "latest HMI preview read with opt-in");
    cloudPreview!.ValidateFor(previewProfile);
    Check(CloudPreview.ReadLocal(googleStore, previewProfile with { Port=5901 }, true) is null, "preview capture endpoint cannot be relabelled");
    var destination = new ProfileStore(Path.Combine(root,"preview-destination"));
    destination.Update(c=>c with { Profiles=new(){previewProfile} });
    destination.InstallCloudPreview(previewProfile, cloudPreview);
    Check(File.Exists(destination.DisplayPreviewPath(previewProfile)) && CloudPreview.ReadLocal(destination,previewProfile,true) is null, "downloaded preview displays without becoming a local capture");
    ProfileStore.AtomicWrite(destination.PreviewPath(previewProfile),previewPng);
    destination.InstallCloudPreview(previewProfile,cloudPreview);
    Check(CloudPreview.ReadLocal(destination,previewProfile,true)!.Hash==cloudPreview.Hash && destination.CloudPreviewCachePath(previewProfile)!=destination.PreviewPath(previewProfile), "cloud cache never overwrites actual HMI capture");
    File.SetLastWriteTimeUtc(destination.CloudPreviewCachePath(previewProfile),DateTime.UtcNow.AddMinutes(-1));
    Check(destination.DisplayPreviewPath(previewProfile)==destination.PreviewPath(previewProfile),"fresh local capture replaces older cache in display");
    try { cloudPreview.ValidateFor(previewProfile with { Port = 5901 }); throw new Exception("Wrong preview endpoint accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: wrong preview endpoint rejected"); }
    var damagedPreview = previewPng.ToArray(); damagedPreview[20] ^= 1;
    try { CloudPreview.ValidatePng(damagedPreview); throw new Exception("Corrupt PNG accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: corrupt PNG rejected"); }
    try { CloudPreview.ValidatePng(previewPng.Concat(new byte[]{1}).ToArray()); throw new Exception("Trailing PNG payload accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: trailing PNG payload rejected"); }
    Check(UiLanguage.Codes.Length == 25 && UiLanguage.Codes.Distinct().Count() == 25, "24 languages plus system");
    Check(UiLanguage.Codes.Where(code => code is not ("system" or "en")).All(code =>
        UiLanguage.Translate(code, "Primijeni", "Apply") is { Length: > 0 } text && text != "Apply"),
        "Apply has a native label in every supported app language");
    Check(UiLanguage.Resolve("system", "sl-SI") == "sl", "system locale matches Slovenian");
    Check(UiLanguage.Resolve("system", "pt-BR") == "pt", "regional locale matches Portuguese");
    Check(UiLanguage.Resolve("system", "ja-JP") == "ja", "Japanese system language");
    Check(UiLanguage.Resolve("system", "zh-Hans-CN") == "zh-CN" && UiLanguage.Resolve("system", "zh-Hant-HK") == "zh-TW", "Chinese script and region distinction");
    Check(UiLanguage.Resolve("system", "sr-Latn-RS") == "hr" && UiLanguage.Resolve("system", "bs-BA") == "hr", "regional Croatian UI");
    Check(UiLanguage.IsRightToLeft("he") && UiLanguage.IsRightToLeft("ar") && !UiLanguage.IsRightToLeft("ja"), "RTL direction selection");
    foreach (var lang in new[] { "zh-CN", "zh-TW", "ja", "ko", "he", "ar", "hi", "vi", "th", "id" }) Check(UiLanguage.Translate(lang,"Postavke","Settings") != "Settings", "new locale settings label: " + lang);
    Check(UiLanguage.Resolve("unknown") == "en", "unknown language falls back to English");
    Check(UiLanguage.Translate("de", "Postavke", "Settings") == "Einstellungen", "German translation");
    Check(UiLanguage.Translate("hu", "Postavke", "Settings") == "Beállítások", "Hungarian translation");
    Check(UiLanguage.Translate("pl", "novi ključ", "new key") == "new key", "missing translation falls back to English");
    Check(UiLanguage.EngineLanguage("de") == "de" && UiLanguage.EngineLanguage("hr") == "hr", "engine language selection");
    foreach (string code in UiLanguage.Codes) new Configuration { Language = code }.Validate();
    Check(new Configuration().Language == "system", "new profiles follow system language");
    var languageStore = new ProfileStore(Path.Combine(root, "language"));
    languageStore.Update(c => c with { Language = "sl", Theme = "dark" });
    Check(languageStore.Load().Language == "sl" && languageStore.Load().Theme == "dark", "persist language and theme");
    Check(AppearancePreferences.Load(languageStore) == "mica-alt", "appearance default Mica Alt");
    foreach (var mode in AppearancePreferences.Modes) {
        AppearancePreferences.Save(languageStore, mode);
        Check(AppearancePreferences.Load(languageStore) == mode, "persist appearance " + mode);
    }
    languageStore.Update(c => c with { Theme = "system" });
    Check(AppearancePreferences.Load(languageStore) == "solid", "legacy profile writer preserves appearance");
    try { AppearancePreferences.Save(languageStore, "invalid"); throw new Exception("invalid material accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: reject invalid material"); }
    Check(AppearancePreferences.Load(languageStore) == "solid", "invalid material leaves prior value");
    File.WriteAllText(Path.Combine(languageStore.Root, "appearance-v1.json"), "bad JSON");
    Check(AppearancePreferences.Load(languageStore) == "mica-alt", "invalid appearance file fallback");
    Check(new Configuration().AutoReconnect && new Configuration().RetrySeconds == 2 && new Configuration().RetryLimit == 0, "retry defaults preserve legacy behavior");
    foreach (int seconds in new[] {2,5,10}) foreach (int limit in new[] {0,5,10,20}) new Configuration {RetrySeconds=seconds, RetryLimit=limit}.Validate();
    try { new Configuration {RetrySeconds=3}.Validate(); throw new Exception("invalid interval accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: reject invalid retry interval"); }
    try { new Configuration {RetryLimit=1}.Validate(); throw new Exception("invalid limit accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: reject invalid retry limit"); }
    languageStore.Update(c => c with { AutoReconnect=false, RetrySeconds=10, RetryLimit=20 });
    var retryConfig=languageStore.Load();
    Check(!retryConfig.AutoReconnect && retryConfig.RetrySeconds==10 && retryConfig.RetryLimit==20, "persist retry settings");
    Check(System.Text.Json.JsonSerializer.Deserialize<Configuration>("{}", ProfileStore.Json)!.RetrySeconds==2, "legacy configuration defaults");
    var advancedDefaults = AdvancedViewerPreferences.Load(languageStore);
    Check(advancedDefaults.FitWindow && advancedDefaults.Arguments().Contains("-PLCFitWindow=1") && advancedDefaults.Arguments().Contains("-RemoteResize=0"), "default local fit without remote resizing");
    var advanced = new AdvancedViewerPreferences { FitWindow=false, Encoding="ZRLE", ColorLevel=2, AllowJpeg=false, JpegQuality=6, CustomCompression=true, Compression=4, Shared=true, PointerInterval=25, SecurityTypes="VncAuth,TLSVnc", ShortcutModifiers="Ctrl,Shift" };
    advanced.Save(languageStore);
    Check(AdvancedViewerPreferences.Load(languageStore)==advanced, "advanced HMI preferences persisted");
    var advancedArgs=advanced.Arguments().ToArray();
    Check(advancedArgs.Contains("-PLCFitWindow=0") && advancedArgs.Contains("-PreferredEncoding=ZRLE") && advancedArgs.Contains("-SecurityTypes=VncAuth,TLSVnc") && advancedArgs.Contains("-FullColor=0") && advancedArgs.Contains("-NoJPEG=1") && advancedArgs.Contains("-ShortcutModifiers=Ctrl,Shift"), "advanced settings passed to engine");
    new ViewerPreferences().Save(languageStore);
    Check(AdvancedViewerPreferences.Load(languageStore)==advanced, "old settings writer preserves advanced preferences");
    try { new AdvancedViewerPreferences {SecurityTypes="invalid"}.Validate(); throw new Exception("invalid security accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: reject invalid security type"); }
    try { new AdvancedViewerPreferences {Compression=10}.Validate(); throw new Exception("invalid compression accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: reject invalid compression"); }
    var defaults = ViewerPreferences.Load(languageStore);
    Check(defaults.Arguments().Contains("-AlwaysCursor=1") && defaults.Arguments().Contains("-CursorType=System"), "visible local cursor by default");
    var preferences = new ViewerPreferences { Cursor = "dot", ViewOnly = true, AcceptClipboard = false, SendClipboard = false, AutoQuality = false };
    preferences.Save(languageStore);
    Check(ViewerPreferences.Load(languageStore) == preferences, "persist HMI preferences");
    Check(preferences.Arguments().Contains("-ViewOnly=1") && preferences.Arguments().Contains("-AutoSelect=0") && preferences.Arguments().Contains("-CursorType=Dot"), "HMI arguments");
    Check(new ViewerPreferences { Cursor = "remote" }.Arguments().Contains("-AlwaysCursor=0"), "remote cursor option");
    languageStore.Update(c => c with { Theme = "light" });
    Check(ViewerPreferences.Load(languageStore) == preferences, "older profile writes preserve separate viewer preferences");
    // Independent HMI overrides, live inheritance, reset and old-schema compatibility.
    var idA = Guid.NewGuid().ToString("N"); var idB = Guid.NewGuid().ToString("N");
    var global = DeviceViewerSettings.Global(languageStore);
    Check(DeviceViewerSettings.Resolve(languageStore, idA) == global, "new PLC inherits all global HMI settings");
    var custom = global with { Viewer = global.Viewer with { Cursor = "system", ViewOnly = false }, Advanced = global.Advanced with { FitWindow = true, Encoding = "Hextile" }, AutoReconnect = true, RetrySeconds = 5, RetryLimit = 10 };
    DeviceViewerSettings.SaveOverride(languageStore, idA, custom);
    Check(DeviceViewerSettings.Resolve(languageStore, idA) == custom, "per PLC HMI settings persist");
    Check(DeviceViewerSettings.Resolve(languageStore, idB) == global, "independent PLC retains globals");
    languageStore.Update(c => c with { RetrySeconds = 2, RetryLimit = 0 });
    new ViewerPreferences { Cursor = "remote" }.Save(languageStore);
    new AdvancedViewerPreferences { FitWindow = false }.Save(languageStore);
    Check(DeviceViewerSettings.Resolve(languageStore, idA) == custom, "custom PLC survives old version writes and global edits");
    Check(DeviceViewerSettings.Resolve(languageStore, idB).Viewer.Cursor == "remote" && DeviceViewerSettings.Resolve(languageStore, idB).RetrySeconds == 2, "inheriting PLC follows global edits");
    try { DeviceViewerSettings.SaveOverride(languageStore, idA, custom with { RetrySeconds = 3 }); throw new Exception("invalid retry accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: reject invalid per PLC retry interval"); }
    Check(DeviceViewerSettings.Resolve(languageStore, idA) == custom, "invalid update preserves prior override");
    DeviceViewerSettings.SaveOverride(languageStore, idA, null);
    Check(DeviceViewerSettings.LoadOverride(languageStore, idA) is null && DeviceViewerSettings.Resolve(languageStore, idA) == DeviceViewerSettings.Global(languageStore), "reset returns to current global defaults");
    DeviceViewerSettings.SaveOverride(languageStore, idA, null);
    try { DeviceViewerSettings.SaveOverride(languageStore, "../bad", custom); throw new Exception("unsafe id accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: reject unsafe per PLC settings path"); }
    // Runtime contract for an explicitly edited, successfully authenticated credential.
    var liveStore=new ProfileStore(Path.Combine(root,"live-settings-liveReplacement"));
    var liveProfile=new PlcProfile { Name="Live PLC", Ip="192.0.2.25", ProtectedPassword=ProfileStore.Protect("initial-password") };
    liveStore.Update(c=>c with { Profiles=new() {liveProfile} });
    ProfileStore.AtomicWrite(liveStore.SecretPath(liveProfile.Id),liveProfile.ProtectedPassword!);
    var liveReplacement=ProfileStore.Protect("liveReplacement-password")!;
    var pendingPath=liveStore.PendingSecretPath(liveProfile.Id,"12-34");
    ProfileStore.AtomicWrite(pendingPath,liveReplacement);
    try { liveStore.CommitAuthenticatedPassword(liveProfile.Id,"12-34",ProfileStore.CredentialEndpoint(liveProfile)); throw new Exception("implicit password liveReplacement accepted"); } catch(InvalidDataException) { Console.WriteLine("PASS: implicit liveReplacement rejected"); }
    ProfileStore.AtomicWrite(pendingPath,liveReplacement);
    liveStore.CommitAuthenticatedPassword(liveProfile.Id,"12-34",ProfileStore.CredentialEndpoint(liveProfile),replaceExisting:true);
    Check(liveStore.Load().Profiles.Single().ProtectedPassword!.SequenceEqual(liveReplacement),"explicit authenticated liveReplacement persists");
    Check(File.ReadAllBytes(liveStore.SecretPath(liveProfile.Id)).SequenceEqual(liveReplacement),"live credential snapshot updated");
    liveStore.Update(c=>c with { Profiles=new() {liveProfile with {ProtectedPassword=ProfileStore.Protect("concurrent-edit")} } });
    ProfileStore.AtomicWrite(pendingPath,liveReplacement);
    try { liveStore.CommitAuthenticatedPassword(liveProfile.Id,"12-34",ProfileStore.CredentialEndpoint(liveProfile),replaceExisting:true); throw new Exception("concurrent password edit overwritten"); } catch(InvalidDataException) { Console.WriteLine("PASS: concurrent password edit protected"); }
    DeviceViewerSettings.SetViewOnly(liveStore,liveProfile.Id,true);
    Check(DeviceViewerSettings.Resolve(liveStore,liveProfile.Id).Viewer.ViewOnly && File.ReadAllText(DeviceViewerSettings.LivePath(liveStore,liveProfile.Id)).Contains("ViewOnly=1\n"),"toolbar changes saved for selected PLC and published live");
    DeviceViewerSettings.SetViewOnly(liveStore,liveProfile.Id,false);
    Check(!DeviceViewerSettings.Resolve(liveStore,liveProfile.Id).Viewer.ViewOnly,"toolbar restores control for selected PLC");
    // Simulate the native engine's local event contract on Windows.
    var signalId = Guid.NewGuid().ToString("N");
    string Name(string suffix) => $@"Local\ZeleTech.ZPassage.HMI.{signalId}.{suffix}";
    Check(SessionSignals.Read(signalId) == SessionState.Offline, "no session is offline");
    using (var owner = new Mutex(true, Name("Session")))
    using (var alive = new EventWaitHandle(true, EventResetMode.ManualReset, Name("Alive")))
    using (var connected = new EventWaitHandle(false, EventResetMode.ManualReset, Name("Connected")))
    using (var retrying = new EventWaitHandle(false, EventResetMode.ManualReset, Name("Retrying")))
    using (var paused = new EventWaitHandle(false, EventResetMode.ManualReset, Name("Paused")))
    using (var stopped = new EventWaitHandle(false, EventResetMode.ManualReset, Name("Stopped")))
    using (var failed = new EventWaitHandle(false, EventResetMode.ManualReset, Name("Failed")))
    using (var preview = new EventWaitHandle(false, EventResetMode.AutoReset, Name("RefreshPreview")))
    {
        Check(SessionSignals.Read(signalId) == SessionState.Connecting, "session waiting for frame");
        Check(!SessionSignals.Refresh(signalId), "offline refresh rejected");
        connected.Set();
        Check(SessionSignals.Read(signalId) == SessionState.Connected, "connected state");
        Check(SessionSignals.Refresh(signalId) && preview.WaitOne(0) && !preview.WaitOne(0), "manual preview signal consumed once");
        connected.Reset(); retrying.Set();
        Check(SessionSignals.Read(signalId) == SessionState.Retrying, "reconnect state");
        retrying.Reset(); paused.Set();
        Check(SessionSignals.Read(signalId) == SessionState.Paused && !SessionSignals.Refresh(signalId), "paused state blocks refresh");
        paused.Reset(); stopped.Set();
        Check(SessionSignals.Read(signalId) == SessionState.Stopped && !SessionSignals.Refresh(signalId), "stopped state blocks refresh");
        stopped.Reset(); failed.Set();
        Check(SessionSignals.Read(signalId) == SessionState.Failed, "terminal error state");
        alive.Reset(); owner.ReleaseMutex();
        Check(SessionSignals.Read(signalId) == SessionState.Offline, "closed session ignores stale signals");
    }
    Check(SessionSignals.Read(signalId) == SessionState.Offline, "all objects disposed");
    var authStore = new ProfileStore(Path.Combine(root, "authentication"));
    var authProfile = new PlcProfile { Name = "Credential PLC", Ip = "127.0.0.1" };
    authStore.Update(x => x with { Profiles = new() { authProfile } });
    var authBlob = ProfileStore.Protect("test-dialog-credential")!;
    string endpoint = ProfileStore.CredentialEndpoint(authProfile);
    Check(endpoint == "127.0.0.1::5900", "authentication transaction bound to original endpoint");
    var pending = authStore.PendingSecretPath(authProfile.Id, "123-456");
    ProfileStore.AtomicWrite(pending, authBlob);
    try { authStore.CommitAuthenticatedPassword(authProfile.Id, "123-456", "127.0.0.2::5900"); throw new Exception("wrong endpoint accepted"); }
    catch (InvalidDataException) { Console.WriteLine("PASS: reject changed endpoint"); }
    Check(!File.Exists(pending) && authStore.Load().Profiles.Single().ProtectedPassword is null, "rejected save leaves no pending credential or profile change");
    ProfileStore.AtomicWrite(pending, authBlob);
    authStore.CommitAuthenticatedPassword(authProfile.Id, "123-456", endpoint);
    Check(!File.Exists(pending), "successful save cleans pending encrypted file");
    var authSaved = new ProfileStore(authStore.Root).Load().Profiles.Single().ProtectedPassword!;
    Check(authSaved.SequenceEqual(authBlob), "credential persisted to exact profile across store reopen");
    var authPlain = ProtectedData.Unprotect(authSaved, null, DataProtectionScope.CurrentUser);
    try { Check(Encoding.UTF8.GetString(authPlain) == "test-dialog-credential", "persisted credential decrypts for reconnect"); }
    finally { CryptographicOperations.ZeroMemory(authPlain); }
    ProfileStore.AtomicWrite(pending, ProfileStore.Protect("different")!);
    try { authStore.CommitAuthenticatedPassword(authProfile.Id, "123-456", endpoint); throw new Exception("concurrent change overwritten"); }
    catch (InvalidDataException) { Console.WriteLine("PASS: do not overwrite concurrent saved credential"); }
    Check(!File.Exists(pending) && authStore.Load().Profiles.Single().ProtectedPassword!.SequenceEqual(authBlob), "concurrent credential remains unchanged");
    var editCandidate=authProfile with { Ip="127.0.0.2", Port=5901 };
    var edited=authStore.Update(cfg=>cfg with { Profiles=new(){editCandidate.WithLocalPassword(cfg.Profiles.Single())} }).Profiles.Single();
    Check(edited.Id==authProfile.Id && edited.Ip=="127.0.0.2" && edited.Port==5901 && edited.ProtectedPassword!.SequenceEqual(authBlob), "manual IP and port edit retains DPAPI password");
    var reopened=authStore.Load().Profiles.Single();
    var editedPlain=ProtectedData.Unprotect(reopened.ProtectedPassword!,null,DataProtectionScope.CurrentUser);
    try { Check(Encoding.UTF8.GetString(editedPlain)=="test-dialog-credential", "retained password decrypts after endpoint edit and reopen"); }
    finally { CryptographicOperations.ZeroMemory(editedPlain); }
    Check(editCandidate.WithLocalPassword(reopened,false).ProtectedPassword is null, "explicit clear still supported");
    var replacement=ProfileStore.Protect("replacement")!;
    Check((editCandidate with {ProtectedPassword=replacement}).WithLocalPassword(reopened).ProtectedPassword!.SequenceEqual(replacement), "explicit replacement wins");
    Check((editCandidate with {Id=Guid.NewGuid().ToString("N")}).WithLocalPassword(reopened).ProtectedPassword is null, "new profile at same endpoint does not inherit password");
    try { authStore.PendingSecretPath(authProfile.Id, "../bad"); throw new Exception("invalid token accepted"); }
    catch (InvalidDataException) { Console.WriteLine("PASS: reject unsafe credential token"); }
    var store = new ProfileStore(root);
    Check(LaunchContract.Resolve(Array.Empty<string>(), store.Load()) is null, "empty config opens manager");
    var profile = new PlcProfile { Name = "Test PLC – čćž", Ip = "127.0.0.1", ProtectedPassword = ProfileStore.Protect("test-credential") };
    Check(store.DiagnosticsPath(profile.Id) == Path.Combine(root, "diagnostics", profile.Id + ".log"), "local per-profile diagnostics path");
    try { store.DiagnosticsPath("../bad"); throw new Exception("unsafe log id accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: unsafe log id rejected"); }
    var c = store.Update(x => x with { Profiles = new() { profile } });
    var startup = new StartupStore(store);
    Check(!startup.Load().Needed(c) && startup.Load().StartInTray, "startup opt-in defaults");
    var profileBytes = File.ReadAllBytes(Path.Combine(root, "profiles.json"));
    var missingId = Guid.NewGuid().ToString("N");
    startup.Update(x => x with { StartManager = true, StartInTray = true, Devices = new() { [profile.Id] = new(30, true), [missingId] = new(0, false) } });
    Check(profileBytes.SequenceEqual(File.ReadAllBytes(Path.Combine(root, "profiles.json"))), "startup settings do not rewrite existing profiles");
    Check(startup.Load().Plan(c).Single().Key == profile.Id && startup.Load().Devices[profile.Id].DelaySeconds == 30 && startup.Load().Devices[profile.Id].Fullscreen, "startup persistence and stale IDs ignored");
    foreach (int d in StartupSettings.Delays) new StartupSettings { Devices = new() { [profile.Id] = new(d) } }.Validate();
    try { new StartupSettings { Devices = new() { [profile.Id] = new(2) } }.Validate(); throw new Exception("invalid delay accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: invalid startup delay rejected"); }
    var second = new PlcProfile { Name = "Second", Ip = "127.0.0.2" };
    var two = c with { Profiles = new() { profile, second } };
    startup.Update(x => x with { StartManager = false, Devices = new() { [profile.Id] = new(60), [second.Id] = new(5) } });
    Check(startup.Load().Needed(two) && startup.Load().Plan(two).Select(x => x.Key).SequenceEqual(new[] {second.Id, profile.Id}), "independent ordered PLC startup without manager");
    // The previous version uses exactly this unchanged ProfileStore schema.
    var startupBytes = File.ReadAllBytes(Path.Combine(root, "startup-v1.json"));
    store.Update(x => x with { Theme = "light" });
    Check(startupBytes.SequenceEqual(File.ReadAllBytes(Path.Combine(root, "startup-v1.json"))), "legacy profile save preserves new startup settings");
    Check(store.Load().Profiles.Single().ProtectedPassword!.SequenceEqual(profile.ProtectedPassword!), "startup and legacy save preserve DPAPI blob");
    var guard = StartupRegistration.GuardCommand(@"C:\Example's App\Z-Passage.exe");
    Check(guard.Contains("Example''s App") && guard.Contains("Z-Passage.dll") && guard.Contains("0.28.0.0") && guard.Contains("--startup"), "downgrade version guard and escaped path");
    startup.Update(x => x with { StartManager = false, Devices = new() });
    Check(!startup.Load().Needed(c), "all startup options disabled");
    Check(LaunchContract.Resolve(Array.Empty<string>(), c) is null, "ordinary launch opens manager even with saved profiles");
    var legacyJson = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(c, ProfileStore.Json))!.AsObject();
    legacyJson["default_plc"] = profile.Id;
    var legacy = System.Text.Json.JsonSerializer.Deserialize<Configuration>(legacyJson.ToJsonString(), ProfileStore.Json)!;
    legacy.Validate();
    Check(LaunchContract.Resolve(Array.Empty<string>(), legacy) is null && legacy.Profiles.Single().Id == profile.Id,
        "legacy default ignored while profiles preserved");
    Check(!System.Text.Json.JsonSerializer.Serialize(legacy, ProfileStore.Json).Contains("default_plc"), "retired local field not written");
    Check(LaunchContract.Resolve(new[] { "--plc", profile.Id }, c) == profile.Id, "shortcut resolves ID");
    Check(LaunchContract.Resolve(new[] { "--manager" }, c) is null, "manager override");
    Check(LaunchContract.ResolveHmiSettings(new[] { "--hmi-settings", profile.Id }, c) == profile.Id, "HMI gear selects exact profile");
    Check(LaunchContract.ResolveHmiSettings(new[] { "--plc", profile.Id }, c) is null, "normal HMI launch is not settings");
    Check(LaunchContract.ResolveHmiSettings(new[] { "--manager" }, c) is null, "manager launch is not settings");
    try { LaunchContract.ResolveHmiSettings(new[] { "--hmi-settings", "missing" }, c); throw new Exception("invalid settings ID accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: unknown settings ID rejected"); }
    try { LaunchContract.ResolveHmiSettings(new[] { "--hmi-settings" }, c); throw new Exception("missing settings ID accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: missing settings ID rejected"); }
    var loaded = store.Load().Profiles.Single();
    Check(loaded.Name == profile.Name && loaded.Port == 5900, "profile persistence");
    byte[] decoded = ProtectedData.Unprotect(loaded.ProtectedPassword!, null, DataProtectionScope.CurrentUser);
    try { Check(Encoding.UTF8.GetString(decoded) == "test-credential", "DPAPI roundtrip"); }
    finally { CryptographicOperations.ZeroMemory(decoded); }
    Check(!File.ReadAllText(Path.Combine(root, "profiles.json")).Contains("test-credential"), "plaintext absent from config");
    string export = Path.Combine(root, "export.json"); store.Export(export);
    Check(!File.ReadAllText(export).Contains(Convert.ToBase64String(profile.ProtectedPassword!)), "export excludes protected credential");
    var imported = store.Import(export);
    Check(imported.Profiles.Count == 2 && imported.Profiles[1].Id != profile.Id && imported.Profiles[1].ProtectedPassword is null, "import creates new ID without credential");
    const string transferPassword = "test-export-password-123";
    string secure = Path.Combine(root, "export.zvp");
    store.ExportEncrypted(secure, transferPassword);
    var encryptedBytes = File.ReadAllBytes(secure);
    Check(!Encoding.UTF8.GetString(encryptedBytes).Contains("test-credential"), "no plaintext in encrypted export");
    var before = store.Load().Profiles.Count;
    try { store.ImportEncrypted(secure, "wrong-export-password"); throw new Exception("wrong password accepted"); } catch (CryptographicException) { Console.WriteLine("PASS: wrong password rejected"); }
    Check(store.Load().Profiles.Count == before, "failed import leaves config unchanged");
    encryptedBytes[^1] ^= 1; string corrupt = Path.Combine(root, "corrupt.zvp"); File.WriteAllBytes(corrupt, encryptedBytes);
    try { store.ImportEncrypted(corrupt, transferPassword); throw new Exception("tampering accepted"); } catch (CryptographicException) { Console.WriteLine("PASS: tampering rejected"); }
    var secureImport = store.ImportEncrypted(secure, transferPassword);
    var restored = secureImport.Profiles.Skip(before).First();
    var secret = ProtectedData.Unprotect(restored.ProtectedPassword!, null, DataProtectionScope.CurrentUser);
    try { Check(Encoding.UTF8.GetString(secret) == "test-credential", "encrypted transfer re-protects password"); } finally { CryptographicOperations.ZeroMemory(secret); }
    var previous = store.Load(); store.Update(x => x with { Theme = "dark" });
    File.WriteAllText(Path.Combine(root, "profiles.json"), "{corrupted");
    Check(store.Load().Profiles.Count == previous.Profiles.Count && store.Load().Theme == previous.Theme, "recover last valid settings");
    store.Update(x => x with { Theme = "light" });
    Check(store.Load().Theme == "light", "recovered settings can be saved");
    try { LaunchContract.Resolve(new[] { "--plc", "missing" }, c); throw new Exception("invalid ID accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: missing ID rejected"); }
    try { (profile with { Port = 0 }).Validate(); throw new Exception("invalid port accepted"); } catch (InvalidDataException) { Console.WriteLine("PASS: invalid port rejected"); }
}
finally { Directory.Delete(root, true); }
