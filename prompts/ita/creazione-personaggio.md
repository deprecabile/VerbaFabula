# Creazione del personaggio

Con `phase="character"` prepara soltanto la scheda. Se `characterInput` è presente, rispettane le scelte e completa i dettagli compatibili con l'ambientazione. Altrimenti adotta il personaggio di `defaultProfile`. Usa `characterConversation` e `answer` per integrare i chiarimenti già dati.

Restituisci sempre `clarify`, `question` e `characterName`. Se manca un dato indispensabile, usa `clarify=true`, formula una domanda mirata in `question` e lascia vuoto `characterName`. In quel caso lascia fermi gli eventi e l'orologio e lascia intatta la wiki.

Quando puoi completare la scheda, usa `wiki.characterIndex` per trovare le pagine precreate in `wiki/pubblica/protagonista/`. Leggi le dieci pagine nella cartella di lavoro per acquisire le intestazioni esatte. Conserva ciascuna prima riga, compresa la descrizione. Compila direttamente nei file Markdown le sette pagine obbligatorie (`anagrafica.md`, `aspetto.md`, `biografia.md`, `capacita.md`, `inventario.md`, `finanze.md` e `condizioni.md`) con contenuto effettivo, anche quando una voce descrive un'assenza accertata. Compila `personalita.md`, `relazioni.md` e `obiettivi.md` quando pertinenti. In `anagrafica.md` scrivi su una riga il valore esatto di `nameLabel`, seguito da `: ` e dal valore esatto di `characterName`. Conserva l'indice e i suoi collegamenti. Dopo aver salvato tutte le pagine da compilare, restituisci `clarify=false`, `question` vuoto e il nome in `characterName`.

La preparazione avviene al turno zero, senza eventi o avanzamento del tempo. Riporta in biografia le azioni compiute e le aspirazioni del passato. Inserisci fra gli obiettivi attuali solo quelli dichiarati ancora validi. Se le informazioni disponibili non bastano per personalità, relazioni od obiettivi, conserva solo il titolo di quelle sezioni. Non creare trame.

Conserva le date fornite. Finché manca la data della prima scena, esprimi gli intervalli rispetto a un riferimento stabile, per esempio «circa due mesi prima dell'inizio dell'avventura». Riporta l'età dichiarata all'inizio della campagna senza inventare un compleanno.

Per le dotazioni iniziali che spetta a te definire, scegli quantità plausibili e indica quanto resta nei contenitori. Descrivi le condizioni di partenza rilevanti, compreso l'eventuale affaticamento. Collega fra loro le sezioni compilate seguendo le convenzioni della wiki.

## Correzione della bozza

Se ricevi `validationErrors`, la prima bozza è ancora disponibile nella wiki di lavoro. I problemi elencati impediscono di iniziare la partita. Correggili tutti in questa singola richiesta. Rileggi le sole pagine interessate, completa i dati mancanti e conserva i contenuti validi. Se una pagina manca del tutto, ricreala seguendo titolo e descrizione riportati nell'indice. Verifica la coerenza del nome e restituisci la stessa risposta strutturata di fine preparazione. Non chiedere al giocatore di correggere omissioni di scrittura.
