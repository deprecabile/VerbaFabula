# Architettura

La soluzione `VerbaFabula.slnx` separa il motore narrativo, la sessione applicativa, i runner delle CLI, le interfacce Windows e web e i controlli offline.

| Progetto | Responsabilità |
| --- | --- |
| `src/VerbaFabula.Core/` | Risoluzione dei turni, campagne e salvataggi, wiki, ambientazioni e dati di gioco. |
| `src/VerbaFabula.Application/` | Sessione condivisa, cataloghi, comandi di gioco, avanzamento e coordinamento delle note. Dipende solo da Core. |
| `src/VerbaFabula.Agents/` | Avvio delle CLI Codex, Antigravity e Claude Code e caricamento dei profili per ruolo. |
| `src/VerbaFabula.Desktop/` | Applicazione WPF, finestre, impostazioni, rete Windows, certificati e conversione RTF. Stili e palette in `Theme/`. |
| `src/VerbaFabula.Updates/` | Libreria indipendente net11.0 per versione, controllo release e preferenze. Referenziata solo da Desktop e Checks. |
| `src/VerbaFabula.Web/` | Server HTTPS, associazione dei dispositivi, API della sessione e interfaccia per il browser. Dipende da Application e dal framework ASP.NET Core. |
| `tests/VerbaFabula.Checks/` | Test MSTest su Microsoft.Testing.Platform con fixture isolate e prove live facoltative. |
| `tests/VerbaFabula.FakeCli/` | Processo simulato avviato dai runner Codex, Antigravity e Claude Code nei test offline. |
| `tests/VerbaFabula.SyncBenchmark/` | Console per la misura manuale della sincronizzazione. |
| `tests/VerbaFabula.WpfChecks/` | Prove di reattività della finestra Windows con agenti simulati. |

## Aggiornamenti

Updates consulta senza autenticazione le release più recenti di `deprecabile/VerbaFabula` tramite GitHub. Le release ufficiali effettuano un controllo all’avvio con timeout di cinque secondi. Gli errori sono discreti. Desktop presenta il pannello e apre il browser solo su richiesta. Le preferenze risiedono in `%LOCALAPPDATA%\VerbaFabula\aggiornamenti.json` e l’esclusione riguarda una sola versione. Le build DEV riportano il commit se disponibile e non abilitano controlli o azioni. Nessun file viene aggiornato automaticamente.

## Sessione applicativa

All'avvio il Desktop costruisce un solo `GameSessionManager` e passa `IGameSession` alla finestra. La sessione mantiene il blocco della campagna dalla creazione o apertura fino al ritorno al menu o all'arresto. Una vista si iscrive a `StateChanged` e passa a `ReadUpdate` il cursore opaco dell'ultimo aggiornamento applicato. Le notifiche arrivano in ordine fuori dal thread grafico. Scollegare un osservatore lascia proseguire il lavoro. La chiusura dell'applicazione richiede esplicitamente `ShutdownAsync`.

Application calcola le differenze per WPF e per il server. `SessionUpdate` fornisce lo stato immutabile corrente, il nuovo cursore, i campi e le sezioni cambiati e, per ciascuna conversazione e per il diario, l'indice da cui aggiungere i nuovi elementi. Se il contenuto precedente non è più un prefisso, la vista sostituisce quella sequenza. Questo vale anche per lo svuotamento del Consulente. Le verifiche sui testi lunghi avvengono una volta sul thread di lavoro prima della pubblicazione.

Ogni vista può saltare notifiche o leggere a velocità diversa. La sessione conserva i metadati delle ultime 64 versioni, senza duplicare gli storici, il diario o i testi della scheda. Alla prima lettura, al cambio di campagna o con un cursore non più riconosciuto, la vista riceve lo stato completo. WPF raggruppa le notifiche in attesa sul dispatcher, aggiunge le righe alle raccolte esistenti e applica la ricerca attiva ai nuovi messaggi. Aggiorna anche il diario e le sezioni della scheda mantenendo le selezioni locali.

La sessione accetta un comando di gioco alla volta e rifiuta subito quelli concorrenti. Il catalogo assegna identificatori opachi alle selezioni. Ogni apertura genera un nuovo `SessionId` e ogni comando riceve un `OperationId` per indirizzare l'annullamento. Un comando proveniente da una vecchia apertura non può agire sulla nuova partita. Le viste ricevono scena, storico, diario, scheda e comandi disponibili. I percorsi dei salvataggi, i riferimenti alle conversazioni IA e le trame private restano interni.

La sessione mostra anche i turni confermati mentre il Curatore è al lavoro. L'esito del comando distingue un'interruzione della preparazione dall'effettiva registrazione del messaggio. Solo la vista che ha inviato la bozza può cancellarla, se `MessageRecorded` è vero e il testo è ancora quello inviato.

`SessionNotes` coordina separatamente l'accesso a `note.rtf`. Un solo `INotesEditor` può modificarlo. Gli altri possono leggere l'ultima versione salvata e riaprirla al cambio di revisione. Il contesto dell'editor serializza importazione, acquisizione e notifiche delle modifiche. WPF converte il documento RTF. La perdita del focus salva mantenendo l'esclusiva, mentre l'uscita dalla scheda la cede dopo il salvataggio. Se la scrittura fallisce, l'editor conserva le modifiche fino al recupero o allo scarto esplicito. Il contenuto resta fuori dallo stato generale e dalle richieste IA.

Il motore invoca i modelli attraverso un solo metodo, `IAgentRunner.RunAsync(request, ct)`. La richiesta contiene ruolo, istruzioni, contesto, eventuale schema JSON, conversazione e cartella di lavoro. La risposta contiene il testo e un eventuale identificatore opaco. Il Core conserva l’identificatore senza interpretarlo. Il provider attivo traduce le richieste in opzioni, permessi e sessioni della propria CLI.

## Accesso remoto

La finestra WPF passa a `RemoteServer` la stessa istanza di `IGameSession` che usa per giocare sul PC. Tutti i dispositivi autorizzati vedono la stessa campagna. Se un giocatore torna al menu o cambia partita, la vista cambia ovunque. Chiudere il browser o arrestare il server lascia proseguire il comando ammesso. Solo la chiusura del gioco richiama `ShutdownAsync`.

### Rete e certificati

Il server parte spento. La finestra **Accesso remoto** legge i dispositivi autorizzati con credenziali valide anche a server spento. Senza dispositivi mette in evidenza **Associa con QR**, altrimenti privilegia **Avvia server** quando il servizio è fermo. Entrambi i percorsi condividono la preparazione. A server attivo un nuovo QR riutilizza il servizio senza interrompere le connessioni. Annullare l’associazione o chiudere il pannello lascia attivo il server.

Il Desktop preseleziona la rete privata Ethernet o Wi-Fi salvata o l’unica disponibile. La porta HTTPS è 443 oppure una porta TCP da 1024 a 65535 nelle opzioni avanzate. L’indirizzo e il QR omettono la porta solo per la 443. Il Desktop verifica la disponibilità della porta sull’IPv4 scelto prima di configurare il firewall o avviare Kestrel. Se la 443 è occupata, propone la 8443 quando è libera. Il cambio richiede una scelta esplicita.

Kestrel ascolta sull'indirizzo IPv4 scelto. Il Desktop controlla la sottorete del client e il profilo Windows per ogni richiesta. Richieste contemporanee possono condividere una verifica ancora in corso. Una notifica di cambio indirizzo avvia sempre una nuova verifica. Il monitor ripete il controllo ogni due secondi anche senza richieste. Se il profilo non è verificabile o cambia la rete, il Desktop sospende l'accesso e tenta il riavvio solo se ritrova la stessa rete privata sulla stessa scheda. La richiesta facoltativa a Windows di impedire la sospensione automatica dura fino all'arresto del server.

Il risponditore mDNS usa il gruppo IPv4 `224.0.0.251` sulla porta UDP 5353. Verifica la disponibilità di `verbafabula.local` e, in caso di conflitto, prova nomi numerati. Risponde alle richieste dirette del record A, anche con risposte unicast ai client mobili, e pubblica il servizio DNS-SD `_https._tcp.local` con record PTR, SRV e TXT. L'annuncio è limitato alla scheda scelta. Il nome permette di trovare il PC senza conoscerne l'indirizzo. L'identità del server si verifica tramite TLS. Se il multicast è bloccato, resta disponibile l'URL HTTPS con l'IP.

Un record SRV annunciato da un altro dispositivo con la stessa priorità, peso, porta e destinazione è equivalente. In caso di conflitto effettivo il Desktop ripete la verifica del nome e riavvia HTTPS con un certificato per il nome scelto. I flussi SSE si interrompono e le note vengono rilasciate come durante un arresto manuale.

Il gioco conserva i dati dell'accesso remoto in `%LOCALAPPDATA%\VerbaFabula\remoto\`, separati dalle campagne.

| File | Contenuto |
| --- | --- |
| `opzioni.json` | Identificatore della scheda e della rete, porta e preferenza `KeepAwake`. Il blocco della sospensione è attivo per impostazione predefinita solo durante il servizio. La scelta esplicita viene salvata subito e conservata ai riavvii. |
| `autorita.dpapi` | Autorità di certificazione (CA) locale con chiave privata protetta da DPAPI per l'utente Windows. |
| `dispositivi.json` | Nomi, identificatori, scadenze, accessi e impronte SHA-256 delle credenziali dei browser. |

Il Desktop genera una CA dedicata valida dieci anni ed esporta il suo solo certificato pubblico. A ogni attivazione emette un certificato server con validità massima di 90 giorni e include il nome mDNS e l'IP nei nomi alternativi (SAN). In caso di funzionamento continuativo anticipa il rinnovo prima della scadenza. Schannel usa la chiave del server nel contesto dell'utente. L'applicazione lascia al proprietario del dispositivo l'installazione della CA e il controllo della sua impronta SHA-256. La fiducia nella CA può estendersi oltre VerbaFabula. Proteggi l'account Windows e rimuovi la CA dal dispositivo quando cessi di usare il servizio o sospetti che la chiave sia compromessa.

A ogni avvio richiesto dal pannello, il Desktop verifica in sola lettura le tre regole di VerbaFabula per eseguibile, profilo privato, scheda, sottorete, protocolli e porte. La verifica riguarda la configurazione delle regole e non garantisce la raggiungibilità del PC. Se le regole sono incomplete o non verificabili, il giocatore può configurarle, continuare senza modifiche o annullare. L’esito della verifica non viene salvato.

La configurazione del firewall richiede l’elevazione UAC di un processo separato dell’eseguibile. L’operazione di aggiunta ricava dalla configurazione di Windows l’interfaccia e la sottorete e crea regole in ingresso per HTTPS, mDNS e il download temporaneo della CA. La rimozione è esplicita. VerbaFabula non configura il router.

### Associazione e autorizzazione

Il QR guidato apre un secondo listener Kestrel sulla stessa interfaccia IPv4, con lo stesso filtro di rete e un percorso casuale per ogni richiesta. Usa HTTP sulla porta 8080, o 8081 quando HTTPS occupa la 8080. Sono ammessi solo GET per la guida, i suoi stili, lo script di passaggio e il certificato pubblico DER. L’impronta SHA-256 va verificata sul file scaricato usando una fonte indipendente dalla pagina HTTP, cioè la finestra Windows. Le regole firewall restano configurate, ma il listener viene chiuso alla decisione del PC, all’annullamento, alla scadenza e all’arresto del server. Il QR diretto HTTPS e l’esportazione manuale funzionano anche senza questo listener.

Il QR contiene l'URL e l'identificatore della richiesta nel frammento. La guida trasferisce il frammento ai collegamenti HTTPS. Il codice a sei cifre si legge sul PC. L'associazione scade dopo dieci minuti o cinque codici errati. Solo in HTTPS il browser invia nome, identificatore e codice a `POST /api/pairing/request`. Usa il ticket ricevuto su `POST /api/pairing/claim` per attendere l'approvazione in WPF. Il primo ritiro autorizzato consuma il ticket e imposta un cookie `__Host-VerbaFabula` con `Secure`, `HttpOnly` e `SameSite=Strict`, valido fino a 180 giorni. La revoca invalida la credenziale e interrompe il flusso di eventi del dispositivo. Nome mDNS e IP sono host distinti per i cookie e possono richiedere due associazioni.

Le risorse dell'interfaccia e le due operazioni di associazione sono pubbliche sulla rete ammessa. Le API di gioco richiedono un dispositivo autorizzato. Il server HTTPS limita numero e dimensioni delle richieste, controlla `Host` e, per ogni POST, impone origine corrispondente, JSON e intestazione `X-VerbaFabula: 1`. Le risposte usano `Cache-Control: no-store` e una Content Security Policy che limita le risorse alla stessa origine. Il browser riceve una proiezione esplicita dei dati del giocatore. Percorsi, trame, wiki privata, diagnostica locale e riferimenti alle sessioni IA restano sul PC.

### Stato e comandi

- `GET /api/state` restituisce lo stato completo e il cursore `content`. Il browser passa questo valore in `GET /api/state?since=<cursore>`. Se la risposta contiene `baseContent`, il browser conserva i campi assenti e applica solo le differenze. I valori espliciti come `null`, `false` e `[]` sostituiscono quelli precedenti. Senza `baseContent` la risposta è completa.
- I campi `gameChatAppend`, `advisorChatAppend` e `journalAppend` riportano l'indice iniziale `from` e la sola parte nuova. Per il diario l'indice conta le unità UTF-16. `sectionChanges` contiene gli indici e i contenuti delle sole sezioni modificate. In caso di incongruenza del cursore o degli indici, il browser rilegge lo stato completo senza ripetere comandi.
- `GET /api/events` apre un flusso Server-Sent Events (SSE). Ogni notifica segnala la versione da rileggere. Un osservatore lento può saltare versioni intermedie. Alla riconnessione il browser rilegge lo stato corrente tramite `fetch` e ripristina la sottoscrizione con `EventSource`.
- I POST per catalogo, campagne e gioco includono un identificatore di richiesta e l'ultimo `OperationId` osservato. Application verifica il valore all'ammissione e controlla anche la selezione o il `SessionId` quando necessari. La cancellazione indirizza direttamente l'operazione in corso. L'eliminazione delle campagne e le impostazioni sono riservate al PC.
- Per i comandi asincroni `202` indica che il browser deve consultare `GET /api/results/{id}` per sapere se il comando sia stato eseguito, rifiutato, annullato o fallito. Il server tiene in memoria fino a 512 richieste, identificate dalla coppia dispositivo e ID della richiesta. A capacità esaurita elimina l'esito completato da più tempo. Se tutte le richieste sono ancora in corso, risponde `429` senza eseguire il nuovo comando. Dopo un errore di rete il browser consulta l'esito senza ripetere automaticamente l'azione. Se manca anche l'esito, va controllato lo storico.

### Esclusiva delle note dal browser

Le operazioni `POST /api/notes/{azione}` usano `SessionNotes`. Con `open` un editor ottiene la copia salvata in sola lettura oppure un'esclusiva temporanea (lease). Ogni nuova concessione ha un `LeaseId` distinto, associato a campagna, dispositivo ed editor. `update` richiede la sequenza immediatamente successiva. Questo impedisce a una richiesta tardiva della precedente apertura di sovrascrivere una modifica del PC. `ping` mantiene l'esclusiva, `flush` salva mantenendola e `release` la cede. Dopo 60 secondi senza rinnovo il server avvia il rilascio. Se il salvataggio fallisce, `SessionNotes` conserva le modifiche già arrivate sul PC e ritenta.

Ogni richiesta di note e la pulizia periodica verificano anche la scadenza e la revoca della credenziale del titolare. Se l’esclusiva diventa incerta, il browser sospende la scrittura. Alla ripresa confronta la bozza con il documento ricevuto se cambia l’esclusiva o la sequenza. In caso di conflitto tenta di cedere subito l’esclusiva ricevuta, interrompe i rinnovi e richiede conferma prima di sostituire il testo. Un rilascio fallito blocca l’uscita dalla campagna. Durante il tentativo di salvataggio sul PC, una lettura del vecchio RTF non sostituisce le modifiche in attesa.

Il browser scambia paragrafi, tipi di elenco e segmenti di testo con grassetto, corsivo e sottolineato. `RemoteNotes` converte il documento sul dispatcher WPF e rappresenta gli a capo interni al paragrafo con `LineBreak`. Il limite di 30.000 elementi per documento comprende i segmenti di testo e gli a capo, anche quando il browser li raggruppa in un unico segmento. Le strutture incompatibili, come tabelle o oggetti incorporati, richiedono l'intervento sul PC. Le modifiche rimaste nel browser durante un'interruzione possono andare perse chiudendo la pagina. Le note restano escluse da snapshot, viste di ruolo e richieste IA.

Per la verifica end-to-end vedi il [collaudo dell'accesso remoto](sviluppo.md#accesso-remoto).

## Integrare una nuova CLI

Queste regole valgono per tutti gli adattatori presenti e futuri.

1. Verifica sulla versione supportata le opzioni non interattive, i canali di risposta, i codici di uscita e i limiti dei permessi. Documenta quali segnali sono affidabili e quali dipendono dalla versione.
2. Implementa il runner in `VerbaFabula.Agents` e registralo nella configurazione e nella selezione del provider. Incapsula anche il catalogo dei modelli e la traduzione degli errori. Mantieni invariato il contratto di invocazione. Il Core, i prompt e la schermata di gioco devono funzionare senza conoscere le opzioni della nuova CLI.
3. Avvia la CLI nella vista esatta del ruolo. Isola i file tecnici e le directory temporanee. Verifica con file di prova che le scritture non possano raggiungere i salvataggi o le altre viste. Affida al Core la validazione e la pubblicazione delle modifiche.
4. Associa ogni sessione alla CLI, alla campagna e al percorso della fase corretta. Riprendi soltanto l’identificatore richiesto. Scarta le risposte parziali e impedisci che una bozza di un tentativo precedente venga accettata da quello successivo.
5. Distingui l’esito del processo, lo stato dichiarato dal servizio e la validità della risposta. Aggiungi una prova offline per ogni diagnosi specifica e una controprova con dati ambigui. Simula anche cancellazione, timeout, ripresa e cambio di campagna. Mantieni separate le [prove con CLI autenticate](sviluppo.md).

## Creatore del personaggio

Application conserva una bozza per ambientazione e lingua in `bozze/<ambientazione>/<lingua>.json` e coordina un solo editor attivo tra Desktop e Web. La bozza comprende testo, conversazione, proposta e conflitti. Le revisioni impediscono scritture superate. Le proposte vengono unite al testo corrente e i conflitti richiedono una scelta. La creazione consuma la bozza dopo la pubblicazione della campagna.

Il Desktop rinnova l’esclusiva di 60 secondi anche durante la composizione IME e la conferma di un’operazione, compreso l’azzeramento della bozza. In queste fasi il timer sospende il salvataggio automatico e l’applicazione delle proposte. La fine della composizione o la perdita del focus sulla descrizione riattiva il normale aggiornamento.

Subito prima di pubblicare la campagna, mentre il blocco della numerazione è ancora attivo, il gioco registra nella bozza l’ID della campagna (`creating`) e il numero della cartella (`creatingNumber`). Dopo un’interruzione controlla solo `campagna_<numero>`. Se l’ID coincide, consuma la bozza. Se la cartella manca o contiene un’altra campagna, ripristina la bozza. Se la destinazione è illeggibile, conserva la prenotazione e segnala l’errore per consentire un nuovo tentativo. Per le vecchie bozze interrotte con il solo ID resta necessaria la ricerca tra le campagne dell’ambientazione.

Il Biografo (`AgentRole.PgCreator`) riceve descrizione, messaggio e cronologia e consulta una vista dedicata sotto `workspace/pg-<id>/` con la sola wiki pubblica. Il Core verifica la vista prima e dopo la chiamata e valida risposta e sessione. La sessione può riprendere nella stessa vista e viene ricostruita dalla cronologia quando necessario. Il Biografo riceve il contenuto di `pg-creator.md` dai materiali preparati per la lingua narrativa. Con i menu in italiano e la campagna in vietnamita usa lo stesso prompt vietnamita sia al primo messaggio sia alla ripresa della bozza.

## Lingua dei nuovi agenti

**Per impostazione predefinita, ogni nuovo agente usa la lingua narrativa della campagna per il prompt e le risposte**, anche quando la lingua dell’interfaccia è diversa. Nome del ruolo, suggerimenti e messaggi dell’interfaccia seguono invece la lingua scelta per i menu.

Quando aggiungi un agente, distribuisci il suo prompt in `prompts/<lingua>/` per ogni edizione inclusa nel gioco e registralo in `NarrativeInstructions.Files`. Il Core usa prima l’edizione installata, poi una traduzione valida in cache. Se mancano entrambe, il Traduttore traduce il prompt dall’inglese insieme agli altri materiali di sistema. Il nuovo agente usa i materiali così preparati, che vengono copiati nella nuova campagna.

Se un ruolo richiede un comportamento diverso, documenta qui l’eccezione, il motivo e la regola di selezione della lingua. Il Traduttore è un caso particolare perché deve poter preparare i prompt prima che siano disponibili nella lingua richiesta. Le sue istruzioni restano in `prompts/traduttore.md`.

## Ruoli e viste di lavoro

La CLI parte in `%LOCALAPPDATA%\VerbaFabula\workspace\<id-campagna>-<hash-percorso>\<vista>\`. Il nome combina l’identificatore della campagna e i primi otto byte dell’hash SHA-256 del percorso normalizzato. `workspace.txt`, nella radice della campagna, contiene esattamente questa chiave. È solo informativo e non seleziona né autorizza una cartella. Viene rigenerato quando la campagna viene spostata. Le viste restano sul disco finché la campagna non viene eliminata. Prima di ogni invocazione il motore confronta i file per contenuto e aggiorna quelli diversi, senza assumere che due file della stessa dimensione o con la stessa data siano identici. In caso di correzione della scheda, la seconda richiesta lavora sulla bozza della prima.

| Vista | Fonti disponibili | Modifiche accettate |
| --- | --- | --- |
| `preparazione/` | Wiki completa, ambientazione, diario, scene e trame | Scheda durante la creazione, wiki durante l’apertura |
| `game-master/` | Stesse fonti della preparazione | Wiki nelle scene risolte |
| `consulente/` | Wiki pubblica, diario, scene e consulenze | Nessuna |
| `autore/` | Wiki completa, ambientazione, diario, scene e trame | Nessuna |
| `curatore/` | Stesse fonti dell’Autore | Wiki, con rapporto obbligatorio per correzioni della scheda |

`fonti/elenco-file.md` elenca soltanto i documenti presenti nella vista. Permette di orientarsi anche quando la CLI supporta la lettura di un file ma non elenca le cartelle. La persistenza delle cartelle evita di ricreare la vista a ogni richiesta, ma il contenuto è derivato dallo stato confermato e dal ruolo. Non copiare note personali o segreti non assegnati. Quando si azzera la cronologia delle consulenze, il file `fonti/consulenze.json` viene rimosso anche dalle viste persistenti del Consulente. Le autorizzazioni effettive di lettura esterna dipendono dalla CLI.

Codex usa la sandbox MXC di Windows con accesso ai componenti di sistema necessari e alla sola vista del ruolo. Antigravity usa un agente locale con strumenti nativi abilitati per ruolo, una sola cartella di lavoro e una directory temporanea privata. I profili richiedono che le scritture degli strumenti restino nella vista autorizzata. Il rispetto di questi limiti dipende dalla versione e dalle regole amministrative della CLI.

Claude Code richiede almeno la versione 2.1.352 e verifica tramite `auth status --json` un accesso personale diretto ad Anthropic con abbonamento Pro, Max o Ultra. Il runner avvia `claude -p` con `--restricted`, `--safe-mode`, `--strict-mcp-config`, `--permission-mode dontAsk` e `--permission-prompts none`. Espone Read ai ruoli di sola lettura e Read, Edit, Write a GM e Curatore, con regola di modifica limitata a `wiki/**`. Restano applicabili i criteri e alcuni hook imposti dall’amministratore. Questi controlli dipendono dagli strumenti della CLI e non garantiscono una sandbox del sistema operativo. Il motore importa soltanto la wiki prevista per la fase. Le rimozioni passano per `removePages`, un elenco di percorsi della wiki che il motore applica in memoria. Le eliminazioni dirette e le modifiche ai registri sono rifiutate.

## Catalogo modelli

Ogni adattatore legge la propria CLI in una cartella temporanea. Codex usa `debug models` e i livelli dichiarati per ogni modello. Antigravity legge le opzioni di `--effort` da `agy --help` e separa da `agy models` solo i suffissi confermati dal nome visualizzato e dall’elenco dei livelli. Se la guida cambia formato, conserva gli identificativi completi.

Claude Code usa `stream-json` con strumenti disabilitati, senza persistenza e senza messaggi utente. `ClaudeCodeCatalog` accetta soltanto la risposta di controllo che corrisponde alla richiesta `initialize`. Legge `value`, `displayName`, `resolvedModel` e `supportedEffortLevels`. Se la CLI distingue alias e destinazione, offre entrambi evitando doppioni. Solo il valore scelto viene salvato. Il runner confronta la versione risolta con i modelli dichiarati in `modelUsage` quando presenti. Una sessione ripresa può riportare anche modelli di turni precedenti. Il runner verifica stato e identificatore della sessione GM e riprende solo la sessione associata alla vista.

Le impostazioni interrogano direttamente il provider quando vengono aperte o aggiornate. Per le invocazioni con un modello configurato, `AgentPreferencesStore` riutilizza per cinque minuti l’ultimo catalogo riuscito a parità di provider e percorso. Prima di inviare la richiesta, `ConfiguredAgentRunner` verifica il modello e il livello del ruolo. Una scelta mancante richiede una decisione del giocatore. La scelta predefinita senza modello esplicito funziona anche se la CLI non risponde al comando di catalogo.

## Verifica dei modelli prima della creazione

`CampaignMaterials` determina se servono traduzioni dopo il controllo delle edizioni e delle cache. Per un personaggio personalizzato `OpenCreatorAsync` verifica il modello del Traduttore solo se necessario, poi prepara i materiali prima di aprire la bozza. `CreateFromCreatorAsync` verifica i quattro ruoli di gioco e riutilizza quei materiali. Per il personaggio predefinito i controlli restano riuniti. La verifica del modello del Biografo avviene al momento della richiesta in chat.

`ConfiguredAgentRunner` acquisisce il profilo attivo, aggiorna il catalogo e valida tutte le scelte interessate prima di consumare quota. Raggruppa i ruoli per identificativo risolto se la CLI lo dichiara, altrimenti per identificativo configurato. Una scelta predefinita non risolvibile costituisce un unico gruppo separato. Il profilo di prova usa il primo livello dichiarato in ordine crescente dalla CLI. Se il modello non espone livelli, omette l’opzione. Le preferenze di gioco restano invariate.

Il Core esegue le prove in sequenza tramite `IAgentRunner.RunAsync`, senza conversazione, dati del personaggio o accesso alle viste di gioco. Un errore interrompe il ciclo e la cartella temporanea viene rimossa. Il browser riceve solo i ruoli riconosciuti e il messaggio pubblico. Il Desktop presenta anche la diagnostica sintetica. In assenza di prove esplicite, il gioco segnala una verifica non riuscita senza attribuirla all’abbonamento.

## Diagnostica delle CLI

Per le richieste di gioco Claude Code restituisce eventi `stream-json`. Il runner legge la risposta solo dall’evento finale `result`. Un processo terminato con errore non fornisce mai dati al motore. Con Claude Code 2.1.352 un limite può presentarsi con `subtype=success`, `is_error=true` e `api_error_status=429`. Il gioco cerca conferma nell’evento `rate_limit_event` con stato `rejected` per la stessa sessione. Se `overageDisabledReason` vale `org_level_disabled`, segnala che l’organizzazione ha disabilitato l’uso extra. Il solo codice di uscita 1 non permette questa diagnosi. Il gioco non cambia modello e non ripete la richiesta.

Per Claude Code il controllo della versione riconosce il suffisso `(Claude Code)`. Il processo di gioco e quello di verifica dell’accesso usano lo stesso ambiente filtrato. Le variabili per chiavi API, gateway e sostituzioni di modello non vengono ereditate. Si conserva il percorso assoluto di `CLAUDE_CONFIG_DIR` per usare il profilo scelto dal giocatore. La verifica dell’accesso precede l’invio dei contenuti della partita.

Con `claude auth status --json` il codice 1 indica la mancanza di accesso. Lo stesso numero durante una richiesta di gioco resta generico. Nella versione 2.1.352 il recupero di una sessione mancante richiede codice 1, uscita standard vuota e la sola riga diagnostica `No conversation found with session ID: <id>` con l’identificativo richiesto. Un diniego di permesso, una risposta parziale o una modifica alla wiki impediscono il nuovo tentativo.

Per le risposte strutturate il runner estrae `structured_output` dal risultato finale. Per gli schemi lunghi del Traduttore raggruppa i vincoli ripetuti delle stringhe per rispettare il limite della riga di comando di Windows. Le chiavi obbligatorie, il numero di campi e i vincoli dei segnaposto restano invariati. Il Core verifica ancora tutti i segmenti.

Ogni adattatore traduce i codici nativi in categorie di errore. Il livello comune presenta la categoria e l’eventuale riferimento diagnostico senza interpretarne il numero. Un nuovo provider parte senza associazioni predefinite. Verifica separatamente i comandi di generazione e di catalogo, anche se altre CLI restituiscono lo stesso codice.

Una causa specifica richiede un errore locale accertato o un segnale univoco del provider. Se i dati sono assenti, malformati, sconosciuti o in conflitto, il gioco indica il provider e aggiunge il codice di uscita solo se diverso da zero. Il testo libero, gli identificatori e i numeri presenti nei messaggi non dimostrano una causa. Evita di mostrare o registrare output grezzo, prompt, credenziali e contenuti della campagna.

Un processo terminato con errore può aver già prodotto testo o file parziali. Scarta quei risultati. Anche con codice zero verifica lo stato della risposta, il contenuto richiesto e l’eventuale identificatore di sessione. La CLI Codex restituisce eventi JSONL ma il testo dei suoi messaggi non permette una classificazione affidabile della causa.

Antigravity può fornire una riga JSON `AGY_ERROR` su stderr. Il runner riconosce uno stato canonico oppure una coppia esplicita di protocollo e codice. `UNAUTHENTICATED`, HTTP 401 e gRPC 16 indicano un problema di autenticazione. HTTP 429 indica il limite delle richieste. `RESOURCE_EXHAUSTED` e gRPC 8 segnalano risorse esaurite. Il codice di uscita del processo è distinto da questi codici.

L’unica eccezione all’esclusione del testo libero riguarda il recupero della conversazione del GM. Su una ripresa fallita, il runner può riconoscere una riga diagnostica completa che segnala la mancanza dell’esatto identificatore richiesto. Solo se la wiki è rimasta invariata e la diagnosi è univoca esegue un nuovo tentativo con il contesto completo, scartando gli eventuali file di risposta parziali.

## Continuità del Game Master

La sessione di preparazione include i chiarimenti e termina dopo la prima scena. La prima azione del giocatore apre una conversazione distinta, ripresa nelle richieste successive anche a gioco riaperto. Ogni conversazione mantiene lo stesso percorso di lavoro.

Prima di una chiamata al GM, il gioco registra `gm-in-corso` fuori dalla vista. Solo dopo la pubblicazione dello stato lo rinomina in `gm-confermato`. La sessione è riutilizzabile se il riferimento locale corrisponde al salvataggio e alla vista attuale. Anche il runner verifica che l’identificatore appartenga alla CLI e al percorso esatto della vista. Dopo un errore, un trasferimento, un cambio di provider o una sessione persa, il GM riparte dai dati confermati e dagli ultimi 16 messaggi di gioco. Se dopo un arresto resta una cartella in uso, il gioco ne sceglie una nuova per isolare eventuali scritture tardive.

## Primo arco

La prima richiesta all’Autore produce sei proposte. Il Core ne verifica numero, contenuto e unicità testuale, ne estrae una casualmente e salva la scelta privata in `pendingPremise`. La seconda richiesta riceve solo la scelta con il contesto della partita. Se lo sviluppo fallisce, la preparazione riparte dalla stessa premessa. La pubblicazione delle trame rimuove il valore provvisorio. Le campagne successive e le CLI non condividono sessioni dell’Autore.

## Salvataggi e recupero

Il componente interno `ICampaignFileSync` sincronizza i documenti indipendenti con un massimo di quattro operazioni concorrenti per fase. Lo stesso limite vale per le viste e per lo stato. Il motore attende la conclusione di tutti i lavori della fase anche in caso di errore o annullamento. La conferma della transazione, l’aggiornamento finale di `campagna.json` e la pulizia restano sequenziali. Il [benchmark offline](sviluppo.md#benchmark-di-sincronizzazione) permette di confrontare i limiti senza modificare la configurazione di gioco.

Le campagne sono in `%LOCALAPPDATA%\VerbaFabula\campagne\<id-ambientazione>\campagna_<numero>\`. La cartella contiene `ambientazione/`, `note.rtf` quando sono state salvate note, e `stato/`. Dentro `stato/` si trovano `campagna.json`, `storico.json`, `wiki/` e `trame/`. Le note restano fuori dalle viste di lavoro e dalle richieste alle CLI.

La cartella `stato/` mantiene un percorso stabile. Ogni salvataggio confronta i contenuti dei singoli file con la versione confermata e prepara in `.transazione/` solo le aggiunte, modifiche e rimozioni necessarie. `confermata.json` registra l’identità, la revisione e le operazioni con le impronte delle versioni attese. `dati/` contiene i nuovi contenuti in attesa di pubblicazione. La conferma è pubblicata prima di applicare le operazioni ai file, con i metadati della campagna per ultimi. Il motore confronta i byte a blocchi e sostituisce per intero ciascun file modificato. I blocchi della campagna coordinano lettori e scrittori. Dopo l’applicazione la transazione viene compattata e rimossa quando non resta lavoro.

Se un editor permette la lettura ma blocca la sostituzione di un file, l’aggiornamento di quel solo file resta in sospeso. Alla riapertura il motore ricostruisce la vista logica sovrapponendo le operazioni confermate, verificando che ogni file sia nella versione originale o in quella appena salvata. Un file modificato esternamente in modo incompatibile produce un conflitto. Conserva `.transazione/` e i suoi dati per il recupero. Quando il blocco viene rimosso, il successivo accesso completa l’applicazione.

`storico.json` registra gli scambi in ordine cronologico. Una scena risolta conserva luogo (`locationId`, `locationName`), data e ora (`day`, `month`, `year`, `time` in formato `HH:mm`) e condizioni esterne (`temperatureC`, `weather`). Le note RTF vengono salvate separatamente con aggiornamento automatico.

Il motore controlla indice, intestazioni e sezioni obbligatorie della scheda. Se la prima bozza è incompleta, il Game Master può correggerla una volta nella stessa fase di preparazione. Personalità, relazioni e obiettivi possono restare alla sola intestazione. Il nome nell'anagrafica deve corrispondere a quello della risposta. La descrizione iniziale fornita dal giocatore resta nel contesto della campagna.

Il gioco aggiorna i registri della wiki a ogni modifica, con turno, data, autore e pagine interessate. Il Curatore riceve collegamenti interrotti e pagine orfane. Le correzioni documentali alla scheda richiedono motivazioni e fonti verificabili, convalidate dal motore prima del collegamento all'indice privato.

Il catalogo identifica ogni scenario con il nome della cartella in `ambientazioni/`. Le cartelle linguistiche contengono le singole edizioni. Per la lingua narrativa il Core sceglie la variante esatta, altrimenti usa come sorgente l’inglese o, se assente, la prima variante per codice in ordine ordinale. Per i nove prompt e i termini cerca la raccolta esatta in `prompts/<lingua>/` e usa l’inglese come sorgente per le altre lingue. La selezione dei due gruppi è indipendente.

Il Core prepara lo scenario e i prompt in `.creazione-*`. La variante installata ha precedenza su qualsiasi traduzione in cache. Per ogni file ancora da tradurre il Core esegue in sequenza una chiamata a `IAgentRunner.RunAsync` con ruolo `Translator`, senza conversazione persistente. Il campo `TranslationFile` identifica il documento da tradurre. La CLI può consultare in sola lettura `materiali/scenario/` e `materiali/sys_prompts/`, con i percorsi indicizzati in `fonti/elenco-file.md`. Il Core estrae le parti traducibili di quel documento e le richiede insieme tramite uno schema JSON. Dopo ogni chiamata verifica che la vista sia rimasta intatta, ricompone il file preservando la struttura e salva nella vista il risultato convalidato. Le chiamate successive possono così leggere le traduzioni già completate. Ogni esecuzione della CLI può comportare più richieste interne al modello. Il Core controlla il risultato dichiarato e verifica l’insieme dei file, i metadati, la struttura Markdown, i collegamenti, i nomi protetti, i segnaposto e i termini. Il profilo scritto dal giocatore viene applicato solo nella copia destinata alla sua campagna.

Il Core decide per ciascun gruppo se la lingua di origine coincide con quella richiesta e se esiste una traduzione integra. Il catalogo riusa questa regola e le stesse impronte della creazione. Application pubblica `SettingEntry.TranslationNeeded`. Al cambio della preferenza narrativa pubblica subito una stima prudenziale, poi verifica la cache in background senza trattenere il lock di sessione. Un esito relativo a un catalogo superato viene scartato. La creazione ricontrolla sempre i materiali, anche se l’anteprima era aggiornata.

Per le [anteprime del catalogo](ambientazioni.md#installazione-e-anteprime), `SettingInfo.Preview` sceglie tra i manifesti già caricati la lingua esatta dell’interfaccia o il primo codice in ordine alfabetico. Application usa la lingua dei menu al momento di pubblicare `SettingEntry.Title` e `SettingEntry.Description` per Desktop e Web. Cambiare solo la lingua dei menu conserva l’edizione narrativa, il personaggio predefinito e l’esito della verifica delle traduzioni.

La cache si trova in `%LOCALAPPDATA%\VerbaFabula\multilang\<lingua>\`. Per il vietnamita, `vie/scenario/high_fantasy/` contiene il manifesto, il personaggio predefinito e la wiki iniziale. `vie/sys_prompts/` contiene i nove file Markdown, incluso `pg-creator.md`, e `terms.json`. Le lingue personalizzate usano il prefisso `und-` e un hash del nome. Ciascun gruppo ha un indice `.translation-cache.json` con la versione del formato, l’impronta SHA-256 dei sorgenti e quelle delle traduzioni. Il gioco ricalcola le impronte sui contenuti, pubblica i gruppi validati sotto lock e ricostruisce solo i gruppi mancanti, cambiati o danneggiati. Il percorso diretto del personaggio predefinito tollera errori di pubblicazione della cache. L’editor personalizzato si apre solo dopo la rilettura e la verifica delle nuove traduzioni su disco. Su errore il PC conserva in memoria i gruppi non salvati e riprova la scrittura se le impronte delle fonti coincidono. Le copie esistenti nelle campagne sono indipendenti dalla cache.

Il gioco pubblica la cartella completa solo dopo aver verificato i materiali. Assegna il numero sotto lock dopo le operazioni IA. Ogni salvataggio contiene la lingua e i termini narrativi in `stato/campagna.json`, il manifesto della copia con il titolo tradotto e i prompt locali in `prompts/`. Le viste WPF e Web traducono i messaggi applicativi nella lingua dell’interfaccia. Le palette WPF sono definite in `src/VerbaFabula.Desktop/Theme/Palette.xaml` e referenziate tramite risorse condivise.
