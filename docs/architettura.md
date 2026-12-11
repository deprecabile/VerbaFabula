# Architettura

La soluzione `VerbaFabula.slnx` separa il motore narrativo, i runner delle CLI, l'interfaccia Windows e i controlli offline.

| Progetto | Responsabilità |
| --- | --- |
| `src/VerbaFabula.Core/` | Risoluzione dei turni, campagne e salvataggi, wiki, ambientazioni e dati di gioco. |
| `src/VerbaFabula.Agents/` | Avvio delle CLI Codex e Antigravity e caricamento dei profili per ruolo. |
| `src/VerbaFabula.Desktop/` | Applicazione WPF, finestre, chat, diario e impostazioni. Stili e palette in `Theme/`. |
| `tests/VerbaFabula.Checks/` | Controlli eseguibili con fixture temporanee e provider simulati. |

Il Desktop invia le azioni al motore. Il motore invoca i modelli attraverso un solo metodo, `IAgentRunner.RunAsync(request, ct)`. La richiesta contiene ruolo, istruzioni, contesto, eventuale schema JSON, conversazione e cartella di lavoro. La risposta contiene il testo e un eventuale identificatore opaco. Il Core conserva l’identificatore senza interpretarlo. Il provider attivo traduce le richieste in opzioni, permessi e sessioni della propria CLI.

## Integrare una nuova CLI

Queste regole valgono anche per un futuro adattatore, ad esempio per Claude Code.

1. Verifica sulla versione supportata le opzioni non interattive, i canali di risposta, i codici di uscita e i limiti dei permessi. Documenta quali segnali sono affidabili e quali dipendono dalla versione.
2. Implementa il runner in `VerbaFabula.Agents` e registralo nella configurazione e nella selezione del provider. Incapsula anche il catalogo dei modelli e la traduzione degli errori. Mantieni invariato il contratto di invocazione. Il Core, i prompt e la schermata di gioco devono funzionare senza conoscere le opzioni della nuova CLI.
3. Avvia la CLI nella vista esatta del ruolo. Isola i file tecnici e le directory temporanee. Verifica con file di prova che le scritture non possano raggiungere i salvataggi o le altre viste. Affida al Core la validazione e la pubblicazione delle modifiche.
4. Associa ogni sessione alla CLI, alla campagna e al percorso della fase corretta. Riprendi soltanto l’identificatore richiesto. Scarta le risposte parziali e impedisci che una bozza di un tentativo precedente venga accettata da quello successivo.
5. Distingui l’esito del processo, lo stato dichiarato dal servizio e la validità della risposta. Aggiungi una prova offline per ogni diagnosi specifica e una controprova con dati ambigui. Simula anche cancellazione, timeout, ripresa e cambio di campagna. Mantieni separate le [prove con CLI autenticate](sviluppo.md).

## Ruoli e viste di lavoro

La CLI parte in `%LOCALAPPDATA%\VerbaFabula\workspace\<id-campagna>-<hash-percorso>\<vista>\`. L’identificatore distingue anche le partite della stessa ambientazione. Il percorso distingue le copie di uno stesso salvataggio. Prima di ciascuna fase il gioco ripopola la vista dai dati confermati. A fine richiesta ne rimuove il contenuto. In caso di correzione della scheda, la seconda richiesta lavora sulla bozza della prima.

| Vista | Fonti disponibili | Modifiche accettate |
| --- | --- | --- |
| `preparazione/` | Wiki completa, ambientazione, diario, scene e trame | Scheda durante la creazione, wiki durante l’apertura |
| `game-master/` | Stesse fonti della preparazione | Wiki nelle scene risolte |
| `consulente/` | Wiki pubblica, diario, scene e consulenze | Nessuna |
| `autore/` | Wiki completa, ambientazione, diario, scene e trame | Nessuna |
| `curatore/` | Stesse fonti dell’Autore | Wiki, con rapporto obbligatorio per correzioni della scheda |

`fonti/elenco-file.md` elenca soltanto i documenti presenti nella vista. Permette di orientarsi anche quando la CLI supporta la lettura di un file ma non elenca le cartelle. Le note personali e i file di salvataggio restano fuori dalla vista. I prompt chiedono di consultare solo le fonti assegnate. Le autorizzazioni effettive di lettura esterna dipendono dalla CLI.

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

Le campagne sono in `%LOCALAPPDATA%\VerbaFabula\campagne\<id-ambientazione>\campagna_<numero>\`. La cartella contiene `ambientazione/`, `note.rtf` quando sono state salvate note, e `stato/`. Dentro `stato/` si trovano `campagna.json`, `storico.json`, `wiki/` e `trame/`. Le note restano fuori dalle viste di lavoro e dalle richieste alle CLI.

Per ogni fase salvata il motore ricostruisce in `.stato-nuovo` una copia completa dai dati di gioco e dalle modifiche convalidate della wiki. Le viste dei ruoli restano separate. Il motore sposta lo stato attuale in `.stato-precedente` e poi rinomina la copia come `stato`. Se il processo si interrompe fra le due operazioni, il caricamento convalida e ripristina la copia precedente. Una cartella `.stato-nuovo` rimasta sul disco non costituisce mai un salvataggio confermato.

Su Windows una pagina aperta in un editor può impedire la rinomina di `stato`. In questo caso il motore pubblica la copia completa in `.stato-confermato`. Questa versione ha precedenza anche alla riapertura, dopo la verifica dell’identità della campagna, della revisione e dei contenuti. Gli aggiornamenti successivi usano `.stato-confermato-precedente` per il recupero durante lo scambio. Appena possibile, una lettura del catalogo o della partita oppure un salvataggio riporta la versione confermata in `stato`. Il riallineamento avviene localmente, senza invocare le CLI.

`storico.json` registra gli scambi in ordine cronologico. Una scena risolta conserva luogo (`locationId`, `locationName`), data e ora (`day`, `month`, `year`, `time` in formato `HH:mm`) e condizioni esterne (`temperatureC`, `weather`). Le note RTF vengono salvate separatamente con aggiornamento automatico.

Il motore controlla indice, intestazioni e sezioni obbligatorie della scheda. Se la prima bozza è incompleta, il Game Master può correggerla una volta nella stessa fase di preparazione. Personalità, relazioni e obiettivi possono restare alla sola intestazione. Il nome nell'anagrafica deve corrispondere a quello della risposta. La descrizione iniziale fornita dal giocatore resta nel contesto della campagna.

Il gioco aggiorna i registri della wiki a ogni modifica, con turno, data, autore e pagine interessate. Il Curatore riceve collegamenti interrotti e pagine orfane. Le correzioni documentali alla scheda richiedono motivazioni e fonti verificabili, convalidate dal motore prima del collegamento all'indice privato.

I prompt sono risorse esterne riletti a ogni richiesta. Le palette WPF sono definite in `src/VerbaFabula.Desktop/Theme/Palette.xaml` e referenziate tramite risorse condivise.
