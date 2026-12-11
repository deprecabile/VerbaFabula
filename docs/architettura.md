# Architettura

La soluzione `VerbaFabula.slnx` separa il motore narrativo, i runner delle CLI, l'interfaccia Windows e i controlli offline.

| Progetto | Responsabilità |
| --- | --- |
| `src/VerbaFabula.Core/` | Risoluzione dei turni, campagne e salvataggi, wiki, ambientazioni e dati di gioco. |
| `src/VerbaFabula.Agents/` | Avvio delle CLI Codex e Antigravity e caricamento dei profili per ruolo. |
| `src/VerbaFabula.Desktop/` | Applicazione WPF, finestre, chat, diario e impostazioni. Stili e palette in `Theme/`. |
| `tests/VerbaFabula.Checks/` | Controlli eseguibili con fixture temporanee e provider simulati. |

Il Desktop invia le azioni al motore. Il motore invoca i modelli attraverso un solo metodo, `IAgentRunner.RunAsync(request, ct)`. La richiesta contiene ruolo, istruzioni, contesto, eventuale schema JSON, conversazione e cartella di lavoro. La risposta contiene il testo e un eventuale identificatore opaco. Il Core conserva l’identificatore senza interpretarlo. Il provider attivo traduce le richieste in opzioni, permessi e sessioni della propria CLI.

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

## Continuità del Game Master

La sessione di preparazione include i chiarimenti e termina dopo la prima scena. La prima azione del giocatore apre una conversazione distinta, ripresa nelle richieste successive anche a gioco riaperto. Ogni conversazione mantiene lo stesso percorso di lavoro.

Prima di una chiamata al GM, il gioco registra `gm-in-corso` fuori dalla vista. Solo dopo la pubblicazione dello stato lo rinomina in `gm-confermato`. La sessione è riutilizzabile se il riferimento locale corrisponde al salvataggio e alla vista attuale. Anche il runner verifica che l’identificatore appartenga alla CLI e al percorso esatto della vista. Dopo un errore, un trasferimento, un cambio di provider o una sessione persa, il GM riparte dai dati confermati e dagli ultimi 16 messaggi di gioco. Se dopo un arresto resta una cartella in uso, il gioco ne sceglie una nuova per isolare eventuali scritture tardive.

## Primo arco

La prima richiesta all’Autore produce sei proposte. Il Core ne verifica numero, contenuto e unicità testuale, ne estrae una casualmente e salva la scelta privata in `pendingPremise`. La seconda richiesta riceve solo la scelta con il contesto della partita. Se lo sviluppo fallisce, la preparazione riparte dalla stessa premessa. La pubblicazione delle trame rimuove il valore provvisorio. Le campagne successive e le CLI non condividono sessioni dell’Autore.

## Salvataggi e recupero

Le campagne sono in `%LOCALAPPDATA%\VerbaFabula\campagne\<id-ambientazione>\campagna_<numero>\`. La cartella contiene `ambientazione/`, `note.rtf` quando sono state salvate note, e `stato/`. Dentro `stato/` si trovano `campagna.json`, `storico.json`, `wiki/` e `trame/`. Le note restano fuori dalle viste di lavoro e dalle richieste alle CLI.

Per pubblicare un aggiornamento il motore scrive prima una copia completa in `.stato-nuovo`, sposta lo stato attuale in `.stato-precedente` e poi rinomina la copia come `stato`. In caso di interruzione, al caricamento il motore convalida e ripristina lo stato precedente quando quello pubblicato manca. Le modifiche non ancora salvate non vengono presentate come completate.

`storico.json` registra gli scambi in ordine cronologico. Una scena risolta conserva luogo (`locationId`, `locationName`), data e ora (`day`, `month`, `year`, `time` in formato `HH:mm`) e condizioni esterne (`temperatureC`, `weather`). Le note RTF vengono salvate separatamente con aggiornamento automatico.

Il motore controlla indice, intestazioni e sezioni obbligatorie della scheda. Se la prima bozza è incompleta, il Game Master può correggerla una volta nella stessa fase di preparazione. Personalità, relazioni e obiettivi possono restare alla sola intestazione. Il nome nell'anagrafica deve corrispondere a quello della risposta. La descrizione iniziale fornita dal giocatore resta nel contesto della campagna.

Il gioco aggiorna i registri della wiki a ogni modifica, con turno, data, autore e pagine interessate. Il Curatore riceve collegamenti interrotti e pagine orfane. Le correzioni documentali alla scheda richiedono motivazioni e fonti verificabili, convalidate dal motore prima del collegamento all'indice privato.

I prompt sono risorse esterne riletti a ogni richiesta. Le palette WPF sono definite in `src/VerbaFabula.Desktop/Theme/Palette.xaml` e referenziate tramite risorse condivise.
