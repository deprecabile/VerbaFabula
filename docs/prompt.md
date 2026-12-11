# Prompt di sistema

I prompt sono file Markdown UTF-8 condivisi da tutte le ambientazioni. All'avvio dai sorgenti si trovano nella cartella `prompts` alla radice del progetto. Nel pacchetto sono distribuiti nella cartella `prompts` accanto a `VerbaFabula.exe`.

| File | Ruolo |
| --- | --- |
| [comuni.md](../prompts/comuni.md) | Istruzioni condivise, fonti e stato del turno. |
| [wiki.md](../prompts/wiki.md) | Consultazione, visibilità e scrittura della wiki. |
| [curatore.md](../prompts/curatore.md) | Revisione della continuità documentale. |
| [creazione-personaggio.md](../prompts/creazione-personaggio.md) | Creazione del protagonista e correzione della scheda iniziale. |
| [ideazione.md](../prompts/ideazione.md) | Proposta delle sei premesse candidate per il primo arco. |
| [game-master.md](../prompts/game-master.md) | Narrazione, tempo, meteo, wiki e risposta del Game Master. |
| [autore.md](../prompts/autore.md) | Preparazione dell'arco principale e delle vicende locali. |
| [consulente.md](../prompts/consulente.md) | Consulenza a tempo fermo e uso delle fonti pubbliche. |

Il motore rilegge le istruzioni comuni, le convenzioni della wiki e il prompt del ruolo e della fase a ogni richiesta, anche quando riprende una conversazione. Le modifiche ai file si applicano senza ricompilare o riavviare. Se un file manca o è vuoto, il gioco mostra il percorso e permette di riprovare dopo averlo corretto.

Gli schemi JSON e i controlli sui dati restano nel motore. Un prompt può guidare il contenuto della risposta, ma non sostituisce le verifiche di struttura e coerenza applicate dal gioco. Modifica i file sorgente nella cartella `prompts` per mantenere le modifiche anche nelle release successive.
