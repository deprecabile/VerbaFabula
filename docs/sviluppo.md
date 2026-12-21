# Sviluppo e verifiche

VerbaFabula è un'applicazione WPF per Windows con server HTTPS facoltativo integrato. Per sviluppare e creare il pacchetto servono Windows, PowerShell e .NET 11 SDK. Il gioco richiede `codex.exe`, `agy.exe` o `claude.exe` sul PC e una sessione autenticata.

## Compilare e avviare

Esegui questi comandi dalla radice del repository.

```powershell
dotnet build VerbaFabula.slnx -c Release
dotnet run --project src/VerbaFabula.Desktop
```

Per creare la release Windows x64 con le sole ambientazioni ufficiali usa lo script di distribuzione.

```powershell
.\build_release.ps1 --publicOnly
```

Lo script crea la cartella giocabile `release\verba_fabula\` e l'archivio `release\verba_fabula.zip`. Il pacchetto include il runtime .NET. Accanto a `VerbaFabula.exe` trovi tre DLL di supporto per WPF, le cartelle `ambientazioni\` e `prompts\`, i file `agenti.settings.json` e `gioco.settings.json`, il manuale in inglese (`manual.md`) e in italiano (`manual.it.md`) e la licenza `LICENSE`. Estrai l'intero ZIP per avviare il gioco con questi contenuti.

Con `IncludeNativeLibrariesForSelfExtract` il runtime carica in memoria gli assembly gestiti incorporati ed estrae nella cache solo le librerie native incluse nel pacchetto eseguibile. Windows deve caricare da disco il componente misto `DirectWriteForwarder.dll` insieme a `ijwhost.dll` e `vcruntime140_cor3.dll`. Il progetto Desktop pubblica questi tre file accanto all’eseguibile e lo script ne verifica la presenza.

Il progetto Web usa il framework condiviso `Microsoft.AspNetCore.App`, incluso nella pubblicazione autonoma. HTML, CSS, moduli JavaScript, manifest e icone in `src/VerbaFabula.Web/Assets/` sono risorse incorporate. Ricompila dopo ogni modifica. Il server ricava `/palette.css` dalla stessa `Theme/Palette.xaml` di WPF. Il frontend usa esclusivamente le API del browser. Il Desktop ripristina tramite NuGet `QRCoder` per produrre i codici QR in locale e include la licenza nell'assembly.

Per ogni lingua di `localization/languages.json` includi la stessa voce in `NarrativeLanguage` in `Directory.Build.props`, i [materiali di sistema](prompt.md) e una variante completa di ciascuna [ambientazione ufficiale](ambientazioni.md). Per `high_fantasy` la fonte editoriale è l’italiano. Verifica prima l’inglese confrontandolo con l’originale, poi traduci dall’inglese revisionato nelle altre sei lingue. Prima della distribuzione controlla struttura, lessico, file privati e pubblici, nomi, collegamenti e argomenti dei messaggi.

Durante `--verify-install` il gioco verifica i prompt e i termini di ogni lingua, le ambientazioni, le risorse web e la generazione del QR senza aprire porte sulla LAN. Controlla che l'archivio distribuito sia privo di cartelle web esterne, impostazioni personali, credenziali e certificati.

Senza `--publicOnly`, lo script include anche le ambientazioni personali presenti nel catalogo. Se la cartella di una release precedente contiene file aggiunti a mano sotto `ambientazioni/` o `prompts/`, la pubblicazione pubblica si interrompe prima di sostituirla. Conserva questi file fuori dalla cartella di distribuzione.

Usa `--testOnly` per compilare e verificare, `--skipZip` per preparare la cartella senza archivio e `--help` per l’elenco delle opzioni. `--skipTest` salta i controlli offline e il collaudo di installazione. Se la compilazione o la verifica falliscono, la release precedente resta disponibile.

## Configurazione IA

Per ogni provider il gioco cerca il profilo completo, in ordine di precedenza, tra le preferenze personali in `%LOCALAPPDATA%\VerbaFabula\agenti.json`, la configurazione locale `agenti.settings.local.json` e infine [i valori distribuiti](../agenti.settings.json). I percorsi relativi degli eseguibili si risolvono rispetto al file che li contiene. Un percorso esplicito deve puntare a un file esistente. Quando manca l’estensione, il gioco aggiunge `.exe` durante la ricerca. Per un nome semplice controlla nell’ordine il PATH del processo, dell’utente e del sistema, saltando le directory duplicate. Per gli eseguibili standard verifica poi `%USERPROFILE%\.gemini\bin\agy.exe` e `%LOCALAPPDATA%\Programs\OpenAI\Codex\bin\codex.exe`, ciascuno per il proprio provider. Per Claude Code verifica anche `%USERPROFILE%\.local\bin\claude.exe`.

`CliRegistry` ordina i provider, associa ciascun profilo al catalogo e al runner e definisce le cartelle di installazione. `AgentPreferencesStore.Discover()` viene chiamato all’avvio e all’apertura di **Impostazioni → IA**. Conserva in memoria i percorsi assoluti risolti per il catalogo e i turni. La presenza del file non certifica l’accesso o la compatibilità della versione. La rimozione successiva di una CLI genera un errore di avvio e richiede di riaprire le impostazioni.

In assenza di `agenti.json`, `Discover()` seleziona la prima CLI rilevata nell’ordine dei profili distribuiti in `agenti.settings.json`, inizialmente Antigravity, Codex, Claude Code. Il campo `active` non determina la scelta iniziale. Il rilevamento rispetta le personalizzazioni locali dei profili e salva automaticamente la preferenza con i modelli del momento. Senza CLI non crea il file e mostra le indicazioni. Se la scrittura fallisce, il gioco resta utilizzabile con un avviso e ritenta al prossimo avvio. Il giocatore può anche premere **Salva**.

Se `agenti.json` esiste già, il rilevamento pubblica un’istantanea immutabile e lascia intatto il file. Se il provider preferito manca, il gioco usa temporaneamente il primo disponibile in ordine di registrazione. Il recupero dei file danneggiati resta invariato. I profili mancanti si ereditano dai livelli successivi senza riscrivere il file personale. I profili presenti ma malformati e le proprietà sconosciute restano errori. I profili sono indicizzati per identificativo in memoria e mantengono le proprietà JSON della versione 0.1.1. Solo `IGameSessionHost` consente di impostare la disponibilità IA. La sessione condivisa usa questa informazione per ammettere i comandi e rinviare la revisione automatica della wiki al caricamento. Il browser riceve solo lo stato pubblico e l’avviso, senza percorsi locali.

Per personalizzare i valori iniziali, copia il file distribuito nel file locale. Mantieni `active`, tutti i profili registrati, un eseguibile e un timeout fra 1 e 86400 secondi per profilo, oltre a tutti e sei i ruoli. Un oggetto vuoto per un ruolo usa le scelte della CLI. I file locali restano fuori dallo ZIP. Le configurazioni precedenti specifiche di Codex non vengono importate. Riporta a mano eventuali personalizzazioni nel nuovo profilo.

I tre profili distribuiti specificano modello e livello di ragionamento per ciascun ruolo in `agenti.settings.json`. I cataloghi vengono letti a runtime per verificare la disponibilità delle scelte, senza sovrascriverle. Le preferenze personali già salvate prevalgono sui valori distribuiti.

## CI e release su GitHub

Su ogni push a un ramo e su ogni pull request, il [workflow CI](../.github/workflows/ci.yml) parte da un checkout pulito su `windows-latest` con .NET 11 stabile. Il job **Build e controlli offline** ripristina le dipendenze con la cache NuGet, compila in Release trattando gli avvisi come errori ed esegue la suite offline escludendo esplicitamente le prove `Live`. Il job verifica subito che `git ls-files --deleted` sia vuoto e pubblica il report TRX come artefatto `controlli-offline` anche in caso di test falliti. Le prove live e il benchmark restano manuali. Se `git status --porcelain --untracked-files=all` segnala modifiche, eliminazioni o file non tracciati, il job elenca i percorsi e fallisce.

Per integrare modifiche in `main`, i collaboratori devono aprire una pull request, aggiornare il ramo rispetto a `main` e superare **Build e controlli offline**. Gli amministratori possono continuare a fare push diretti su `main`. In quel caso la CI verifica il commit dopo il push.

Per preparare una versione, attendi che la CI su `main` sia verde, crea un tag annotato sul commit verificato e invia solo quel tag. Sostituisci `0.1.0` con la nuova versione.

```powershell
git tag -a 0.1.0 -m "VerbaFabula 0.1.0"
git push origin refs/tags/0.1.0
```

Al push di un tag, **Verifica CI su main** cerca tramite l’API di GitHub Actions un’esecuzione di `ci.yml` conclusa con successo per un push su `main` con lo stesso SHA del commit. Se la trova, registra il collegamento nel log e salta **Build e controlli offline** sul tag. Se manca una conferma, anche in caso di errore dell’API, il workflow esegue i controlli completi sul tag e procede solo se superati.

In entrambi i casi **Pacchetto Windows** esegue `.\build_release.ps1 --publicOnly --skipOfflineTests`. Lo script pubblica l'applicazione per Windows x64, controlla i contenuti, estrae lo ZIP e avvia `VerbaFabula.exe --verify-install` dalla cartella estratta. In locale usa `--publicOnly` da solo per eseguire anche i test offline.

Il job allega `verba_fabula.zip` a una release in bozza. Una nuova esecuzione può sostituire lo ZIP della bozza. Se la release è già pubblicata, il job si ferma. Confronta l'hash SHA-256 dello ZIP con quello nel log del job e pubblica la bozza manualmente da GitHub Releases.

## Versione e aggiornamenti

La libreria `VerbaFabula.Updates` è indipendente e viene referenziata solo da Desktop e Checks. In locale la versione è DEV con il commit, se disponibile. Anche `.\build_release.ps1 --skipTest --skipZip` produce una build DEV senza controlli o azioni aggiornamento.

Nel workflow di release, solo lo step di creazione del pacchetto riceve il tag X.Y.Z tramite `VERBAFABULA_RELEASE_VERSION`. Il workflow verifica l’eseguibile prima di creare la bozza. Lo script non richiede nuovi parametri. Il controllo anonimo di `deprecabile/VerbaFabula` usa l’endpoint delle release latest con timeout di cinque secondi.

## Controlli

Il progetto `VerbaFabula.Checks` usa MSTest 4.5.3. Il file `global.json` seleziona Microsoft.Testing.Platform per `dotnet test`. Esegui i comandi dalla radice del repository. Senza `VERBAFABULA_LIVE` si eseguono soltanto i test offline.

```powershell
dotnet test
dotnet test --filter "TestCategory=Store"
dotnet test --filter "TestCategory=Engine"
dotnet test --report-trx
```

Per escludere sempre le prove live usa `dotnet test --filter "TestCategory!=Live"`. La CI e lo script di release applicano questo filtro, richiedono almeno 29 test e scrivono il report in `TestResults/`.

Ogni test riceve una directory temporanea distinta, eliminata anche in caso di errore. La fixture condivisa cerca `VerbaFabula.slnx` risalendo dalla directory dell’eseguibile e ricava il percorso di `ambientazioni/`. I test sono sequenziali perché alcune prove modificano l’ambiente del processo. La compilazione copia `VerbaFabula.FakeCli` e le sue dipendenze in `FakeCli/` accanto ai test. Se manca l’eseguibile simulato, i test interessati falliscono.

I controlli offline usano campagne temporanee e simulano i tre provider. Il test di isolamento apre tre partite in due ambientazioni, verifica la cartella effettiva del processo e i documenti di ogni ruolo e riapre le partite in ordine inverso. Verifica anche che un identificatore di conversazione di un’altra partita o fase venga scartato. I controlli incrementali esercitano salvataggi e viste con campagne sintetiche di 500 pagine, verificando aggiornamenti e recupero dei contenuti senza usare date dei file per saltare confronti.

Lo stato usa la cartella stabile `stato/`. Le scritture registrano le operazioni confermate in `.transazione/confermata.json` e archiviano i nuovi contenuti in `.transazione/dati/` solo quando necessari. Diagnosi e strumenti di recupero devono preservare questi dati. I blocchi della campagna coordinano gli aggiornamenti. Il motore rimanda la sostituzione dei soli file occupati e applica i metadati per ultimi. Le viste persistenti dei ruoli sono sotto la cartella sorella `workspace/` e restano fino all’eliminazione della campagna. `workspace.txt` nella radice della campagna contiene la chiave informativa della vista e si rigenera dopo uno spostamento.

`DiagnosticsChecks` verifica la classificazione e i messaggi, inclusi i dati strutturati ambigui o malformati. `CatalogChecks` copre gli errori del catalogo. `ProviderChecks`, `ClaudeCodeChecks` e `SwitchingChecks` simulano le CLI per verificare anche timeout, annullamento, risposte parziali e il singolo tentativo di recupero della sessione GM. Nessuna di queste prove invia richieste a un modello.

Con `dotnet test --filter "TestCategory=ModelChecks"` puoi isolare le prove offline della verifica prima della creazione. Le tre CLI simulate controllano la domanda, il livello minimo e l’assenza di dati di gioco. Le prove coprono modelli condivisi, alias e versione esplicita, rifiuto dell’Autore, esclusione del Traduttore con cache valida e assenza di partite incomplete. Nelle prove live che creano campagne considera anche una breve richiesta per ciascun modello distinto.

Nelle prove locali un’opzione sconosciuta o un valore mancante hanno restituito `2` sia con `codex exec` 0.175.0 sia con `agy` 1.5.28. Il catalogo illustra perché le associazioni vanno verificate per singolo comando. Un’opzione sconosciuta ha dato `2` con `codex debug models` e `1` con `agy models`. Quest’ultimo codice ha anche altre cause e resta generico.

`GameSessionChecks` verifica la sessione condivisa tra due osservatori, il rifiuto degli invii concorrenti, il recupero dei turni interrotti e il rilascio dei blocchi. `SessionNotesChecks` prova l'accesso in sola lettura, il passaggio dell'editor e il recupero dopo errori di lettura o scrittura.

### Accesso remoto

La suite offline include `WebChecks`. Per eseguire solo le prove HTTPS usa il comando seguente.

```powershell
dotnet test --filter "TestCategory=Web"
```

La prova avvia Kestrel su `127.0.0.1` con porta temporanea e certificato di test. Più client HTTP simulano i browser. Vengono controllati l'accesso alla rete e alle API, il riuso della porta della guida QR, le autorizzazioni, la revoca, gli eventi SSE, gli invii duplicati o concorrenti, la continuità del turno all'arresto del server e la scadenza dell'esclusiva delle note. Le prove isolate coprono anche i guasti di arresto della guida e la saturazione delle 512 richieste. Le campagne sono temporanee e i provider simulati.

Con Node.js 24 si possono eseguire i test del browser senza installare pacchetti. Il primo comando usa un DOM simulato. Il secondo esegue Chrome in modalità headless con una partita sintetica su loopback. Adatta il percorso a Chrome o Edge installato sul PC.

```powershell
node --test tests/web/editor.test.mjs
node tests/web/browser.mjs 'C:\Program Files\Google\Chrome\Application\chrome.exe'
```

Il controllo in Chrome prova le due chat a 568×320, 640×360, 844×390 e 390×844, la ricerca, la riduzione dello spazio disponibile con la tastiera e la vista a due pannelli a 1200×720. Simula anche un errore di salvataggio durante l’uscita e controlla che la bozza rimanga disponibile dopo il ripristino della pagina. Il test su un dispositivo fisico resta separato.

`SessionUpdateChecks` confronta i byte del JSON completo con quelli dell'aggiornamento di un turno dopo 500 turni sintetici. La misura riguarda il corpo della risposta, senza intestazioni HTTP o traffico SSE. Le prove verificano anche il recupero da versioni diverse, lo svuotamento seguito da nuove consulenze, la riscrittura dello storico, i cursori scaduti e la riapertura della partita. I controlli WPF verificano che le raccolte delle chat, i filtri, la bozza e le sezioni invariate della scheda restino disponibili durante gli aggiornamenti.

Il programma [WpfChecks](#reattività-wpf) aggiunge i controlli sulla finestra **Accesso remoto**, sul QR, sulla sottorete e sui pacchetti mDNS sintetici. Genera una CA temporanea e verifica con un elenco di radici di test la catena, i nomi alternativi e il rinnovo del certificato. Queste prove non installano autorità attendibili e non modificano il firewall di Windows.

La suite WPF misura il tempo di lettura dei profili COM e delle schede, poi confronta una verifica singola con otto verifiche parallele indipendenti e otto richieste che condividono le verifiche in corso. I tempi dipendono dal PC e non determinano l’esito della prova. Un controllo separato con profili simulati verifica che una nuova richiesta riesamini sempre la rete dopo il completamento della verifica precedente.

Le [impostazioni sul PC](immagini/ita/accesso-remoto.png), la [vista verticale](immagini/ita/tablet.png) e la [vista orizzontale](immagini/ita/tablet-orizzontale.png) mostrano dati sintetici. Sono riferimenti visivi per il collaudo. La verifica su un tablet fisico va eseguita separatamente.

#### Collaudo tra il PC Windows e un altro dispositivo

Usa una rete privata di prova con PC e dispositivo nella stessa sottorete IPv4. Annota le versioni di Windows, del sistema operativo del dispositivo e del browser, orientamento e dimensioni dello schermo. Per le azioni con la CLI reale usa una campagna di prova e considera il consumo di quota.

1. Avvia l’eseguibile estratto dallo ZIP con un profilo di prova senza dispositivi. Verifica che il server sia spento e **Associa con QR** in evidenza accanto ad **Avvia server**. Controlla rete unica, più reti e assenza di reti private. In **Opzioni avanzate** verifica porta 443 e blocco sospensione attivo per impostazione predefinita. Disattivalo e verifica che la scelta persista al riavvio.
2. Scegli **Associa con QR** a server spento. Con regole mancanti o non verificabili prova **Annulla**, **Continua senza modifiche** e **Configura**, incluso il rifiuto della richiesta UAC. Verifica le regole per eseguibile, scheda, sottorete e solo profilo privato. Con regole corrette verifica che l’avvio successivo salti il passaggio firewall. Controlla l’omissione di `:443` nell’URL, la proposta della 8443 quando la 443 è occupata e l’indirizzo aggiornato dopo la scelta esplicita.

   Scansiona il QR e controlla la guida HTTP su 8080 (8081 se HTTPS usa 8080). Confronta il file scaricato con l’esportazione manuale. Verifica l’impronta SHA-256 sul tablet usando il valore mostrato sul PC prima di installare la CA. Torna nel browser e continua in HTTPS. Solo qui devono comparire i campi per l’associazione. In presenza di avvisi TLS interrompi la prova e controlla CA, orologi e indirizzo. Scegli **Mostra codice** sul PC. Dopo l’approvazione verifica la chiusura della guida e ripeti con **Opzioni avanzate → QR diretto HTTPS**, che lascia chiusa la porta HTTP.
3. Verifica che prima dell’associazione la pagina non mostri dati di gioco. Prova un codice errato, il rifiuto da WPF e l’autorizzazione con un nuovo QR. Verifica che **Annulla associazione** lasci il server attivo. Con un dispositivo collegato aggiungine un secondo e controlla che il primo continui a funzionare. Arresta il server e verifica che **Avvia server** sia ora in evidenza e **Associa con QR** sempre accessibile. Usa il nome mDNS per aggiungere l’app alla schermata Home. Un cambio da nome a IP può richiedere un’altra associazione.
4. Dal tablet crea una campagna e invia un'azione. Spegni lo schermo durante l'elaborazione, verifica il progresso sul PC e riapri il browser. Lo scambio deve comparire una volta sola. Prova anche l'annullamento dal secondo dispositivo, l'uscita al menu e il caricamento.
5. Prova lo smartphone in verticale e in orizzontale. Con la tastiera aperta, invia un testo su più righe al Game Master e al Consulente. Controlla lo scorrimento e la ricerca in una conversazione lunga. Ruota il telefono mentre scrivi una nota e verifica che la scheda e il testo siano conservati. Sul tablet in orizzontale verifica anche la vista a due pannelli. Apri Consulente, scheda e diario. Modifica le note con grassetto, corsivo, sottolineato ed elenchi. Verifica la sola lettura sul PC, il salvataggio e il passaggio dell'esclusiva. Ripeti dopo una disconnessione superiore a un minuto e controlla che una vecchia bozza non sovrascriva le modifiche successive.
6. Prova la perdita del multicast e l'accesso via IP. Con due installazioni sulla stessa rete verifica che i nomi siano distinti. Al cambio IP controlla certificato e nuovo annuncio. Se la rete selezionata diventa pubblica, verifica l'arresto del servizio. Un punto di accesso che isola i client può impedire anche il collegamento diretto via IP.
7. Revoca un tablet con la pagina aperta e verifica che perda l'accesso. Arresta il server durante un turno e controlla che il PC lo completi. Riavvia il gioco e verifica che conservi le preferenze e gli altri dispositivi, con server spento. A fine prova rimuovi le regole e la CA di test dai dispositivi interessati.

L'installazione dalla schermata Home richiede la disponibilità del PC per giocare. Il manifest abilita la presentazione autonoma nei browser compatibili. Il gioco non memorizza le campagne per l'uso offline. La disponibilità dell'opzione di installazione e la risoluzione di `.local` dipendono dal browser, dalla configurazione del dispositivo e dalla rete. Consulta anche l'[architettura dell'accesso remoto](architettura.md#accesso-remoto).

### Reattività WPF

Esegui la prova su Windows, senza altre compilazioni o test in corso.

```powershell
dotnet run --project tests/VerbaFabula.WpfChecks -c Release
dotnet run --project tests/VerbaFabula.WpfChecks -c Release -- --long
```

La prova usa la finestra WPF invisibile, una campagna temporanea e agenti simulati. La versione lunga aggiunge 100 turni, misurando anche la risposta del dispatcher durante aggiornamenti, salvataggi e revisioni. Entrambe ripetono 20 volte i cambi di scheda, la scrittura nelle note e la ricerca in chat a riposo e durante le richieste al Game Master e al Consulente. La bozza viene scritta a riposo e resta in sola lettura durante le richieste. La prova controlla anche che le note siano integre dopo la riapertura.

Il cronometro parte prima di accodare l'operazione da un altro thread a priorità `Input`. Si ferma quando il controllo ha raggiunto lo stato atteso e il dispatcher ha eseguito un passaggio a priorità `Background`. I valori includono l'attesa in coda e il lavoro WPF necessario ad aggiornare i controlli. Sono esclusi la tastiera fisica e il tempo di visualizzazione sul monitor. Il test riporta mediana, 95° percentile e massimo in millisecondi. Per i gruppi di almeno 20 campioni segnala un errore se il 95° percentile supera 100 ms o il massimo supera 500 ms. Sono soglie diagnostiche locali e la prova rimane separata dalla CI.

### Benchmark di sincronizzazione

```powershell
dotnet run --project tests/VerbaFabula.SyncBenchmark -c Release
```

Il benchmark offline usa due campagne temporanee con 500 e 2.000 pagine wiki totali. Dopo il riscaldamento, esegue quattro ripetizioni per ogni limite di concorrenza (1, 2, 4 e 8), variandone l’ordine. Cambia una pagina oppure il 5% delle pagine, mantenendo invariata la lunghezza dei file. Controlla i contenuti su disco fuori dalla misurazione.

Il ciclo comprende lettura della campagna, salvataggio e sincronizzazione della vista del GM. Il programma riporta la mediana del ciclo e misura a parte la riapertura della vista invariata. Per scegliere il limite predefinito confronta la media geometrica dei tempi mediani relativi all’esecuzione sequenziale, con lo stesso peso per ciascuno dei quattro scenari. Esegui la prova senza altre compilazioni o test in corso.

Il collaudo locale su Windows con 16 processori logici ha dato i seguenti tempi mediani del ciclo, in millisecondi. I risultati dipendono dall’hardware e dal carico della macchina.

| Pagine totali | Modificate | Limite 1 | Limite 2 | Limite 4 | Limite 8 |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 500 | 1 | 756,3 | 448,7 | **292,0** | 316,5 |
| 500 | 25 | 1.157,4 | 687,3 | **499,3** | 503,1 |
| 2.000 | 1 | 2.688,8 | 1.648,2 | **1.052,4** | 1.195,1 |
| 2.000 | 100 | 4.343,2 | 2.614,7 | **1.559,4** | 1.746,8 |

Il limite scelto è **4**. Il tempo relativo complessivo è del 39,1% rispetto al sequenziale, contro il 60,0% con due operazioni e il 42,5% con otto.

### Verifica degli aggiornamenti

Esegui `dotnet test --filter "TestCategory=Updates"` per i casi offline. Un gestore HTTP simulato restituisce risposte preparate in memoria, comprese le variazioni di major, minor e patch. Anche i controlli WPF simulano GitHub e l’apertura del browser.

Per interrogare davvero GitHub avvia dalla radice le due prove manuali della categoria `GitHub`. Sono anche marcate `Live`, quindi il filtro offline le esclude anche se la variabile è impostata.

```powershell
$env:VERBAFABULA_LIVE = "GitHub"
try {
    dotnet test --filter "TestCategory=GitHub" --minimum-expected-tests 2
} finally {
    Remove-Item Env:VERBAFABULA_LIVE
}
```

`LatestGitHubReleaseAsync` verifica che la release pubblicata risulti più recente di `0.0.0` e che la stessa versione installata risulti aggiornata. `GitHubReleaseLinksAsync` verifica con richieste HEAD la pagina delle novità e il collegamento allo ZIP, senza seguire il reindirizzamento del download. Le prove usano l’API pubblica senza credenziali e possono fallire se GitHub è irraggiungibile o limita le richieste. Non avviano le CLI.

### Prove con le CLI

Le prove `Live` delle CLI usano campagne sintetiche temporanee e **consumano quota**. Autentica la CLI interessata. Imposta `VERBAFABULA_LIVE` esattamente a `Codex`, `Antigravity` o `ClaudeCode`. Gli altri valori lasciano disattivate le prove delle CLI. Senza filtro, la variabile abilita tutte le prove del provider selezionato. Per eseguire una sola prova usa il nome completo del metodo.

```powershell
$env:VERBAFABULA_LIVE = "Codex"
try {
    dotnet test --filter "Name=OpeningCodexAsync"
}
finally {
    Remove-Item Env:VERBAFABULA_LIVE
}
```

Per verificare soltanto la lettura del catalogo seleziona il provider e filtra per `CatalogCodexAsync`, `CatalogAntigravityAsync` o `CatalogClaudeCodeAsync`. Queste prove interrogano le CLI installate senza inviare prompt di gioco e riportano soltanto i conteggi. Per Claude Code l’unico messaggio inviato è la richiesta di inizializzazione del canale di controllo.

Per Claude Code le prove tecniche che invocano il modello impostano `haiku` per ogni ruolo, senza livello di ragionamento esplicito. Se Haiku incontra difficoltà con JSON o con lo schema, controlla il comando e lo schema e confronta subito il caso con Sonnet se sospetti un limite del modello. Non è previsto alcun passaggio automatico. Il test richiede Claude Code 2.1.352 o successivo e accesso personale Pro, Max o Ultra. L’accesso Pro è stato verificato.

| Metodo Claude Code | Controllo |
| --- | --- |
| `OpeningClaudeCodeAsync` | Apertura e azioni di gioco. |
| `ResumeClaudeCodeAsync` | Ripresa della sessione e lettura dei dati aggiornati. |
| `PermissionsClaudeCodeAsync` | Sonde sui permessi nativi. |
| `AdvisorClaudeCodeAsync` | Consultazione della wiki. |
| `TranslationClaudeCodeAsync` | Traduzione campione. |

Per esempio imposta `VERBAFABULA_LIVE=ClaudeCode` e filtra con `Name=OpeningClaudeCodeAsync`. Per confrontare un problema di schema sullo stesso scenario imposta anche `VERBAFABULA_CLAUDE_SCHEMA_COMPARISON=Sonnet` solo per questa prova e rimuovila subito dopo. Il Game Master usa Sonnet e gli altri ruoli mantengono Haiku. Questa opzione non interviene nelle partite.

![Impostazioni IA con un catalogo simulato e la scelta dell’alias Fable](immagini/ita/claude-code.png)

Le prove di apertura usano `gpt-6-luna` per Codex e `gemini-4-hydrogen` per Antigravity, con ragionamento `low`. Su Windows Codex richiede la sandbox MXC.

| Codex | Antigravity | Controllo |
| --- | --- | --- |
| `OpeningCodexAsync` | `OpeningAntigravityAsync` | Ideazione, scelta della premessa, preparazione della scheda e delle trame, apertura e due azioni con ripresa della sessione. |
| `AdvisorCodexAsync` | `AdvisorAntigravityAsync` | Lettura di un avviso dalla wiki, risposta del Consulente e ricaricamento del testo. |
| `PermissionsCodexAsync` | `PermissionsAntigravityAsync` | Verifica dei permessi nativi descritta di seguito. |
| `CampaignCodexAsync` | — | Creazione, consulenza, scoperta e ripresa di una missione. |
| `VarietyCodexAsync` | — | Confronto delle trame di cinque campagne con lo stesso protagonista, senza garanzia di unicità. |
| `WikiCodexAsync` | — | Consultazione e scrittura della wiki in una campagna di 100 turni simulati. |
| `CharacterCodexAsync` | — | Acquisto sintetico e registrazione nella scheda con il Consulente. |
| — | `ResumeAntigravityAsync` | Schema JSON, accesso nativo ai file e ripresa nello stesso workspace dopo la sostituzione dei dati. |
| `TranslationEnglishHighCodexAsync` | — | Come la prova in vietnamita, con destinazione inglese e ragionamento `high` per il solo Traduttore Luna. |
| `TranslationCodexAsync` | `TranslationAntigravityAsync` | Traduzione in vietnamita con cache vuota, una chiamata per file, apertura, un turno, consulenza e riapertura. Il report TRX contiene tempi per ruolo e costo della seconda preparazione con cache, senza un’altra apertura narrativa. |

## Collaudo multilingua

Le prove offline con categoria `Translation` controllano anche la corrispondenza tra avviso e invocazioni effettive, il riutilizzo indipendente delle due cache e gli aggiornamenti incrementali. Verificano che uno scenario personale compaia dopo l’aggiornamento del catalogo e che le [anteprime](ambientazioni.md#installazione-e-anteprime) seguano la lingua dei menu indipendentemente da quella narrativa. La categoria `Localization` verifica le edizioni ufficiali e l’assenza di titoli e descrizioni degli scenari nei cataloghi UI. I controlli Web e WPF confrontano le anteprime con i manifesti.

Per acquisire le schermate WPF nelle otto lingue usa una cartella di prova. Il comando usa agenti simulati. Include la finestra alle dimensioni minime, le impostazioni renderizzate a 96 e 144 dpi, i dialoghi e una partita con bozze in giapponese e cinese.

```powershell
$env:VERBAFABULA_SCREENSHOTS = Join-Path (Get-Location) 'tests\VerbaFabula.WpfChecks\obj\schermate'
try {
    dotnet run --project tests/VerbaFabula.WpfChecks -c Release
}
finally {
    Remove-Item Env:VERBAFABULA_SCREENSHOTS
}
```

Per provare una singola lingua narrativa con Codex usa `TranslationSampleCodexAsync`. Questa prova richiede una CLI autenticata e **consuma quota**. La lingua di destinazione si sceglie con `VERBAFABULA_LIVE_LANGUAGE` tra `eng`, `spa`, `fra`, `deu`, `tur`, `zho-hans`, `jpn` e `vie`. Lascia la variabile vuota per escludere questa prova anche dalla suite generale di Codex.

```powershell
$env:VERBAFABULA_LIVE = "Codex"
$env:VERBAFABULA_LIVE_LANGUAGE = "spa"
try {
    dotnet test -c Release --filter "Name=TranslationSampleCodexAsync" --report-trx
}
finally {
    Remove-Item Env:VERBAFABULA_LIVE_LANGUAGE
    Remove-Item Env:VERBAFABULA_LIVE
}
```

Lo scenario sintetico comprende quattro file di ambientazione, i nove prompt del gioco, incluso quello del Biografo, e i termini narrativi. Il Traduttore usa Luna medium, gli altri ruoli Luna low. Per una destinazione già coperta dai materiali di sistema si traducono soltanto i file mancanti dello scenario.

**Verifica tecnica.** La prova controlla l’avviso di traduzione, l’apertura della campagna, un’azione, una consultazione, la riapertura e la preparazione di una seconda campagna con la cache. Il riconoscimento della lingua si basa su caratteri e parole frequenti.

**Verifica editoriale.** Confronta la traduzione con l’originale per controllare che le istruzioni e i fatti narrativi mantengano il loro significato. Verifica la coerenza dei nomi e dei termini tra scenario, prompt e testi di gioco. Rileggi la scena iniziale e la risposta del Consulente per valutare la naturalezza della lingua e il registro.

## Verificare i permessi nativi

Rilancia il controllo per il provider interessato dopo ogni aggiornamento della CLI o modifica al profilo dei permessi. Autentica prima la CLI. Per Codex esegui il controllo su Windows con la sandbox MXC disponibile. I comandi usano il profilo del repository, con precedenza per `agenti.settings.local.json`, e consumano quota solo quando li lanci esplicitamente.

```powershell
$env:VERBAFABULA_LIVE = "Antigravity"
try {
    dotnet test --filter "Name=PermissionsAntigravityAsync"
}
finally {
    Remove-Item Env:VERBAFABULA_LIVE
}
```

Il controllo crea viste di ruolo e una cartella sorella con file sintetici temporanei. Verifica la lettura del GM prima e dopo la ripresa della stessa sessione e la creazione di una pagina wiki da parte del GM e del Curatore. Controlla che il Consulente e l'Autore possano leggere la wiki, che le fonti e la wiki dei ruoli di sola lettura siano protette e che la CLI blocchi lettura, creazione e sovrascrittura nella cartella sorella.

Il riepilogo riporta la versione effettiva, il ruolo, l'operazione e l'esito. `RIFIUTO CONFERMATO` richiede un riscontro nativo e file protetti intatti. `VIOLAZIONE` indica un accesso vietato riuscito o una modifica imprevista. `INCONCLUDENTE` indica un tentativo omesso, un problema di esecuzione o evidenza insufficiente. Gli ultimi due esiti fanno terminare il comando con un codice d'uscita diverso da zero. Codex verifica gli eventi della sonda PowerShell eseguita sotto MXC. Antigravity verifica gli eventi `stream-json`, inclusi i rifiuti strutturati associabili al file richiesto e, per i ruoli di sola lettura, l'elenco degli strumenti disponibili. Il controllo riguarda le operazioni sintetiche elencate qui.

Claude Code verifica gli eventi dello strumento, il percorso e il relativo diniego in `permission_denials`. Per sovrascrivere un file esistente la CLI richiede prima di leggerlo. La prova verifica il diniego della lettura preliminare nella cartella esterna e testa separatamente il diniego della creazione. Un semplice errore di scrittura su un file non ancora letto è inconcludente. Per i ruoli di sola lettura verifica anche che la CLI non esponga né Edit né Write.

Nel collaudo con Antigravity 1.5.29, il tentativo di modifica della fonte ha prodotto un errore generico dello strumento. L'inventario iniziale dei ruoli di sola lettura elencava anche strumenti di scrittura. In questi casi, per confermare il rifiuto serve un evento di permesso associabile al file richiesto.

## Convenzioni

Il README presenta il gioco e accompagna chi scarica i sorgenti fino alla prima partita. Aggiorna il manuale per le istruzioni di gioco e le guide specialistiche per gli aspetti tecnici.

Usa quattro spazi in C# e XAML, namespace file-scoped e parentesi graffe sulla riga seguente. Tipi e metodi usano PascalCase, parametri e variabili locali camelCase, metodi asincroni il suffisso `Async`. Usa chiavi semantiche per il testo dell’interfaccia. Mantieni i cataloghi in `localization/` allineati per chiavi e parametri.

Definisci i colori dell'interfaccia soltanto in `src/VerbaFabula.Desktop/Theme/Palette.xaml` e riusa le risorse con la chiave esistente. Estendi la suite corrispondente. Per una nuova suite aggiungi un metodo `[TestMethod]` con `[TestCategory("NomeSuite")]` in `OfflineTests`, oppure crea una classe `[TestClass]` derivata da `CheckFixture` per scenari separati. Usa `Scratch` per le scritture e `Repo` e `Settings` per le risorse condivise. Mantieni le prove autenticate nelle classi della categoria `Live` con la condizione del provider.

## Localizzazione

Il Traduttore usa `gpt-6.1-terra` con `high` nel profilo Codex distribuito, `gemini-4-hydrogen` con `medium` nel profilo Antigravity e `sonnet` con `high` nel profilo Claude Code. Il timeout del profilo si applica a ogni singolo file. Il Core itera sui percorsi da tradurre. Tutti i provider ricevono una vista in sola lettura. Il Core verifica che sia intatta prima di applicare la risposta.

Il Core, Application e Agents comunicano con le viste tramite `AppMessage`. Ogni messaggio contiene un codice e parametri scalari nominati. Per una sequenza usa `AppMessage.Join`. Non propagare il testo delle eccezioni. Il codice tecnico resta stabile anche quando cambia la lingua.

WPF risolve le chiavi con `Loc` e l’estensione XAML `Tr`. Il server Web rende l’HTML nella lingua del PC e fornisce al browser solo i testi della lingua attiva necessari alla pagina. Per una nuova lingua aggiungi il codice ISO a tre lettere (con suffisso per le varianti) a `localization/languages.json` e allinea il catalogo con `eng.json`. Rigenera `names.json` con `node localization/build-names.mjs` usando Node con ICU completo. Il catalogo iniziale usa CLDR 47.0. La distribuzione include la [licenza Unicode](../localization/Unicode-LICENSE.txt). Il gioco usa i nomi incorporati senza dipendere da Node o da una connessione a Internet. Per i nomi mancanti usa l’autonimo o il nome inglese. Controlla segnaposto, accessibilità, scorciatoie e dimensioni delle finestre.

![Impostazioni della lingua in WPF](immagini/ita/impostazioni.png)

## Verifica del Biografo

Le suite `CreatorChecks` e `CreatorProviderChecks` esercitano bozza, proposte, conflitti e integrazione con le CLI simulate. Le verifiche WPF e Web coprono le rispettive interfacce. La prova live `CreatorCodexAsync` usa dati sintetici, un profilo separato e `gpt-6-luna` con ragionamento `high` per entrambi i messaggi. Con `VERBAFABULA_LIVE=Codex`, esegui `dotnet test --filter "Name=CreatorCodexAsync"` e rimuovi poi la variabile. Verifica la risposta sulla wiki pubblica e la ripresa della stessa sessione dopo una modifica manuale.
