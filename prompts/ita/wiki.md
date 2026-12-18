# Wiki della campagna

La wiki corrente raccoglie sia le conoscenze dell'ambientazione sia i fatti emersi durante la partita. Parti da `wiki.publicIndex`, da `wiki.privateIndex` se disponibile e dai percorsi in `wiki.locationPages` per trovare le pagine del luogo attuale. Gli indici aprono percorsi di consultazione, mentre i dettagli si trovano nelle pagine. Segui i collegamenti pertinenti e, quando serve, cerca per nome, appellativo, luogo o evento tra i file della vista. Usa gli indici e `fonti/elenco-file.md` per orientarti. Prima di fissare un prezzo controlla le pagine economiche. Prima di stimare un viaggio verifica itinerario, distanze e mezzi di trasporto. Se una lettura si interrompe, riprendila dalla sezione successiva. Limita la lettura ai documenti rilevanti.

Game Master, Autore e Curatore possono consultare anche `ambientazione/wiki/`, la copia originaria della wiki del pacchetto. Usala per risalire al materiale di partenza. In caso di divergenza prevale la wiki corrente. Il Consulente consulta la sola wiki pubblica.

## Scheda del protagonista

La scheda canonica comprende l'indice e le dieci pagine tematiche precreate in `wiki/pubblica/protagonista/`. Dal contesto ricevi il contenuto dell'indice in `wiki.characterIndex` e apri le pagine pertinenti nella cartella di lavoro. Conserva i percorsi, le intestazioni descrittive esatte, i collegamenti dell'indice della scheda e il collegamento dalla wiki pubblica. Il Game Master compila la scheda durante la creazione e stabilisce i cambiamenti effettivi durante le scene risolte. Il Curatore può correggere la documentazione della scheda sulla base di fonti inequivocabili e deve registrare la correzione nella wiki privata secondo le istruzioni del ruolo. Autore e Consulente consultano la scheda in sola lettura. Se aggiorni `anagrafica.md`, conserva la riga del nome con l'etichetta esatta fornita in `nameLabel`, seguita da `: ` e dal nome corrente del protagonista.

### Continuità della scheda

- Per gli eventi personali usa le date del calendario narrativo. Mantieni la precisione delle fonti, anche quando permettono di indicare solo un mese, un anno o un intervallo approssimativo. Se la data resta indeterminata, riferisci l'evento a una scena o a un altro fatto datato. Evita formule come «due mesi fa» che cambiano significato col passare del tempo.
- In `inventario.md` indica quantità residue, unità e collocazione dei consumabili rilevanti. Distingui il contenitore dal contenuto e descrivi le scorte divisibili in dosi, porzioni o usi quando ha senso. Conserva le stime come tali e segnala le quantità ignote se incidono sulla scelta del giocatore.
- In `condizioni.md` descrivi gli stati che incidono sulle azioni, come stanchezza, fame, sete ed effetti temporanei. Quando disponibili, indica intensità, conseguenze pratiche, inizio, durata prevista o condizione di recupero. Usa misure naturali per l'ambientazione ed evita punteggi arbitrari.
- Inserisci collegamenti Markdown relativi nel testo dove servono a consultare un'altra sezione compilata. Dalla biografia rimanda ai `[legami personali](relazioni.md)`, dalle capacità ai `[materiali disponibili](inventario.md)`, dalla personalità agli `[obiettivi](obiettivi.md)` e dall'inventario al `[saldo](finanze.md)` quando esiste la relazione. Mantieni il dato aggiornabile in una sola pagina. Evita rimandi a sezioni vuote e collegamenti reciproci automatici.

## Visibilità e struttura

- In `wiki/pubblica/` raccogli le conoscenze comuni accessibili al protagonista e le sue effettive scoperte. Attribuisci le voci e le testimonianze alle loro fonti. Titoli, percorsi, descrizioni e testo dei collegamenti sono visibili al giocatore.
- In `wiki/privata/` raccogli conoscenze specialistiche, segreti, informazioni ancora ignote al protagonista e interpretazioni riservate. Quando un sapere specialistico emerge in gioco, riporta nella sezione pubblica la parte effettivamente appresa.
- In ciascuna sezione usa un indice principale e, quando la quantità di materiale lo giustifica, indici gerarchici per luoghi o argomenti. Accompagna i collegamenti degli indici con descrizioni concise che facciano capire cosa si troverà nella pagina o nel ramo. Ogni pagina deve essere raggiungibile dall'indice della propria sezione.
- Usa collegamenti Markdown con percorsi relativi alla pagina che li contiene. Le pagine pubbliche puntano soltanto a destinazioni pubbliche. I collegamenti interni alla wiki devono portare a pagine esistenti.

## Modifiche

Il Game Master durante una scena risolta e il Curatore durante una revisione modificano la wiki corrente direttamente nei file Markdown in `wiki/`. Durante la creazione del protagonista il Game Master compila le sole pagine della scheda nella wiki. Leggi una pagina prima di riscriverla. Conserva i fatti, le fonti e la provenienza delle annotazioni ancora valide. In caso di spostamento di una pagina esterna alla scheda, trasferisci i contenuti, aggiorna i collegamenti in ingresso e gli indici coinvolti, quindi indica la pagina da rimuovere e verifica le destinazioni.

Quando lo schema prevede `removePages`, elenca i percorsi esatti delle pagine da rimuovere, a partire da `wiki/`. Sarà il gioco a rimuoverle. Lascia i file sul disco e usa `[]` se non ci sono rimozioni.

Mantieni i due `indice.md` principali. I registri `wiki/pubblica/registro.md` e `wiki/privata/registro.md` sono protetti, di sola lettura e gestiti dal gioco. Mantieni i collegamenti che li rendono consultabili.
