# Architettura

La soluzione `VerbaFabula.slnx` separa il motore narrativo, la sessione applicativa, i runner delle CLI, l'interfaccia Windows e i controlli offline.

| Progetto | Responsabilità |
| --- | --- |
| `src/VerbaFabula.Core/` | Risoluzione dei turni, campagne e salvataggi, wiki, ambientazioni e dati di gioco. |
| `src/VerbaFabula.Application/` | Sessione condivisa, cataloghi, comandi di gioco, avanzamento e coordinamento delle note. Dipende solo da Core. |
| `src/VerbaFabula.Agents/` | Avvio delle CLI Codex e Antigravity e caricamento dei profili per ruolo. |
| `src/VerbaFabula.Desktop/` | Applicazione WPF, finestre, chat, diario e impostazioni. Stili e palette in `Theme/`. |
| `tests/VerbaFabula.Checks/` | Controlli eseguibili con fixture temporanee e provider simulati. |
| `tests/VerbaFabula.WpfChecks/` | Prove di reattività della finestra Windows con agenti simulati. |

## Sessione applicativa

All'avvio il Desktop costruisce un solo `GameSessionManager` e passa `IGameSession` alla finestra. La sessione mantiene il blocco della campagna dalla creazione o apertura fino al ritorno al menu o all'arresto. Una vista si iscrive a `StateChanged`, legge `Current` e applica soltanto versioni successive a quella visualizzata. Le notifiche arrivano in ordine fuori dal thread grafico. Scollegare un osservatore lascia proseguire il lavoro. La chiusura dell'applicazione richiede esplicitamente `ShutdownAsync`.

La sessione accetta un comando di gioco alla volta e rifiuta subito quelli concorrenti. Il catalogo assegna identificatori opachi alle selezioni. Ogni apertura genera un nuovo `SessionId` e ogni comando riceve un `OperationId` per indirizzare l'annullamento. Un comando proveniente da una vecchia apertura non può agire sulla nuova partita. Le viste ricevono scena, storico, diario, scheda e comandi disponibili. I percorsi dei salvataggi, i riferimenti alle conversazioni IA e le trame private restano interni.

La sessione mostra anche i turni confermati mentre il Curatore è al lavoro. L'esito del comando distingue un'interruzione della preparazione dall'effettiva registrazione del messaggio. Solo la vista che ha inviato la bozza può cancellarla, se `MessageRecorded` è vero e il testo è ancora quello inviato.

`SessionNotes` coordina separatamente l'accesso a `note.rtf`. Un solo `INotesEditor` può modificarlo. Gli altri possono leggere l'ultima versione salvata e riaprirla al cambio di revisione. Il contesto dell'editor serializza importazione, acquisizione e notifiche delle modifiche. WPF converte il documento RTF. La perdita del focus salva mantenendo l'esclusiva, mentre l'uscita dalla scheda la cede dopo il salvataggio. Se la scrittura fallisce, l'editor conserva le modifiche fino al recupero o allo scarto esplicito. Il contenuto resta fuori dallo stato generale e dalle richieste IA.

Il motore invoca i modelli attraverso un solo metodo, `IAgentRunner.RunAsync(request, ct)`. La richiesta contiene ruolo, istruzioni, contesto, eventuale schema JSON, conversazione e cartella di lavoro. La risposta contiene il testo e un eventuale identificatore opaco. Il Core conserva l’identificatore senza interpretarlo. Il provider attivo traduce le richieste in opzioni, permessi e sessioni della propria CLI.

## Integrare una nuova CLI

Queste regole valgono anche per un futuro adattatore, ad esempio per Claude Code.

1. Verifica sulla versione supportata le opzioni non interattive, i canali di risposta, i codici di uscita e i limiti dei permessi. Documenta quali segnali sono affidabili e quali dipendono dalla versione.
2. Implementa il runner in `VerbaFabula.Agents` e registralo nella configurazione e nella selezione del provider. Incapsula anche il catalogo dei modelli e la traduzione degli errori. Mantieni invariato il contratto di invocazione. Il Core, i prompt e la schermata di gioco devono funzionare senza conoscere le opzioni della nuova CLI.
3. Avvia la CLI nella vista esatta del ruolo. Isola i file tecnici e le directory temporanee. Verifica con file di prova che le scritture non possano raggiungere i salvataggi o le altre viste. Affida al Core la validazione e la pubblicazione delle modifiche.
4. Associa ogni sessione alla CLI, alla campagna e al percorso della fase corretta. Riprendi soltanto l’identificatore richiesto. Scarta le risposte parziali e impedisci che una bozza di un tentativo precedente venga accettata da quello successivo.
5. Distingui l’esito del processo, lo stato dichiarato dal servizio e la validità della risposta. Aggiungi una prova offline per ogni diagnosi specifica e una controprova con dati ambigui. Simula anche cancellazione, timeout, ripresa e cambio di campagna. Mantieni separate le [prove con CLI autenticate](sviluppo.md).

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

Codex usa la sandbox MXC di Windows con accesso ai componenti di sistema necessari e alla sola vista del ruolo. Antigravity usa un agente locale con strumenti nativi abilitati per ruolo, una sola cartella di lavoro e una directory temporanea privata. I profili richiedono che le scritture degli strumenti restino nella vista autorizzata. Il rispetto di questi limiti dipende dalla versione e dalle regole amministrative della CLI. Il motore importa soltanto la wiki prevista per la fase. Le rimozioni passano per `removePages`, un elenco di percorsi della wiki che il motore applica in memoria. Le eliminazioni dirette e le modifiche ai registri sono rifiutate.

## Diagnostica delle CLI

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

I prompt sono risorse esterne riletti a ogni richiesta. Le palette WPF sono definite in `src/VerbaFabula.Desktop/Theme/Palette.xaml` e referenziate tramite risorse condivise.
