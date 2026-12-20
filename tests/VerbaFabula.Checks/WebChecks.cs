using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using VerbaFabula.Application;
using VerbaFabula.Core;
using VerbaFabula.Web;

internal static class WebChecks
{
    internal static async Task RunAsync(string root, string settings)
    {
        SessionUpdateChecks.Run();
        var english = WebLocalization.For("eng");
        Check(StateUpdates.Progress(english, new AppMessage("engine.checkingModels", ("current", 1), ("total", 3))) ==
            "Checking models… 1/3", "avanzamento pubblico della verifica modelli");
        Check(WebLocalization.For("vie") == english, "lingua del browser predefinita per cataloghi mancanti");
        Check(StateUpdates.Progress(english, new AppMessage("engine.translating", ("current", 2), ("total", 8))) ==
            "Translating the campaign… 2/8" &&
            StateUpdates.Progress(english, new AppMessage("engine.translating", ("current", "PRIVATO"), ("total", 8))) ==
            english.Text("web.client.busy"), "avanzamento traduzione con soli contatori pubblici");
        var store = new CampaignStore(settings, Path.Combine(root, "web-saves"));
        var runner = new ScriptedRunner();
        var creatorRunner = new CreatorTestRunner(runner);
        var session = new GameSessionManager(store, creatorRunner);
        await session.RefreshCatalogAsync();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        using var signed = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
        using var cert = X509CertificateLoader.LoadPkcs12(signed.Export(X509ContentType.Pkcs12), null,
            X509KeyStorageFlags.UserKeySet);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var uri = new Uri($"https://127.0.0.1:{port}");
        var clock = new Clock();
        string data = Path.Combine(root, "web-config");
        await CheckCommandHistoryAsync(session, data);
        await CheckGuideShutdownAsync();
        await using var server = new RemoteServer(session, data, new Editors(), clock);
        var allowed = true;
        Task StartAsync(RemoteServer host) => host.StartAsync(IPAddress.Loopback, port, "localhost", cert,
            ip => allowed && IPAddress.IsLoopback(ip));
        await StartAsync(server);
        HttpClient Client()
        {
            var handler = new HttpClientHandler
            {
                UseProxy = false,
                ServerCertificateCustomValidationCallback = (_, peer, _, _) => peer?.Thumbprint == cert.Thumbprint
            };
            var client = new HttpClient(handler) { BaseAddress = uri, Timeout = TimeSpan.FromSeconds(15) };
            client.DefaultRequestHeaders.Add("Origin", uri.GetLeftPart(UriPartial.Authority));
            client.DefaultRequestHeaders.Add("X-VerbaFabula", "1");
            return client;
        }
        using var tab = Client();
        using var other = Client();
        using (var unpaired = await tab.GetAsync("/api/state"))
        {
            var error = await unpaired.Content.ReadFromJsonAsync<JsonElement>();
            Check(unpaired.StatusCode == HttpStatusCode.Unauthorized &&
                error.GetProperty("messageCode").GetString() == "web.error.pairRequired" &&
                error.GetProperty("message").GetString() == "Pair this device on the PC.", "stato protetto");
        }
        Check((await tab.PostAsJsonAsync("/api/creator/read", new
        {
            editorId = Guid.NewGuid(), settingId = "high_fantasy", acquire = true
        })).StatusCode == HttpStatusCode.Unauthorized, "lettura bozza autorizzata");
        var index = await tab.GetStringAsync("/");
        Check(index.Contains("VerbaFabula") && index.Contains("<html lang=\"en\">") &&
            index.Contains("Pair your device") && index.Contains("Biographer") && !index.Contains("{{") &&
            (await tab.GetStringAsync("/palette.css")).Contains("--Ground: var(--NearBlack)"), "risorse embedded");
        var locale = await JsonAsync(await tab.GetAsync("/api/pairing/locale"));
        var chrome = locale.GetProperty("text");
        Check(locale.GetProperty("uiLanguage").GetString() == "en" &&
            chrome.GetProperty("web.ui.pairTitle").GetString() == "Pair your device" &&
            !chrome.TryGetProperty("engine.opening", out _) && !chrome.TryGetProperty("web.setup.heading", out _) &&
            !locale.GetRawText().Contains("Associa il dispositivo"), "solo testi browser della lingua PC");
        Check((await tab.GetAsync("/localization/spa.json")).StatusCode == HttpStatusCode.NotFound,
            "cataloghi i18n interni");
        Check((await tab.GetAsync("/languages/names.json")).StatusCode == HttpStatusCode.NotFound,
            "elenco delle lingue disponibile solo sul PC");
        Check((await JsonAsync(await tab.GetAsync("/api/pairing/locale?since=en"))).GetProperty("text").ValueKind ==
            JsonValueKind.Null, "testi non ritrasmessi a lingua invariata");
        Check((await JsonAsync(await tab.GetAsync("/manifest.webmanifest"))).GetProperty("lang").GetString() == "en",
            "lingua del manifest");
        foreach (var (code, tag) in new[] { ("ita", "it"), ("spa", "es"), ("fra", "fr"), ("deu", "de"),
            ("tur", "tr"), ("zho-hans", "zh-Hans"), ("jpn", "ja") })
        {
            session.SetLanguages(code, null);
            var current = session.Current;
            Check(current.UiLanguage == code && current.CampaignLanguage.Code == code,
                "codici interni della sessione " + code);
            var localizedPage = await tab.GetStringAsync("/");
            var active = await JsonAsync(await tab.GetAsync("/api/pairing/locale"));
            var heading = active.GetProperty("text").GetProperty("web.ui.pairTitle").GetString()!;
            var role = active.GetProperty("text").GetProperty("pg.role").GetString();
            Check(role == WebLocalization.For(code).Text("pg.role") &&
                WebUtility.HtmlDecode(localizedPage).Contains($"data-i18n=\"pg.role\">{role}</h2>") &&
                !localizedPage.Contains("pgCreator", StringComparison.OrdinalIgnoreCase), "nome pubblico del Biografo " + tag);
            var manifest = await JsonAsync(await tab.GetAsync("/manifest.webmanifest"));
            Check(localizedPage.Contains($"<html lang=\"{tag}\">") && !localizedPage.Contains("{{") &&
                WebUtility.HtmlDecode(localizedPage).Contains(heading) && heading != "Pair your device" &&
                active.GetProperty("uiLanguage").GetString() == tag && manifest.GetProperty("lang").GetString() == tag &&
                !active.GetProperty("text").TryGetProperty("remote.network", out _), "lingua web " + tag);
        }
        session.SetLanguages("eng", null);
        allowed = false;
        Check((await tab.GetAsync("/")).StatusCode == HttpStatusCode.Forbidden, "rete non ammessa");
        allowed = true;
        using (var bad = Client())
        {
            bad.DefaultRequestHeaders.Host = "altro.local";
            Check((await bad.GetAsync("/")).StatusCode == HttpStatusCode.Forbidden, "host");
            bad.DefaultRequestHeaders.Host = null;
            bad.DefaultRequestHeaders.Remove("Origin");
            bad.DefaultRequestHeaders.Add("Origin", "https://altro.local");
            Check((await bad.PostAsJsonAsync("/api/pairing/request", new { })).StatusCode == HttpStatusCode.Forbidden, "origine");
        }

        Task<HttpResponseMessage> PairAsync(HttpClient client, PairingCode code) =>
            client.PostAsJsonAsync("/api/pairing/request", new { code.Id, code.Code, name = "Tablet" });
        var caRequest = new CertificateRequest("CN=CA di prova", key, HashAlgorithmName.SHA256);
        caRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        using var ca = caRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(2));
        using var reserved = new TcpListener(IPAddress.Loopback, 0);
        reserved.Start();
        int setupPort = ((IPEndPoint)reserved.LocalEndpoint).Port;
        var direct = await server.BeginGuidedPairingAsync(ca.RawData, setupPort);
        Check(!direct.Guided && direct.QrUrl("https://verbafabula.local") ==
            $"https://verbafabula.local/#pair={direct.Id}", "porta occupata, QR HTTPS manuale");
        reserved.Stop();
        Check(RemoteServer.SetupPortFor(443) == 8080 && RemoteServer.SetupPortFor(8080) == 8081,
            "porta della guida distinta da HTTPS");
        using var setup = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
        Task<PairingCode> GuideAsync() => server.BeginGuidedPairingAsync(ca.RawData, setupPort);
        var guide = await GuideAsync();
        var url = new Uri(guide.QrUrl(uri.AbsoluteUri));
        Check(guide.Guided && url.Port == setupPort && url.Scheme == "http" &&
            url.Fragment == "#pair=" + guide.Id && !url.AbsolutePath.Contains(guide.Id) &&
            (guide.Expires - clock.GetUtcNow()).TotalMinutes is > 9 and <= 10,
            "QR temporaneo");
        var page = await setup.GetStringAsync(url);
        Check(page.Contains(uri.AbsoluteUri) && !page.Contains(guide.Id) && !page.Contains("<input") &&
            page.Contains("VerbaFabula-CA.crt") && page.Contains("SHA-256") &&
            page.Contains("Connect your device to the PC"), "guida senza credenziali");
        session.SetLanguages("spa", new("ita"));
        page = await setup.GetStringAsync(url);
        var guideLocale = await JsonAsync(await setup.GetAsync(new Uri(url, "locale")));
        Check(page.Contains("<html lang=\"es\">") && page.Contains("Conecta tu dispositivo al PC") &&
            guideLocale.GetProperty("uiLanguage").GetString() == "es" &&
            guideLocale.GetProperty("text").EnumerateObject().All(entry => entry.Name.StartsWith("web.setup.")) &&
            !guideLocale.GetRawText().Contains(guide.Id), "lingua PC sulla stessa guida HTTP");
        Check((await tab.GetStringAsync("/")).Contains("Vincula tu dispositivo") &&
            (await JsonAsync(await tab.GetAsync("/manifest.webmanifest"))).GetProperty("lang").GetString() == "es",
            "lingua PC prima dell’associazione HTTPS");
        session.SetLanguages("ita", new("ita"));
        var download = new Uri(url, "VerbaFabula-CA.crt");
        using (var response = await setup.GetAsync(download))
        {
            Check((await response.Content.ReadAsByteArrayAsync()).SequenceEqual(ca.RawData) &&
                response.Content.Headers.ContentDisposition?.DispositionType == "attachment" &&
                response.Headers.CacheControl?.NoStore == true && !response.Headers.Contains("Set-Cookie"),
                "solo certificato pubblico, senza cookie o cache");
        }
        foreach (var path in new[] { "/", "/api/state", "/api/events", "web.js", "autorita.dpapi", "/VerbaFabula-CA.crt" })
            Check((await setup.GetAsync(new Uri(url, path))).StatusCode == HttpStatusCode.NotFound, "guida isolata " + path);
        Check(!(await setup.PostAsJsonAsync(new Uri(url, "/api/pairing/request"), new { })).IsSuccessStatusCode,
            "associazione solo HTTPS");
        setup.DefaultRequestHeaders.Host = "non-valido.local:" + setupPort;
        Check(!(await setup.GetAsync(download)).IsSuccessStatusCode, "host guida non valido");
        setup.DefaultRequestHeaders.Host = null;
        allowed = false;
        Check(!(await setup.GetAsync(download)).IsSuccessStatusCode, "guida esterna alla sottorete");
        allowed = true;
        server.CancelPairing();
        await CheckClosedAsync(setup, download);
        var old = await GuideAsync();
        var replaced = old;
        old = await GuideAsync();
        Check(old.Guided && old.Id != replaced.Id && old.SetupPort == replaced.SetupPort,
            "sostituzione immediata della guida sulla stessa porta");
        await CheckClosedAsync(setup, new Uri(replaced.QrUrl(uri.AbsoluteUri)));
        Check(!(await setup.GetAsync(download)).IsSuccessStatusCode, "percorso della vecchia guida");
        var expired = new Uri(old.QrUrl(uri.AbsoluteUri));
        clock.Advance(TimeSpan.FromMinutes(11));
        await CheckClosedAsync(setup, expired);
        Check((await PairAsync(tab, old)).StatusCode == HttpStatusCode.Forbidden, "codice scaduto");
        old = await GuideAsync();
        for (int i = 0; i < 5; ++i) await PairAsync(tab, old with { Code = "errato" });
        Check(!server.PairingActive && (await PairAsync(tab, old)).StatusCode == HttpStatusCode.Forbidden, "limite tentativi");
        await CheckClosedAsync(setup, new Uri(old.QrUrl(uri.AbsoluteUri)));
        async Task AuthorizeAsync(HttpClient client)
        {
            var code = await GuideAsync();
            var ticket = (await JsonAsync(await PairAsync(client, code))).GetProperty("ticket").GetString()!;
            var claim = new { ticket };
            Check((await client.PostAsJsonAsync("/api/pairing/claim", claim)).StatusCode == HttpStatusCode.Accepted,
                "attesa approvazione desktop");
            server.Decide(ticket, true);
            await CheckClosedAsync(setup, new Uri(code.QrUrl(uri.AbsoluteUri)));
            var following = server.BeginPairing();
            var response = await client.PostAsJsonAsync("/api/pairing/claim", claim);
            Check(server.PairingActive && following.Id != code.Id, "ritiro durante una nuova associazione");
            server.CancelPairing();
            var cookie = response.Headers.GetValues("Set-Cookie").Single();
            Check(response.IsSuccessStatusCode && new[] { "secure", "httponly", "samesite=strict" }
                .All(part => cookie.Contains(part, StringComparison.OrdinalIgnoreCase)), "cookie protetto");
            Check(!(await File.ReadAllTextAsync(Path.Combine(data, "dispositivi.json"))).Contains(cookie.Split(';')[0].Split('=')[1]),
                "token non salvato in chiaro");
            Check((await client.PostAsJsonAsync("/api/pairing/claim", claim)).StatusCode == HttpStatusCode.Forbidden, "monouso");
        }
        await AuthorizeAsync(tab);
        await AuthorizeAsync(other);
        foreach (var path in new[] { "/api/campaigns/delete", "/wiki/privata/", "/prompts/comuni.md", "/api/settings" })
            Check((await tab.PostAsJsonAsync(path, new { })).StatusCode == HttpStatusCode.NotFound, "route esclusa " + path);
        var create = new { requestId = Guid.NewGuid(), operationId = session.Current.OperationId, settingId = "high_fantasy" };
        server.Paused = true;
        Check((await tab.PostAsJsonAsync("/api/campaigns/create", create)).StatusCode == HttpStatusCode.Conflict, "dialogo WPF");
        server.Paused = false;
        session.SetAgentAvailability(true, new AppMessage("agents.initialSaveFailed", ("provider", "OpenAI Codex")));
        var unsaved = await JsonAsync(await tab.GetAsync("/api/state"));
        Check(unsaved.GetProperty("agentsAvailable").GetBoolean() &&
            unsaved.GetProperty("agentNoticeCode").GetString() == "agents.initialSaveFailed:OpenAI Codex" &&
            unsaved.GetProperty("agentNotice").GetString()!.Contains("Puoi continuare a giocare con OpenAI Codex"),
            "avviso Web per il salvataggio iniziale impedito");
        session.SetAgentAvailability(true, new AppMessage("agents.providerFallback",
            ("preferred", "OpenAI Codex"), ("selected", "Claude Code")));
        var fallback = await JsonAsync(await tab.GetAsync("/api/state"));
        Check(fallback.GetProperty("agentNoticeCode").GetString() == "agents.providerFallback:Claude Code" &&
            fallback.GetProperty("agentNotice").GetString() ==
            "OpenAI Codex non è disponibile. VerbaFabula usa Claude Code. Per mantenere la scelta, premi Salva in Impostazioni → IA.",
            "avviso Web per il passaggio a Claude Code");
        session.SetAgentAvailability(false, new AppMessage("agents.providerFallback",
            ("preferred", "Claude Code"), ("selected", @"C:\Utenti\Riservato\bin\codex.exe")));
        var privateNotice = await JsonAsync(await tab.GetAsync("/api/state"));
        Check(privateNotice.GetProperty("agentNotice").GetString() == "Controlla le impostazioni IA sul PC." &&
            !privateNotice.GetRawText().Contains("Riservato"), "nessun percorso locale nell’avviso IA");
        session.SetAgentAvailability(false, new AppMessage("test.agentsUnavailable"));
        var disabled = await JsonAsync(await tab.GetAsync("/api/state"));
        Check(!disabled.GetProperty("canCreate").GetBoolean() && !disabled.GetProperty("agentsAvailable").GetBoolean() &&
            disabled.GetProperty("agentNoticeCode").GetString() == "web.status.agentSettings", "avviso IA nel catalogo");
        var blocked = create with { requestId = Guid.NewGuid() };
        await tab.PostAsJsonAsync("/api/campaigns/create", blocked);
        await WaitAsync(tab, blocked.requestId, "Rejected");
        Check(store.ListCampaigns().Count == 0 && session.Current.Campaign == null, "nessuna campagna senza CLI via Web");
        session.SetAgentAvailability(true);
        var enabled = await JsonAsync(await tab.GetAsync("/api/state?since=" + disabled.GetProperty("content").GetGuid()));
        Check(enabled.GetProperty("canCreate").GetBoolean() && enabled.GetProperty("agentsAvailable").GetBoolean() &&
            enabled.GetProperty("agentNotice").ValueKind == JsonValueKind.Null, "ripristino IA incrementale");
        var fantasy = enabled.GetProperty("content").GetGuid();
        session.SetLanguages("ita", new("ara"));
        var narrative = await JsonAsync(await tab.GetAsync("/api/state?since=" + fantasy));
        var narrativeCatalog = narrative.GetProperty("catalog");
        Check(!narrative.TryGetProperty("uiLanguage", out _) &&
            narrativeCatalog.GetProperty("campaignLanguage").GetString() == "arabo" &&
            narrativeCatalog.GetProperty("settings").EnumerateArray().Single(a =>
                a.GetProperty("id").GetString() == "high_fantasy").GetProperty("translationNeeded").GetBoolean(),
            "scelta narrativa del PC e avviso di traduzione");
        session.SetLanguages("eng", new("ara"));
        var translated = await JsonAsync(await tab.GetAsync("/api/state?since=" + narrative.GetProperty("content").GetGuid()));
        var englishEdition = SettingPackage.OpenVariant(Path.Combine(settings, "high_fantasy", "eng"), "eng");
        Check(translated.GetProperty("uiLanguage").GetString() == "en" &&
            translated.GetProperty("catalog").GetProperty("campaignLanguage").GetString() == "Arabic" &&
            translated.GetProperty("catalog").GetProperty("settings").EnumerateArray().Single(a =>
                a.GetProperty("id").GetString() == "high_fantasy").GetProperty("description").GetString() ==
                englishEdition.Description &&
            !translated.GetProperty("catalog").TryGetProperty("campaigns", out _), "anteprima ambientazione localizzata via delta");
        session.SetLanguages("ita", new("fra"));
        var french = await JsonAsync(await tab.GetAsync("/api/state"));
        var edition = french.GetProperty("catalog").GetProperty("settings").EnumerateArray()
            .Single(a => a.GetProperty("id").GetString() == "high_fantasy");
        var italianEdition = SettingPackage.OpenVariant(Path.Combine(settings, "high_fantasy", "ita"), "ita");
        Check(edition.GetProperty("title").GetString() == italianEdition.Title &&
            edition.GetProperty("description").GetString() == italianEdition.Description &&
            !edition.GetProperty("translationNeeded").GetBoolean() &&
            session.Current.Catalog.Settings.Single(a => a.Id == "high_fantasy").Language == "fra",
            "anteprima italiana e campagna francese già disponibile");
        session.SetLanguages("ita", new("ita"));
        Check((await tab.PostAsJsonAsync("/api/campaigns/create", new
        {
            requestId = Guid.NewGuid(), operationId = session.Current.OperationId, settingId = "high_fantasy",
            character = "Tentativo di saltare la bozza"
        })).StatusCode == HttpStatusCode.BadRequest, "creazione personalizzata precedente disabilitata");

        var openDraft = create with { requestId = Guid.NewGuid(), operationId = session.Current.OperationId };
        Check((await tab.PostAsJsonAsync("/api/creator/open", openDraft)).StatusCode == HttpStatusCode.Accepted,
            "preparazione bozza tramite Web");
        await WaitAsync(tab, openDraft.requestId, "Completed");
        Check(store.ListCampaigns().Count == 0, "nessuna campagna durante l'apertura della bozza");
        var owner = new { editorId = Guid.NewGuid(), create.settingId, acquire = true };
        var observer = owner with { editorId = Guid.NewGuid() };
        var ownerView = (await JsonAsync(await tab.PostAsJsonAsync("/api/creator/read", owner))).GetProperty("view");
        var observerView = (await JsonAsync(await tab.PostAsJsonAsync("/api/creator/read", observer))).GetProperty("view");
        var otherView = (await JsonAsync(await other.PostAsJsonAsync("/api/creator/read", owner))).GetProperty("view");
        Check(ownerView.GetProperty("editing").GetBoolean() && !observerView.GetProperty("editing").GetBoolean() &&
            !otherView.GetProperty("editing").GetBoolean(), "editor distinto per dispositivo e per scheda");
        var draftEdit = new
        {
            owner.editorId, draftId = ownerView.GetProperty("draftId").GetGuid(),
            revision = ownerView.GetProperty("revision").GetInt64(), action = "Save",
            text = "Una maga di nome Semira."
        };
        var foreignEdit = await JsonAsync(await other.PostAsJsonAsync("/api/creator/edit", draftEdit));
        Check(foreignEdit.GetProperty("error").ValueKind == JsonValueKind.String &&
            foreignEdit.GetProperty("errorCode").GetString() == "pg.readOnly", "errore localizzabile da altro dispositivo");
        var firstSave = await JsonAsync(await tab.PostAsJsonAsync("/api/creator/edit", draftEdit));
        Check(firstSave.GetProperty("view").GetProperty("text").GetString() == draftEdit.text, "salvataggio bozza dal browser");
        var staleSave = await JsonAsync(await tab.PostAsJsonAsync("/api/creator/edit", draftEdit with { text = "Testo obsoleto" }));
        Check(staleSave.GetProperty("error").ValueKind == JsonValueKind.String, "revisione obsoleta rifiutata");
        var send = new
        {
            draftEdit.editorId, draftEdit.draftId, draftEdit.text,
            revision = firstSave.GetProperty("view").GetProperty("revision").GetInt64(),
            action = "Send", message = "Aggiungi al passato il suo apprendistato."
        };
        var running = (await JsonAsync(await tab.PostAsJsonAsync("/api/creator/edit", send))).GetProperty("view");
        var runningId = running.GetProperty("requestId").GetGuid();
        await creatorRunner.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var duplicate = await JsonAsync(await tab.PostAsJsonAsync("/api/creator/edit", send));
        Check(duplicate.GetProperty("error").ValueKind == JsonValueKind.String, "invio duplicato escluso");
        await tab.PostAsJsonAsync("/api/creator/release", owner);
        var successor = (await JsonAsync(await other.PostAsJsonAsync("/api/creator/read", owner))).GetProperty("view");
        Check(successor.GetProperty("editing").GetBoolean() && successor.GetProperty("text").GetString() == draftEdit.text &&
            !successor.TryGetProperty("workspacePath", out _) && !successor.TryGetProperty("sessionId", out _),
            "passaggio del controllo senza esporre dati locali");
        Check((await tab.PostAsJsonAsync("/api/creator/edit", draftEdit)).StatusCode == HttpStatusCode.Conflict,
            "comando tardivo della scheda precedente");
        Check(successor.GetProperty("requestId").GetGuid() == runningId, "richiesta ancora attiva sul nuovo editor");
        var successorEdit = draftEdit with
        {
            revision = successor.GetProperty("revision").GetInt64(), text = "Una maga di nome Semira. Ha un mantello rosso."
        };
        var updatedDraft = (await JsonAsync(await other.PostAsJsonAsync("/api/creator/edit", successorEdit))).GetProperty("view");
        creatorRunner.Resume.TrySetResult();
        var ready = updatedDraft;
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
            while (!ready.GetProperty("ready").GetBoolean())
            {
                await Task.Delay(30, timeout.Token);
                ready = (await JsonAsync(await other.PostAsJsonAsync("/api/creator/read", owner, timeout.Token))).GetProperty("view");
            }
        var sync = new
        {
            successorEdit.editorId, successorEdit.draftId, successorEdit.text,
            revision = ready.GetProperty("revision").GetInt64(), action = "Sync", requestId = runningId
        };
        var merged = (await JsonAsync(await other.PostAsJsonAsync("/api/creator/edit", sync))).GetProperty("view");
        Check(merged.GetProperty("text").GetString() == "Un'apprendista maga di nome Semira. Ha un mantello rosso." &&
            merged.GetProperty("chat").GetArrayLength() == 2 &&
            !merged.GetRawText().Contains("sessione-cli-privata", StringComparison.Ordinal),
            "risposta applicata una volta dopo il passaggio, conservando il testo e oscurando la sessione CLI");
        await other.PostAsJsonAsync("/api/creator/release", owner);
        create = create with { operationId = session.Current.OperationId };
        await tab.PostAsJsonAsync("/api/campaigns/create", create);
        await WaitAsync(tab, create.requestId, "Completed");
        var id = session.Current.Campaign!.SessionId;
        var state = await tab.GetStringAsync("/api/state");
        var fullState = JsonSerializer.Deserialize<JsonElement>(state);
        var fullCatalog = fullState.GetProperty("catalog");
        Check(fullCatalog.GetProperty("campaignLanguage").GetString() == "italiano" &&
            !fullCatalog.GetProperty("settings").EnumerateArray().Single(a =>
                a.GetProperty("id").GetString() == "high_fantasy").GetProperty("translationNeeded").GetBoolean() &&
            fullState.GetProperty("campaign").GetProperty("scene").GetProperty("month").GetString() == "gennaio",
            "lingua del salvataggio e data gregoriana");
        var content = fullState.GetProperty("content").GetGuid();
        var desktop = session.ReadUpdate();
        Check(desktop.Cursor == content && desktop.IsFull, "cursore comune fra desktop e browser");
        var unchanged = await JsonAsync(await tab.GetAsync("/api/state?since=" + content));
        Check(unchanged.GetProperty("baseContent").GetGuid() == content &&
            unchanged.GetProperty("content").GetGuid() == content && !unchanged.TryGetProperty("campaign", out _),
            "cursore invariato con base esplicita");
        foreach (var query in new[] { "content=" + content, "since=" + Guid.NewGuid() })
        {
            var full = await JsonAsync(await tab.GetAsync("/api/state?" + query));
            Check(!full.TryGetProperty("baseContent", out _) && full.GetProperty("campaign").TryGetProperty("gameChat", out _),
                "stato completo per parametro ignorato o cursore sconosciuto");
        }
        Check(!state.Contains("SEGRETO") && !state.Contains("web-saves") && !state.Contains("WorkspacePath") &&
            !state.Contains("\"path\"") && !state.Contains("canDelete"), "snapshot pubblico");

        using var stream = await tab.GetStreamAsync("/api/events");
        using var reader = new StreamReader(stream);
        Check((await reader.ReadLineAsync())?.StartsWith("data: ") == true, "snapshot SSE");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.BeforeSceneOnce = () => { started.TrySetResult(); return resume.Task; };
        var act = new { sessionId = id, requestId = Guid.NewGuid(), operationId = session.Current.OperationId, message = "Osservo" };
        await tab.PostAsJsonAsync("/api/game/act", act);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var progress = await JsonAsync(await other.GetAsync("/api/state?since=" + content));
        Check(progress.GetProperty("baseContent").GetGuid() == content &&
            progress.GetProperty("operation").GetString() == "Act" &&
            progress.GetProperty("status").ValueKind == JsonValueKind.String &&
            !progress.TryGetProperty("campaign", out _) && !progress.TryGetProperty("catalog", out _),
            "avanzamento senza storico e catalogo");
        Check((await session.AdviseAsync(id, "domanda")).Outcome == CommandOutcome.Rejected, "invio contemporaneo");
        Check((await other.GetAsync("/api/results/" + act.requestId)).StatusCode == HttpStatusCode.NotFound, "esito privato");
        await reader.ReadLineAsync();
        Check((await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)))?.StartsWith("data: ") == true, "notifica SSE");
        stream.Dispose();
        await server.StopAsync();
        Check(session.Current.Operation == GameOperation.Act, "il turno sopravvive allo stop");
        resume.SetResult();
        await StartAsync(server);
        await WaitAsync(tab, act.requestId, "Completed");
        var updated = await JsonAsync(await tab.GetAsync("/api/state?since=" + content));
        var turn = updated.GetProperty("campaign");
        var appended = turn.GetProperty("gameChatAppend");
        var delta = session.ReadUpdate(desktop.Cursor);
        Check(delta.Cursor == updated.GetProperty("content").GetGuid() &&
            delta.GameChat.AppendFrom == appended.GetProperty("from").GetInt32() &&
            appended.GetProperty("items").GetArrayLength() == 2 && !turn.TryGetProperty("gameChat", out _) &&
            !turn.TryGetProperty("advisorChat", out _) && !updated.TryGetProperty("catalog", out _),
            "ripresa e corrispondenza della variazione tra sessione e API");
        var line = appended.GetProperty("items").EnumerateArray().First();
        Check(line.GetProperty("speaker").GetString() == "player" && line.GetProperty("text").GetString() == "Osservo",
            "ruolo stabile e contenuto originale");
        var second = await JsonAsync(await other.GetAsync("/api/state?since=" + progress.GetProperty("content").GetGuid()));
        Check(second.GetProperty("content").GetGuid() == delta.Cursor &&
            second.GetProperty("operation").ValueKind == JsonValueKind.Null &&
            second.GetProperty("campaign").GetProperty("gameChatAppend").GetRawText() == appended.GetRawText(),
            "due viste recuperano gli stessi messaggi da versioni diverse");
        await tab.PostAsJsonAsync("/api/game/act", act);
        var stale = act with { requestId = Guid.NewGuid() };
        await tab.PostAsJsonAsync("/api/game/act", stale);
        await WaitAsync(tab, stale.requestId, "Rejected");
        Check(session.Current.Campaign!.GameChat.Count(line => line.Text == "Osservo") == 1, "duplicato e comando tardivo");
        var advice = act with { requestId = Guid.NewGuid(), operationId = session.Current.OperationId, message = "Dove sono?" };
        await other.PostAsJsonAsync("/api/game/advise", advice);
        await WaitAsync(other, advice.requestId, "Completed");
        Check(session.Current.Campaign.AdvisorChat.Length > 0, "consulenza dal secondo dispositivo");
        var advised = await JsonAsync(await tab.GetAsync("/api/state?since=" + delta.Cursor));
        var adviceChanges = advised.GetProperty("campaign");
        Check(adviceChanges.EnumerateObject().Count() == 1 &&
            adviceChanges.GetProperty("advisorChatAppend").GetProperty("items").GetArrayLength() == 2,
            "la consulenza trasferisce solo lo scambio del Consulente");
        await session.ClearAdvisorChatAsync(id);
        var cleared = await JsonAsync(await tab.GetAsync("/api/state?since=" + advised.GetProperty("content").GetGuid()));
        Check(cleared.GetProperty("campaign").GetProperty("advisorChat").GetArrayLength() == 0 &&
            !cleared.GetProperty("canClearAdvisor").GetBoolean(), "svuotamento esplicito della consulenza");
        var cancelStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelResume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.BeforeSceneOnce = () => { cancelStarted.SetResult(); return cancelResume.Task; };
        var local = session.ActAsync(id, "Attendo");
        await cancelStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            var cancel = await other.PostAsJsonAsync("/api/game/cancel", new { operationId = session.Current.OperationId });
            cancel.EnsureSuccessStatusCode();
        }
        finally { cancelResume.SetResult(); }
        Check((await local).Outcome == CommandOutcome.Cancelled, "annullamento dal tablet di un turno desktop");
        var open = new { sessionId = id, editorId = Guid.NewGuid() };
        var article = await JsonAsync(await tab.PostAsJsonAsync("/api/notes/open", open));
        Check(article.GetProperty("editing").GetBoolean(), "editor");
        var notesContent = session.ReadUpdate().Cursor;
        using (var languageStream = await tab.GetStreamAsync("/api/events"))
        using (var languageReader = new StreamReader(languageStream))
        {
            Check((await languageReader.ReadLineAsync())?.StartsWith("data: ") == true, "versione prima della lingua");
            await languageReader.ReadLineAsync();
            session.SetLanguages("spa", new("ita"));
            Check((await languageReader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)))?.StartsWith("data: ") == true,
                "notifica SSE della nuova lingua");
        }
        var notesLocale = await JsonAsync(await tab.GetAsync("/api/state?since=" + notesContent));
        var localizedScene = notesLocale.GetProperty("campaign");
        Check(notesLocale.GetProperty("uiLanguage").GetString() == "es" &&
            notesLocale.GetProperty("notes").GetProperty("statusCode").GetString() == "notes.personal" &&
            !notesLocale.GetProperty("notes").TryGetProperty("revision", out _) &&
            localizedScene.EnumerateObject().Count() == 1 &&
            localizedScene.GetProperty("scene").GetProperty("month").GetString() == "enero",
            "lingua delle note e data gregoriana senza cambiare revisione o cronologia");
        Check(!(await JsonAsync(await other.PostAsJsonAsync("/api/notes/open", open))).GetProperty("editing").GetBoolean(), "esclusiva");
        var update = new { open.sessionId, open.editorId, leaseId = article.GetProperty("leaseId").GetGuid(), sequence = 1,
            document = new[] { new NoteParagraph("bullet", [new("APPUNTO-RISERVATO", true)]) } };
        var excessive = update with { document = new[] { new NoteParagraph(null, [new(new string('\n', 30001))]) } };
        Check((await tab.PostAsJsonAsync("/api/notes/update", excessive)).StatusCode == HttpStatusCode.BadRequest,
            "limite degli elementi anche per a capo nello stesso segmento");
        (await tab.PostAsJsonAsync("/api/notes/update", update)).EnsureSuccessStatusCode();
        Check((await tab.PostAsJsonAsync("/api/notes/update", update)).StatusCode == HttpStatusCode.Conflict, "revisione obsoleta");
        (await tab.PostAsJsonAsync("/api/notes/flush", update)).EnsureSuccessStatusCode();
        Check(!(await tab.GetStringAsync("/api/state")).Contains("APPUNTO-RISERVATO"), "privacy note");
        clock.Advance(TimeSpan.FromSeconds(61));
        var next = await JsonAsync(await other.PostAsJsonAsync("/api/notes/open", open));
        Check(next.GetProperty("editing").GetBoolean() && next.ToString().Contains("APPUNTO-RISERVATO"), "rilascio alla scadenza");
        var release = new { open.sessionId, open.editorId, leaseId = next.GetProperty("leaseId").GetGuid() };
        (await other.PostAsJsonAsync("/api/notes/release", release)).EnsureSuccessStatusCode();
        (await tab.PostAsJsonAsync("/api/notes/open", open)).EnsureSuccessStatusCode();
        Check((await tab.PostAsJsonAsync("/api/notes/update", update)).StatusCode == HttpStatusCode.Conflict,
            "aggiornamento tardivo dopo riapertura");
        using var revoked = await tab.GetStreamAsync("/api/events");
        server.Revoke(server.Devices.First(d => d.Connected).Id);
        try { await revoked.CopyToAsync(Stream.Null).WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (IOException) { /* An aborted HTTP stream also signifies immediate revocation. */ }
        Check((await tab.GetAsync("/api/state")).StatusCode == HttpStatusCode.Unauthorized &&
            (await other.GetAsync("/api/state")).IsSuccessStatusCode, "revoca selettiva");
        Check((await JsonAsync(await other.PostAsJsonAsync("/api/notes/open", open))).GetProperty("editing").GetBoolean(),
            "revoca libera l’editor alla richiesta successiva");
        await server.StopAsync();
        await using var restarted = new RemoteServer(session, data, new Editors(), clock);
        await StartAsync(restarted);
        Check((await other.GetAsync("/api/state")).IsSuccessStatusCode, "dispositivo ricordato");
        var leave = new { sessionId = id, requestId = Guid.NewGuid(), operationId = session.Current.OperationId };
        await other.PostAsJsonAsync("/api/campaigns/leave", leave);
        await WaitAsync(other, leave.requestId, "Completed");
        var savedCatalog = (await JsonAsync(await other.GetAsync("/api/state"))).GetProperty("catalog");
        Check(savedCatalog.GetProperty("campaigns").EnumerateArray().Single().GetProperty("language").GetString() == "italiano",
            "lingua del salvataggio dopo il ritorno al catalogo");
        var load = new { selection = session.Current.Catalog.Campaigns.Single().Selection, requestId = Guid.NewGuid(),
            operationId = session.Current.OperationId };
        await other.PostAsJsonAsync("/api/campaigns/load", load);
        await WaitAsync(other, load.requestId, "Completed");
        Check(session.Current.Campaign is { } reopened && reopened.SessionId != id, "nuova apertura dal browser");
        clock.Advance(TimeSpan.FromMinutes(2));
        var last = await restarted.BeginGuidedPairingAsync(ca.RawData, setupPort);
        await restarted.StopAsync();
        await CheckClosedAsync(setup, new Uri(last.QrUrl(uri.AbsoluteUri)));
        await StartAsync(server);
        using var recent = Client();
        await AuthorizeAsync(recent);
        // The older cookie expires while its lease is still fresh.
        var expires = JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(Path.Combine(data, "dispositivi.json")))
            .EnumerateArray().Min(d => d.GetProperty("Expires").GetDateTimeOffset());
        clock.Advance(expires - clock.GetUtcNow() - TimeSpan.FromSeconds(15));
        var finalOpen = open with { sessionId = session.Current.Campaign!.SessionId };
        Check((await JsonAsync(await other.PostAsJsonAsync("/api/notes/open", finalOpen))).GetProperty("editing").GetBoolean(),
            "esclusiva poco prima della scadenza del dispositivo");
        clock.Advance(TimeSpan.FromSeconds(16));
        Check((await JsonAsync(await recent.PostAsJsonAsync("/api/notes/open", finalOpen))).GetProperty("editing").GetBoolean()
            && (await other.GetAsync("/api/state")).StatusCode == HttpStatusCode.Unauthorized,
            "credenziale scaduta con esclusiva ancora fresca");
        var finalLeave = leave with { sessionId = finalOpen.sessionId, requestId = Guid.NewGuid(),
            operationId = session.Current.OperationId };
        await recent.PostAsJsonAsync("/api/campaigns/leave", finalLeave);
        await WaitAsync(recent, finalLeave.requestId, "Completed");
        var finalDraft = (await JsonAsync(await recent.PostAsJsonAsync("/api/creator/read", owner))).GetProperty("view");
        Check(finalDraft.GetProperty("editing").GetBoolean(), "la creazione predefinita conserva la bozza");
        creatorRunner.HoldNext();
        var finalSend = send with { revision = finalDraft.GetProperty("revision").GetInt64(),
            text = finalDraft.GetProperty("text").GetString()! };
        var finalRequest = (await JsonAsync(await recent.PostAsJsonAsync("/api/creator/edit", finalSend))).GetProperty("view");
        await creatorRunner.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var createFromDraft = new
        {
            owner.editorId, draftId = finalRequest.GetProperty("draftId").GetGuid(),
            revision = finalRequest.GetProperty("revision").GetInt64(), action = "Save",
            operationId = session.Current.OperationId, commandId = Guid.NewGuid(), requestId = (Guid?)null,
            text = finalSend.text + " Porta un anello di rame."
        };
        await recent.PostAsJsonAsync("/api/creator/create", createFromDraft);
        await WaitAsync(recent, createFromDraft.commandId, "Rejected");
        var confirmed = createFromDraft with { commandId = Guid.NewGuid(), operationId = session.Current.OperationId,
            requestId = finalRequest.GetProperty("requestId").GetGuid() };
        for (int attempt = 0; attempt < 2; attempt++)
            Check((await recent.PostAsJsonAsync("/api/creator/create", confirmed)).StatusCode == HttpStatusCode.Accepted,
                "conferma ripetuta deduplicata");
        await WaitAsync(recent, confirmed.commandId, "Completed");
        Check(store.ListCampaigns().Count == 2 &&
            (string?)runner.LastCharacterContext!["characterInput"] == confirmed.text,
            "una sola campagna creata con il testo confermato");
        await server.StopAsync();
        await session.ShutdownAsync();
        Console.WriteLine("OK server HTTPS, associazione, revoca, SSE, concorrenza, note e isolamento.");
    }

    private static async Task CheckGuideShutdownAsync()
    {
        int disposed = 0;
        foreach (Exception error in new Exception[] { new OperationCanceledException(), new IOException() })
        {
            await RemoteServer.ShutdownSetupAsync(() => Task.FromException(error), () =>
            {
                disposed++;
                return ValueTask.FromException(new IOException());
            });
        }
        Check(disposed == 2, "arresto e dispose falliti della guida non bloccano le attese");
    }

    private static async Task CheckCommandHistoryAsync(IGameSession session, string data)
    {
        await using var history = new RemoteServer(session, data, new Editors());
        var checkId = Guid.NewGuid();
        var failure = AppMessage.Join(new("agents.checkPlan", ("role", "Author")),
            new("agents.checkPlan", ("role", "PRIVATO")), new("agents.requestFailed", ("provider", "PRIVATO")));
        history.Submit("check", checkId, () => true, () => Task.FromResult(new CommandResult(CommandOutcome.Failed, failure)));
        var checkResult = (IValueHttpResult)history.Result("check", checkId);
        var safe = JsonSerializer.SerializeToElement(checkResult.Value).GetProperty("message").GetString()!;
        Check(safe.Contains(WebLocalization.For(session.Current.UiLanguage).Text("settings.ai.author")) &&
            !safe.Contains("PRIVATO") && !safe.Contains("{role}"), "ruolo pubblico senza dettagli del provider");
        var ids = Enumerable.Range(0, 514).Select(_ => Guid.NewGuid()).ToArray();
        static int Status(IResult result) => ((IStatusCodeHttpResult)result).StatusCode ?? 200;
        int Read(int index) => Status(history.Result("A", ids[index]));
        var done = Task.FromResult(new CommandResult(CommandOutcome.Completed));
        int calls = 0;
        int Submit(int index, Task<CommandResult> task) =>
            Status(history.Submit("A", ids[index], () => true, () => { calls++; return task; }));
        foreach (int i in Enumerable.Range(0, ids.Length))
            Check(Submit(i, done) == 202, "ammissione");
        Check(Read(0) == 404 && Read(1) == 404 && Enumerable.Range(2, 512).All(i => Read(i) == 200),
            "512 esiti recenti dopo 514 richieste");
        Check(Submit(513, done) == 202 && calls == 514 && Status(history.Result("B", ids[513])) == 404,
            "duplicato senza riesecuzione ed esito privato");

        var slow = new TaskCompletionSource<CommandResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rest = new TaskCompletionSource<CommandResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        ids = ids.Select(_ => Guid.NewGuid()).ToArray();
        Submit(0, slow.Task);
        Submit(1, done);
        for (int i = 2; i < 512; i++) Submit(i, rest.Task);
        slow.SetResult(await done);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (Read(0) == 202) await Task.Delay(1, timeout.Token);
        Submit(512, rest.Task);
        Check(Read(1) == 404 && Read(0) == 200 && Read(2) == 202, "rimozione in ordine di completamento");
        Submit(513, rest.Task);
        int before = calls;
        Check(Submit(0, done) == 429 && calls == before && Read(0) == 404, "saturazione senza esecuzione");
        rest.SetResult(await done);
        while (Read(2) == 202) await Task.Delay(1, timeout.Token);
        Check(Submit(0, done) == 202, "ripresa dopo saturazione");
    }

    private static async Task CheckClosedAsync(HttpClient client, Uri path)
    {
        try
        {
            using var response = await client.GetAsync(path);
            Check(!response.IsSuccessStatusCode, "chiusura guida temporanea");
        }
        catch (HttpRequestException) { /* The listener has already released the port. */ }
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task WaitAsync(HttpClient tab, Guid id, string expected)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (true)
        {
            using var response = await tab.GetAsync("/api/results/" + id, timeout.Token);
            if (response.StatusCode == HttpStatusCode.Accepted) { await Task.Delay(30, timeout.Token); continue; }
            Check((await JsonAsync(response)).GetProperty("outcome").GetString() == expected, expected);
            return;
        }
    }

    private sealed class CreatorTestRunner(ScriptedRunner fallback) : IAgentRunner
    {
        internal TaskCompletionSource Started { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Resume { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void HoldNext()
        {
            Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public async Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
        {
            if (request.Role != AgentRole.PgCreator) return await fallback.RunAsync(request, ct);
            Started.TrySetResult();
            await Resume.Task.WaitAsync(ct);
            return new(JsonSerializer.Serialize(new
            {
                message = "Ha studiato nella Torre.",
                description = "Un'apprendista maga di nome Semira."
            }), new AgentSession("sessione-cli-privata"));
        }
    }

    private sealed class Clock : TimeProvider
    {
        private TimeSpan offset;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + offset;
        public void Advance(TimeSpan duration) => offset += duration;
    }

    private sealed class Editors : IRemoteNotes
    {
        public IRemoteEditor CreateEditor() => new TestEditor();
    }

    private sealed class TestEditor : IRemoteEditor
    {
        public NoteParagraph[] Document { get; private set; } = [];
        public bool ReadOnly { get; private set; }
        public event EventHandler? Changed;
        public Task InvokeAsync(Func<Task> action) => action();
        public void SetReadOnly(bool value) => ReadOnly = value;
        public void Replace(NoteParagraph[] document) { Document = document; Changed?.Invoke(this, EventArgs.Empty); }
        public void LoadDocument(byte[]? rtf) => Document = rtf == null ? [] : JsonSerializer.Deserialize<NoteParagraph[]>(rtf)!;
        public byte[] CaptureDocument() => JsonSerializer.SerializeToUtf8Bytes(Document);
        public NotesDecision ResolveSaveError(AppMessage? details) => NotesDecision.Stay;
    }

    private static void Check(bool ok, string test)
    {
        if (!ok) throw new InvalidOperationException("Web: " + test);
    }
}
