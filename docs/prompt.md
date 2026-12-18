# Prompt di sistema

I prompt sono file Markdown UTF-8 condivisi da tutte le ambientazioni. La cartella `prompts/<lingua>/` contiene nove istruzioni narrative e il dizionario `terms.json`. La tabella rimanda all’edizione italiana e al prompt di servizio del Traduttore. All'avvio dai sorgenti si trovano nella cartella `prompts` alla radice del progetto. Nel pacchetto sono distribuiti nella cartella `prompts` accanto a `VerbaFabula.exe`.

| File | Ruolo |
| --- | --- |
| [comuni.md](../prompts/ita/comuni.md) | Istruzioni condivise, fonti e stato del turno. |
| [wiki.md](../prompts/ita/wiki.md) | Consultazione, visibilità e scrittura della wiki. |
| [curatore.md](../prompts/ita/curatore.md) | Revisione della continuità documentale. |
| [creazione-personaggio.md](../prompts/ita/creazione-personaggio.md) | Creazione del protagonista e correzione della scheda iniziale. |
| [ideazione.md](../prompts/ita/ideazione.md) | Proposta delle sei premesse candidate per il primo arco. |
| [game-master.md](../prompts/ita/game-master.md) | Narrazione, tempo, meteo, wiki e risposta del Game Master. |
| [autore.md](../prompts/ita/autore.md) | Preparazione dell'arco principale e delle vicende locali. |
| [consulente.md](../prompts/ita/consulente.md) | Consulenza a tempo fermo e uso delle fonti pubbliche. |
| [pg-creator.md](../prompts/ita/pg-creator.md) | Il Biografo aiuta a descrivere il protagonista e risponde alle domande sull’ambientazione. |
| [traduttore.md](../prompts/traduttore.md) | Traduzione controllata di materiali e istruzioni nella lingua scelta per la campagna. |

Il gioco usa la raccolta nella lingua della campagna anche quando deve tradurre l’ambientazione. Se manca la raccolta, cerca una traduzione valida nella cache o la prepara dall’inglese. Le chiavi di [terms.json](../prompts/ita/terms.json) e i segnaposto numerici devono coincidere in tutte le edizioni.

Il Biografo usa il file `pg-creator.md` della raccolta preparata nella lingua narrativa, anche quando il giocatore usa i menu in un’altra lingua. Se manca l’edizione, il Traduttore traduce anche questo file dall’inglese prima dell’apertura dell’editor. Il Biografo consulta solo la wiki pubblica dell’ambientazione.

Alla creazione il motore copia i nove prompt narrativi in `prompts/` nella cartella della campagna. Durante la partita legge i prompt locali a ogni richiesta, anche quando riprende una conversazione. Le campagne esistenti conservano i propri materiali. Il prompt di servizio `traduttore.md` resta nella radice di `prompts/` dell’installazione.

Il Traduttore riceve la lingua di destinazione e il percorso relativo di un solo file per invocazione. Può leggere l’intera copia di lavoro, comprese le traduzioni già completate. Il Core conserva prefissi, rientri, interruzioni di riga e separatori delle tabelle. Invia la prosa per righe o celle, mantenendo nello stesso testo articoli, preposizioni e parole che circondano nomi e formattazione.

In ciascuna riga i marcatori numerati rimandano all’elenco `protected` dei nomi, degli elementi Markdown e dei riferimenti tecnici. Per esempio, se `Auren` è un nome protetto, il modello può rendere `a nord dell'⟦1⟧` come `al norte de ⟦1⟧`. La risposta JSON deve conservare tutti gli identificatori di riga e ogni marcatore una sola volta nell’ordine originale.

Per mantenere compatto lo schema JSON, il gioco specifica l’ordine dei marcatori per un massimo di 20 occorrenze per documento dell’ambientazione e 64 per prompt tecnico. Dà precedenza ai segmenti più densi tra quelli con al massimo otto marcatori. Nei prompt raggruppa le sequenze di identificatori tecnici separati da virgole e, nelle righe ricche di codice, distingue le frasi complete senza aggiungere chiamate alla CLI. Il Core verifica comunque la sequenza di ogni riga, reinserisce gli elementi protetti e convalida il Markdown. Se una riga contiene solo un collegamento di navigazione, l’intera etichetta tradotta resta cliccabile.

Il gioco verifica anche i file recuperati dalla cache. La descrizione del personaggio scritta dal giocatore resta esclusa dalla traduzione. I termini narrativi in `stato/campagna.json` forniscono etichette e intestazioni coerenti per la scheda, i registri e i resoconti.

Gli schemi JSON e i controlli sui dati restano nel motore. Un prompt può guidare il contenuto della risposta, ma non sostituisce le verifiche di struttura e coerenza applicate dal gioco. Modifica i file sorgente nella cartella `prompts` per mantenere le modifiche anche nelle release successive.

Resta aperta la [verifica della terminologia narrativa fra file](terminologia-narrativa.md).
