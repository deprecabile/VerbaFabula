# Manuale di gioco

VerbaFabula è un gioco di ruolo narrativo in italiano. Scrivi al Game Master per agire nel mondo e al Consulente per ragionare a tempo fermo. Il Consulente non fa avanzare il turno. Una campagna si salva automaticamente e mantiene la propria scheda, il diario, le conversazioni e la wiki.

## Installazione e accesso

La versione distribuita è per Windows x64. Estrai l'intera cartella del pacchetto e avvia `VerbaFabula.exe`. Non spostare l'eseguibile fuori dalla sua cartella, perché ambientazioni, prompt e impostazioni di progetto sono distribuiti accanto ad esso.

Su Windows, la CLI Codex deve supportare la sandbox MXC usata dal gioco. Antigravity usa le autorizzazioni native configurate per la vista del ruolo.

Il gioco invia le richieste alla CLI scelta nelle **Impostazioni IA**. Con OpenAI Codex, installa la CLI, esegui `codex login` e controlla l'accesso con `codex login status`. Con Google Antigravity, avvia `agy` e completa l'accesso. Nel gioco scegli il provider, quindi modello e livello di ragionamento per Game Master, Consulente, Autore e Curatore. Le modifiche valgono dalle richieste successive e puoi cambiare provider durante una campagna.

Se una CLI termina con un errore, il gioco mostra una diagnosi sintetica senza esporre log grezzi. Se la sessione del Game Master richiesta per la ripresa non esiste più, il gioco tenta automaticamente una volta dal contesto salvato.

Il gioco salva le tue scelte in `%LOCALAPPDATA%\VerbaFabula\agenti.json`. Se il file manca usa i valori predefiniti. Se contiene dati danneggiati o incompatibili, lo archivia nella stessa cartella con data e suffisso `.bak`, ripristina le impostazioni e mostra il percorso della copia e la CLI attiva. Se avevi già avviato un’azione puoi scegliere se inviarla alla CLI ripristinata.

Se Windows impedisce di leggere il file o di salvarne una copia, il gioco segnala il problema e interrompe la richiesta. Controlla i permessi, l’eventuale blocco da parte di un altro programma e lo spazio libero.

## Creare una campagna

Scegli **Nuova campagna**, seleziona un'ambientazione e crea un protagonista oppure scegli quello predefinito. Per un personaggio personale, descrivi chi è e cosa desideri per lui. Il Game Master prepara la scheda e può chiedere chiarimenti. Rispondi nella chat al turno zero. I chiarimenti restano nello storico e non fanno avanzare il turno. Dopo il salvataggio della scheda valida, l'Autore prepara l'arco principale e le vicende locali. Il Game Master apre la prima scena.

Per il primo arco l’Autore propone sei idee distinte. In una seconda richiesta sviluppa quella estratta a caso insieme alle trame locali. Il gioco conserva la scelta in privato finché le trame non sono pronte. Se la preparazione si interrompe, usa **Riprendi preparazione** per ripartire dallo stato salvato senza rifare la scheda. Le storie possono comunque avere elementi in comune. Gli archi seguenti tengono conto degli eventi della partita.

La scheda di un personaggio personale parte dalla descrizione inviata e conserva spazi, paragrafi e formattazione Markdown. Le informazioni successive possono completarla. Per il personaggio predefinito, il profilo originale resta nell'ambientazione e viene copiato nella campagna solo quando lo scegli.

## Giocare e consultare

Scrivi al Game Master nella chat per compiere un'azione. Una richiesta di chiarimento non cambia scena o turno e la risposta completa l'azione in attesa. Il Consulente risponde a tempo fermo usando le informazioni della campagna accessibili al suo ruolo. La chat supporta paragrafi, grassetto ed elenchi puntati.

La scheda completa e le sue sezioni sono disponibili in **Diario → Scheda e inventario**. Il gioco la mantiene nella wiki pubblica della campagna. Le sezioni comprendono anagrafica, aspetto, biografia, capacità, inventario, finanze, condizioni, personalità, relazioni e obiettivi.

Usa **Cerca nella chat** per ritrovare le conversazioni. Lo storico `storico.json` registra gli scambi del giocatore con il Game Master e il Consulente, in ordine. Mostra inoltre luogo, data, ora e meteo della scena.

## Campagne, wiki e dati locali

Ogni campagna possiede una copia indipendente dell'ambientazione. La wiki distingue informazioni pubbliche da segreti riservati e si arricchisce con pagine per impegni, scoperte, relazioni ed eventi. Gli indici e i registri delle due sezioni sono gestiti dal gioco. Un Curatore controlla la continuità documentale periodicamente, alla chiusura o all'abbandono di un arco.

I dati si trovano sotto `%LOCALAPPDATA%\VerbaFabula\campagne\<id-ambientazione>\campagna_<numero>\`. La cartella contiene `ambientazione/`, `stato/` e, dopo il primo salvataggio, `note.rtf`. Dentro `stato/` trovi `campagna.json`, `storico.json`, `wiki/` e `trame/`. La wiki pubblica inizia da `stato/wiki/pubblica/indice.md`. Le cartelle `stato/wiki/privata/` e `stato/trame/` possono contenere spoiler. Il gioco mantiene viste di lavoro distinte per i ruoli in `%LOCALAPPDATA%\VerbaFabula\workspace\`. Restano sul disco fino all’eliminazione della campagna e vengono riallineate ai dati confermati prima di ogni richiesta. Le note personali non entrano in queste viste. `workspace.txt`, nella cartella della campagna, riporta la chiave della cartella di lavoro ed è solo informativo.

Puoi tenere aperta una pagina della wiki in lettura mentre giochi. Se l’editor permette la lettura ma impedisce la sostituzione, il gioco conserva la modifica in `.transazione/` e aggiorna subito gli altri file. La pagina aperta può mostrare una versione precedente. Chiudi il file e riapri la campagna oppure prosegui il gioco per completare l’aggiornamento. Se compare un conflitto, il file sul disco non corrisponde più a nessuna delle versioni previste. Conserva una copia dell’intera cartella, inclusa `.transazione/`. Se hai modificato un file nell’editor, salva il tuo lavoro altrove e ripristina il file originale prima di riprovare.

Copia l'intera cartella della campagna a gioco chiuso per fare un backup o trasferire la partita. Includi anche le cartelle che iniziano con un punto, perché `.transazione/` può contenere modifiche confermate non ancora applicate ai file. Dopo un’interruzione riapri la partita e controlla l’ultimo scambio salvato prima di ripetere un’azione. Se la conversazione del GM è rimasta in sospeso, il gioco ne apre una nuova usando lo stato confermato. Per una preparazione interrotta usa **Riprendi preparazione**. Quando sposti la campagna, `workspace.txt` viene aggiornato al successivo caricamento.

## Note personali

Apri **Note** accanto al Consulente per tenere appunti locali in formato RTF. L'editor supporta grassetto, corsivo, sottolineato ed elenchi. Le note si salvano dopo tre secondi di inattività, quando cambi scheda o torni al menu e alla chiusura.

Il file `note.rtf` è nella cartella della campagna, accanto a `ambientazione/` e `stato/`. Le note non sono cifrate e non vengono inviate al Game Master, al Consulente, all'Autore o al Curatore. Se il salvataggio fallisce, l’editor segnala il problema e riprova dopo 10 secondi. All’uscita puoi riprovare, tornare alle note per copiarle oppure confermare di voler scartare le modifiche. Se il file non è leggibile, puoi continuare a giocare mentre l'editor resta disabilitato per proteggere l'originale.

## Revisioni della wiki

Per impostazione predefinita il Curatore interviene ogni 25 turni e quando un arco principale si chiude o viene abbandonato. Se due scadenze coincidono, esegue una sola revisione. Puoi cambiare l'intervallo in `gioco.settings.json`, accanto all'eseguibile o alla radice del progetto.

```json
{
  "wikiReviewIntervalTurns": 25
}
```

Usa un intero positivo. Se il file manca, si usa 25. Se è illeggibile o contiene un valore non valido, il gioco mostra un avviso. Se una revisione fallisce, la wiki precedente resta valida e la revisione può essere ritentata alla riapertura, dopo il turno successivo o con **Riprendi preparazione**.

A fine arco, se la revisione fallisce anche al tentativo esplicito, l’Autore può proseguire con l’ultima wiki salvata. La revisione rimane in sospeso.
