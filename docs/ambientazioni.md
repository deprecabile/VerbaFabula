# Ambientazioni

Le ambientazioni definiscono il mondo iniziale e le fonti che gli agenti possono consultare. Nel repository si trovano sotto `ambientazioni/`. Nel pacchetto sono incluse nella cartella `ambientazioni` accanto all'eseguibile. Ogni campagna riceve una copia indipendente della sola edizione scelta o tradotta. La wiki della campagna può poi evolvere durante il gioco.

## Struttura di un pacchetto

Il catalogo presenta una voce per cartella di ambientazione. Dentro ogni cartella crea una sottocartella per lingua, anche per un mondo disponibile in una sola lingua. Per esempio, un pacchetto italiano e inglese ha questa struttura.

```text
ambientazioni/
  porto-lunare/
    ita/
      ambientazione.json
      personaggio.md
      wiki/
        pubblica/indice.md
        privata/indice.md
    eng/
      ambientazione.json
      personaggio.md
      wiki/
        pubblica/indice.md
        privata/indice.md
```

Usa il codice normalizzato in minuscolo sia nel nome della sottocartella sia in `language`. La cartella dello scenario contiene solo le varianti linguistiche. Un manifesto alla radice, lingue duplicate, percorsi collegati o codici discordanti rendono il pacchetto non valido.

Ogni variante v2 contiene `ambientazione.json`, `personaggio.md` e una wiki Markdown UTF-8 organizzata in `wiki/pubblica/` e `wiki/privata/`. Il gioco distingue le informazioni pubbliche dai segreti in base alla cartella che contiene ciascuna pagina. Il manifesto descrive il mondo iniziale.

```json
{
  "formatVersion": 2,
  "language": "ita",
  "title": "Città orbitale",
  "description": "Un porto artificiale sull'orlo dello sciopero.",
  "startLocation": "porto-orbitale",
  "calendar": "gregorian",
  "startYear": 6541,
  "defaultCharacter": "Ada"
}
```

`language` è il codice linguistico ISO a tre lettere (per esempio `ita`, `eng`, `por`, `vie`), con eventuale suffisso per una variante come `por-br`. Identifica la lingua dei testi del manifesto, del profilo predefinito e delle pagine iniziali. Il campo è obbligatorio. `properNames` è un elenco facoltativo di nomi da preservare nella traduzione. Il gioco cerca la lingua esatta della campagna, compreso l'eventuale suffisso. Se manca, usa come sorgente `eng` oppure, in assenza dell'inglese, il primo codice in ordine alfabetico. Per esempio, fra `ita` e `fra` sceglie `fra` per una campagna in polacco. Usa una traduzione valida in cache se disponibile, altrimenti traduce anche il titolo e la descrizione del manifesto. Il pacchetto originale resta invariato. Il caricamento di una campagna esistente usa i materiali già salvati e non avvia traduzioni né migrazioni.

`startLocation` usa lettere ASCII minuscole, numeri e trattini. `calendar` e `startYear` sono facoltativi. Il calendario `gregorian` usa numeri da 1 a 12 per i mesi e tiene conto degli anni bisestili. `startYear` specifica l'anno della scena iniziale. Il nome di `defaultCharacter` deve corrispondere al profilo in `personaggio.md`.

## Installazione e anteprime

Copia la cartella dello scenario in `ambientazioni/` accanto all’eseguibile. Scegli un nome univoco, perché il gioco lo usa come identificatore. Il catalogo rileva gli scenari validi all’avvio e quando premi **Aggiorna elenco** sul PC o **Aggiorna** sul Web. Se un pacchetto contiene errori, il gioco lo segnala e continua a mostrare gli altri.

Per ogni edizione scrivi `title` e `description` in `ambientazione.json` nella lingua della cartella. Sono i testi mostrati al giocatore prima della scelta, quindi evita spoiler. Per esempio, con i menu in italiano, Desktop e Web mostrano «Città orbitale» e la descrizione del manifesto italiano qui sopra. Non occorre modificare `localization/`.

Se manca la lingua dell’interfaccia, il catalogo legge entrambi i campi dalla prima edizione installata in ordine alfabetico di codice. Con i soli `deu` ed `eng`, per esempio, chi usa i menu italiani vede l’anteprima tedesca. Se avvia una campagna che richiede la traduzione dello scenario, il gioco traduce dall’inglese. La consultazione del catalogo non avvia traduzioni.

## Distribuzione ufficiale

Per includere una nuova ambientazione nella distribuzione pubblica, aggiungi un elemento `<OfficialSetting Include="porto-lunare" />` al gruppo delle ambientazioni in `src/VerbaFabula.Desktop/VerbaFabula.Desktop.csproj`. Usa lettere minuscole ASCII e numeri, con `-` o `_` come separatore tra parole. Abilita la cartella nel file `.gitignore` accanto a `high_fantasy`. Prepara tutte le varianti elencate in `localization/languages.json`. Conserva gli stessi percorsi delle pagine, i nomi propri e i collegamenti in ogni edizione. Il comando `./build_release.ps1 --publicOnly` verifica che il pacchetto contenga esattamente le ambientazioni registrate.

## Scrivere la wiki iniziale

Entrambe le sezioni devono avere un `indice.md`. Crea pagine Markdown e collegamenti relativi, poi inserisci ogni pagina nell'indice della propria sezione. Non inserire segreti nei documenti pubblici. Il gioco riserva a sé i registri `wiki/pubblica/registro.md` e `wiki/privata/registro.md`, la cartella `wiki/pubblica/protagonista/` e i rapporti di correzione del Curatore. I collegamenti devono restare nella wiki. Le pagine pubbliche possono rimandare soltanto ad altre pagine pubbliche.

Un documento il cui nome corrisponde all'identificatore del luogo può essere fornito agli agenti quando il protagonista si trova lì. Per esempio, `wiki/pubblica/geografia/porto-orbitale.md` oppure `wiki/pubblica/geografia/porto-orbitale/indice.md` può descrivere il luogo `porto-orbitale`.

Il campo `formatVersion` identifica la struttura del pacchetto di ambientazione. Per aggiungere un pacchetto a una release installata, copialo nella cartella `ambientazioni` accanto all'eseguibile e aggiorna l'elenco nel gioco.

## Personaggio predefinito

Scrivi `personaggio.md` come profilo utilizzabile dal Game Master. Il profilo e il nome predefiniti restano nel pacchetto originale. Il gioco li copia nella cartella della campagna solo quando il giocatore sceglie quel personaggio. Le schede dei personaggi creati dai giocatori sono invece salvate nella wiki della singola campagna.
