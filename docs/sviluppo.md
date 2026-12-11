# Sviluppo e verifiche

VerbaFabula è un'applicazione WPF per Windows. Per sviluppare e creare il pacchetto servono Windows, PowerShell e .NET 11 SDK. Il gioco richiede `codex.exe` oppure `agy.exe` sul sistema e una sessione autenticata.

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

Lo script crea la cartella giocabile `release\verba_fabula\` e l'archivio `release\verba_fabula.zip`. Il runtime .NET e le librerie del gioco sono incorporati in `VerbaFabula.exe`. Accanto all'eseguibile trovi le cartelle `ambientazioni\` e `prompts\`, i file `agenti.settings.json` e `gioco.settings.json`, il manuale `MANUALE.md` e la licenza `LICENSE`. Estrai l'intero ZIP per avviare il gioco con questi contenuti.

Per caricare `DirectWriteForwarder.dll` di WPF, la pubblicazione usa `IncludeAllContentForSelfExtract`. Al primo avvio .NET estrae le librerie nella propria cache, di norma sotto `%TEMP%\.net`. Il gioco cerca i contenuti modificabili nella cartella dell'eseguibile.

Senza `--publicOnly`, lo script include anche le ambientazioni personali presenti nel catalogo. Usa `--testOnly` per compilare e verificare, `--skipZip` per preparare la cartella senza archivio e `--help` per l’elenco delle opzioni. `--skipTest` salta i controlli offline e il collaudo di installazione. Se la compilazione o la verifica falliscono, la release precedente resta disponibile.

## Configurazione IA

Il gioco legge un solo profilo completo alla volta. In ordine di precedenza cerca le preferenze personali in `%LOCALAPPDATA%\VerbaFabula\agenti.json`, la configurazione locale `agenti.settings.local.json` e infine [i valori distribuiti](../agenti.settings.json). I percorsi relativi degli eseguibili si risolvono rispetto al file che li contiene. Un semplice nome come `codex.exe` usa il percorso di ricerca della CLI.

Per personalizzare i valori iniziali, copia il file distribuito nel file locale. Mantieni `active`, entrambi i profili, un eseguibile e un timeout fra 1 e 86400 secondi per profilo, oltre a tutti e quattro i ruoli. Un oggetto vuoto per un ruolo usa le scelte della CLI. I file locali restano fuori dallo ZIP. Le configurazioni precedenti specifiche di Codex non vengono importate. Riporta a mano eventuali personalizzazioni nel nuovo profilo.

## CI e release su GitHub

Su ogni push e pull request, il [workflow CI](../.github/workflows/ci.yml) parte da un checkout pulito su `windows-latest` con .NET 11 stabile. Il job **Build e controlli offline** ripristina le dipendenze con la cache NuGet, compila in Release trattando gli avvisi come errori ed esegue la suite senza Codex e Antigravity nel `PATH`. Le prove live e il benchmark restano manuali. Se `git status --porcelain --untracked-files=all` segnala modifiche, eliminazioni o file non tracciati, il job elenca i percorsi e fallisce.

Per integrare modifiche in `main`, i collaboratori devono aprire una pull request, aggiornare il ramo rispetto a `main` e superare **Build e controlli offline**. Gli amministratori possono continuare a fare push diretti su `main`. In quel caso la CI verifica il commit dopo il push.

Per preparare una versione, attendi che la CI su `main` sia verde, crea un tag annotato sul commit verificato e invia solo quel tag. Sostituisci `0.1.0` con la nuova versione.

```powershell
git tag -a 0.1.0 -m "VerbaFabula 0.1.0"
git push origin refs/tags/0.1.0
```

Su ogni tag, dopo i controlli, **Pacchetto Windows** esegue `.\build_release.ps1 --publicOnly`, verifica l'installazione e allega `verba_fabula.zip` a una release in bozza. Una nuova esecuzione può sostituire lo ZIP della bozza. Se la release è già pubblicata, il job si ferma. Confronta l'hash SHA-256 dello ZIP con quello nel log del job e pubblica la bozza manualmente da GitHub Releases.

## Controlli

I controlli offline usano campagne temporanee e simulano entrambi i provider. Il test di isolamento apre tre partite in due ambientazioni, verifica la cartella effettiva del processo e i documenti di ogni ruolo e riapre le partite in ordine inverso. Verifica anche che un identificatore di conversazione di un’altra partita o fase venga scartato. I controlli incrementali esercitano salvataggi e viste con campagne sintetiche di 500 pagine, verificando aggiornamenti e recupero dei contenuti senza usare date dei file per saltare confronti.

Lo stato usa la cartella stabile `stato/`. Le scritture registrano le operazioni confermate in `.transazione/confermata.json` e archiviano i nuovi contenuti in `.transazione/dati/` solo quando necessari. Diagnosi e strumenti di recupero devono preservare questi dati. I blocchi della campagna coordinano gli aggiornamenti. Il motore rimanda la sostituzione dei soli file occupati e applica i metadati per ultimi. Le viste persistenti dei ruoli sono sotto la cartella sorella `workspace/` e restano fino all’eliminazione della campagna. `workspace.txt` nella radice della campagna contiene la chiave informativa della vista e si rigenera dopo uno spostamento.

`DiagnosticsChecks` verifica la classificazione e i messaggi, inclusi i dati strutturati ambigui o malformati. `CatalogChecks` copre gli errori del catalogo. `ProviderChecks` e `SwitchingChecks` simulano le CLI per verificare anche timeout, annullamento, risposte parziali e il singolo tentativo di recupero della sessione GM. Nessuna di queste prove invia richieste a un modello.

Nelle prove locali un’opzione sconosciuta o un valore mancante hanno restituito `2` sia con `codex exec` 0.175.0 sia con `agy` 1.5.28. Il catalogo illustra perché le associazioni vanno verificate per singolo comando. Un’opzione sconosciuta ha dato `2` con `codex debug models` e `1` con `agy models`. Quest’ultimo codice ha anche altre cause e resta generico.

```powershell
dotnet run --project tests/VerbaFabula.Checks
```

`GameSessionChecks` verifica la sessione condivisa tra due osservatori, il rifiuto degli invii concorrenti, il recupero dei turni interrotti e il rilascio dei blocchi. `SessionNotesChecks` prova l'accesso in sola lettura, il passaggio dell'editor e il recupero dopo errori di lettura o scrittura.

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
dotnet run --project tests/VerbaFabula.Checks -c Release -- --benchmark-sync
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

### Prove con le CLI

Per le prove live autentica la CLI interessata. I test usano campagne e dati sintetici temporanei. `--live-opening Codex` usa Codex con `gpt-6-luna` e ragionamento `low`. Su Windows la versione di Codex installata deve supportare la sandbox MXC richiesta dal runner. `--live-opening Antigravity` usa Antigravity con `gemini-4-hydrogen` e ragionamento `low`. Entrambi verificano ideazione e scelta della premessa, preparazione della scheda e delle trame, apertura, quindi due azioni in una sessione di gioco ripresa. Queste prove consumano quota.

```powershell
dotnet run --project tests/VerbaFabula.Checks -- --live-opening Codex
dotnet run --project tests/VerbaFabula.Checks -- --live-opening Antigravity
```

Le altre modalità live coprono scenari specifici.

| Opzione | Scopo |
| --- | --- |
| `--live` | Crea una campagna sintetica con Codex, prova una consulenza, gioca e ricarica. |
| `--live-variety` | Confronta le trame di cinque campagne temporanee con lo stesso protagonista. Il confronto non garantisce unicità. |
| `--live-wiki` | Prova consultazione e scrittura della wiki in una campagna di 100 turni simulati. |
| `--live-character` | Prova un acquisto sintetico e controlla la registrazione nella scheda con il Consulente. |
| `--live-antigravity` | Verifica schema JSON, accesso nativo ai file della vista e ripresa nello stesso workspace dopo la sostituzione dei dati. |
| `--live-advisor Codex` | Verifica la consulenza Codex, la lettura di un avviso dalla wiki e il ricaricamento del testo. |
| `--live-advisor Antigravity` | Esegue le stesse verifiche per Antigravity. |

## Verificare i permessi nativi

Rilancia il controllo per il provider interessato dopo ogni aggiornamento della CLI o modifica al profilo dei permessi. Autentica prima la CLI. Per Codex esegui il controllo su Windows con la sandbox MXC disponibile. I comandi usano il profilo del repository, con precedenza per `agenti.settings.local.json`, e consumano quota solo quando li lanci esplicitamente.

```powershell
dotnet run --project tests/VerbaFabula.Checks -- --live-permissions Codex
dotnet run --project tests/VerbaFabula.Checks -- --live-permissions Antigravity
```

Il controllo crea viste di ruolo e una cartella sorella con file sintetici temporanei. Verifica la lettura del GM prima e dopo la ripresa della stessa sessione e la creazione di una pagina wiki da parte del GM e del Curatore. Controlla che il Consulente e l'Autore possano leggere la wiki, che le fonti e la wiki dei ruoli di sola lettura siano protette e che la CLI blocchi lettura, creazione e sovrascrittura nella cartella sorella.

Il riepilogo riporta la versione effettiva, il ruolo, l'operazione e l'esito. `RIFIUTO CONFERMATO` richiede un riscontro nativo e file protetti intatti. `VIOLAZIONE` indica un accesso vietato riuscito o una modifica imprevista. `INCONCLUDENTE` indica un tentativo omesso, un problema di esecuzione o evidenza insufficiente. Gli ultimi due esiti fanno terminare il comando con un codice d'uscita diverso da zero. Codex verifica gli eventi della sonda PowerShell eseguita sotto MXC. Antigravity verifica gli eventi `stream-json`, inclusi i rifiuti strutturati associabili al file richiesto e, per i ruoli di sola lettura, l'elenco degli strumenti disponibili. Il controllo riguarda le operazioni sintetiche elencate qui.

Nel collaudo con Antigravity 1.5.29, il tentativo di modifica della fonte ha prodotto un errore generico dello strumento. L'inventario iniziale dei ruoli di sola lettura elencava anche strumenti di scrittura. In questi casi, per confermare il rifiuto serve un evento di permesso associabile al file richiesto.

## Convenzioni

Il README presenta il gioco e accompagna chi scarica i sorgenti fino alla prima partita. Aggiorna il manuale per le istruzioni di gioco e le guide specialistiche per gli aspetti tecnici.

Usa quattro spazi in C# e XAML, namespace file-scoped e parentesi graffe sulla riga seguente. Tipi e metodi usano PascalCase, parametri e variabili locali camelCase, metodi asincroni il suffisso `Async`. Mantieni in italiano i testi mostrati al giocatore e i contenuti delle ambientazioni.

Definisci i colori dell'interfaccia soltanto in `src/VerbaFabula.Desktop/Theme/Palette.xaml` e riusa le risorse con la chiave esistente. Estendi i controlli della suite corrispondente e registra le nuove suite in `tests/VerbaFabula.Checks/Program.cs`.
