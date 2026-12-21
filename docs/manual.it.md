# Manuale di gioco

[English](manual.md) · **Italiano**

VerbaFabula è un gioco di ruolo narrativo. Scrivi al Game Master per agire nel mondo e al Consulente per ragionare a tempo fermo. Il Consulente non fa avanzare il turno. Una campagna si salva automaticamente e mantiene la propria scheda, il diario, le conversazioni e la wiki.

## Aggiornamenti

Nelle versioni ufficiali il gioco controlla una volta all’avvio se è disponibile una nuova release. Apri il pannello **Aggiornamenti** dall’icona tra **Accesso remoto** e **Impostazioni** per vedere la versione installata e usare **Controlla adesso**. Puoi disattivare **Controlla all’avvio**. **Ignora questa versione** nasconde l’avviso solo per quella release, che resta consultabile nel pannello. Se GitHub non risponde, puoi riprovare dal pannello.

**Scarica aggiornamento** e **Novità** aprono il browser quando li selezioni. Estrai lo ZIP in una nuova cartella e conserva ambientazioni, prompt e altri contenuti personalizzati prima di passare alla nuova versione. Il gioco non sostituisce automaticamente i file. Le versioni locali mostrano DEV e non eseguono controlli aggiornamenti.

## Lingua dell’interfaccia

Al primo avvio il gioco usa la lingua di visualizzazione di Windows, se disponibile, oppure l’inglese. In **Impostazioni → Lingua** sul PC puoi scegliere inglese, italiano, spagnolo, francese, tedesco, turco, cinese semplificato o giapponese. Anche i dispositivi collegati seguono questa scelta.

Per le nuove campagne è preselezionata l’opzione **Come la lingua dell’interfaccia**. Per scegliere una lingua diversa, cerca il nome tradotto, il nome originale o il codice della lingua. Se manca, seleziona **Lingua personalizzata** e scrivine il nome. Premi **Salva** per registrare le preferenze in `%LOCALAPPDATA%\VerbaFabula\lingua.json`.

Le ambientazioni ufficiali, le istruzioni e i termini narrativi sono già disponibili nelle otto lingue dell’interfaccia. Puoi quindi giocare in francese con i menu in italiano senza consumare quota per la traduzione. Un’ambientazione personale potrebbe essere disponibile in meno lingue. Se manca la versione scelta, il gioco traduce dall’inglese o, se assente, dalla prima lingua in ordine alfabetico di codice.

Prima di creare la campagna controlla la lingua indicata nel menu. Se occorre tradurre l’ambientazione o le istruzioni, il gioco avvisa che serviranno tempo e quota IA aggiuntivi. Dopo un cambio di lingua l’avviso può scomparire appena il gioco ha verificato le traduzioni disponibili. Se modifichi i file a gioco aperto, aggiorna il catalogo per ripetere la verifica. Puoi annullare la traduzione. Se la interrompi o la traduzione fallisce, il gioco conserva la descrizione che hai scritto e non aggiunge una campagna incompleta all’elenco. La qualità della traduzione e della narrazione dipende dal modello scelto.

Il gioco riutilizza le traduzioni già verificate per la stessa lingua. Per esempio, una seconda campagna nelle Terre delle Sette Maree in vietnamita usa la traduzione precedente se i materiali non sono cambiati. Anche un’altra ambientazione può riutilizzare i prompt in vietnamita. Ogni campagna parte dalla situazione iniziale e conserva poi una propria copia dei documenti. Le preferenze di lingua non modificano le campagne esistenti.

## Installazione e accesso

La versione distribuita è per Windows x64. Estrai l'intera cartella del pacchetto e avvia `VerbaFabula.exe`. Non spostare l'eseguibile fuori dalla sua cartella, perché ambientazioni, prompt e impostazioni di progetto sono distribuiti accanto ad esso.

Su Windows, la CLI Codex deve supportare la sandbox MXC usata dal gioco. Antigravity usa le autorizzazioni native configurate per la vista del ruolo.

Se manca il file delle preferenze, al primo avvio il gioco seleziona e salva la prima CLI rilevata nell’ordine dei profili distribuiti, inizialmente Antigravity, Codex, Claude Code. Per questa scelta basta rilevare l’eseguibile. Per giocare devi anche aver effettuato l’accesso. Se il gioco non trova nessuna CLI, mostra le istruzioni e lascia il file assente.

Se il salvataggio iniziale fallisce, un avviso ti informa che puoi continuare a giocare. Puoi salvare da **Impostazioni → IA** oppure aspettare il nuovo tentativo al prossimo avvio.

Se la CLI salvata non è disponibile, il gioco passa temporaneamente alla prima CLI rilevata e ti avvisa nel menu. **Chiudi** nasconde l’avviso e **Annulla** lascia intatte le preferenze. Al prossimo rilevamento il gioco torna alla CLI preferita se disponibile. Per rendere permanente il cambio, premi **Salva** in **Impostazioni → IA**.

All’avvio e quando apri **Impostazioni → IA**, il gioco cerca gli eseguibili nel PATH di Windows e nelle rispettive cartelle predefinite.

- Google Antigravity usa `agy.exe` in `%USERPROFILE%\.gemini\bin`.
- OpenAI Codex usa `codex.exe` in `%LOCALAPPDATA%\Programs\OpenAI\Codex\bin`.
- Claude Code usa `claude.exe` in `%USERPROFILE%\.local\bin`.

L’elenco mostra solo le CLI trovate. Se installi una CLI o modifichi il PATH di Windows mentre giochi, riapri **Impostazioni → IA**. **Aggiorna modelli** chiede alla CLI selezionata i modelli e i livelli di ragionamento disponibili. L’elenco può cambiare in base alla versione della CLI e all’account. Se la lettura fallisce, verifica l’accesso e riprova.

Senza CLI puoi aprire le campagne salvate, leggere le conversazioni, la scheda e il diario, modificare le note o eliminare un salvataggio. Creazione, azioni, consulenze e ripresa della preparazione restano disabilitate anche dal browser. Le revisioni della wiki in sospeso restano da completare. Sul dispositivo remoto segui l’avviso e configura la CLI sul PC che ospita la partita.

Il gioco invia le richieste alla CLI attiva. Con OpenAI Codex, installa la CLI, esegui `codex login` e controlla l'accesso con `codex login status`. Con Google Antigravity, avvia `agy` e completa l'accesso. Con Claude Code usa la versione 2.1.352 o successiva e accedi al tuo account personale con `claude`. Il gioco verifica l’abbonamento Pro, Max o Ultra e lascia le chiavi API fuori dal processo avviato.

Nel gioco scegli il provider, quindi modello e livello di ragionamento per Game Master, Consulente, Autore, Curatore, Traduttore e Biografo. Puoi cambiare provider anche durante una campagna. Le modifiche valgono dalle richieste successive.

![Impostazioni IA con il menu delle CLI aperto e le opzioni per ciascun ruolo](immagini/ita/impostazioni-ia.png)

Il gioco propone un modello e un livello di ragionamento per ciascun ruolo. Se preferisci lasciare la scelta al provider, seleziona **Predefinito della CLI**. Con Claude Code puoi scegliere un alias che segue gli aggiornamenti o una versione esplicita. Per esempio, se la CLI associa `fable` a Fable 5.2, puoi selezionare l’alias oppure fissare la versione 5.2. Controlla le condizioni del tuo piano. [Anthropic avverte](https://code.claude.com/docs/en/model-config#fable-and-usage-credits) che in modalità non interattiva Fable può consumare crediti aggiuntivi senza chiedere conferma.

Se una scelta è **fuori catalogo**, il gioco la conserva e blocca le richieste che la usano. Premi **Aggiorna modelli** per ricontrollare. Se la voce manca ancora, scegli un’altra opzione o il predefinito della CLI e premi **Salva**. Se il catalogo è temporaneamente irraggiungibile, le scelte salvate restano visibili come configurate.

Il gioco controlla il modello del Traduttore quando occorre tradurre. Per un personaggio personalizzato questo avviene prima di aprire l’editor. Il modello del Biografo viene usato solo se invii un messaggio. Alla creazione della campagna il gioco controlla i modelli di Game Master, Autore, Consulente e Curatore. Per ogni modello distinto da verificare invia una volta «sei operativo e funzionante?» con il livello minimo disponibile. Queste richieste possono consumare quota o crediti.

Al primo errore il gioco indica i ruoli interessati e interrompe la creazione prima di tradurre o salvare la partita. Puoi cambiare il modello in **Impostazioni → IA** e riprovare. La verifica riguarda l’accesso in quel momento. La quota può esaurirsi anche in seguito. Il caricamento e la ripresa di una campagna esistente non eseguono questi controlli aggiuntivi.

Se una CLI termina con un errore, il gioco mostra una diagnosi sintetica senza esporre log grezzi. Se la sessione del Game Master richiesta per la ripresa non esiste più, il gioco tenta automaticamente una volta dal contesto salvato.

Se Claude Code segnala che l’uso extra è disabilitato, verifica i [modelli inclusi nel tuo piano](https://support.claude.com/en/articles/15424964-claude-fable-models-on-your-plan). La presenza di un modello nell’elenco non garantisce che l’abbonamento ne copra l’uso. Se la preparazione si è interrotta, puoi scegliere un modello incluso in **Impostazioni → IA** e salvare, oppure mantenere il modello e verificare i crediti con Anthropic. Poi premi **Riprendi preparazione** nella partita già salvata.

Con Claude Code i ruoli di sola lettura ricevono lo strumento Read. Game Master e Curatore ricevono anche Edit e Write con una regola per la wiki. Questi permessi dipendono dalla CLI e non garantiscono l’isolamento del sistema operativo.

Il gioco salva le tue scelte in `%LOCALAPPDATA%\VerbaFabula\agenti.json`. Al primo salvataggio automatico vengono memorizzati anche i profili con i modelli configurati in quel momento. In **Impostazioni → IA** sono mostrati solo i provider rilevati. Se un aggiornamento aggiunge un provider, il gioco completa il profilo mancante dai predefiniti e conserva le personalizzazioni esistenti. Se il file contiene dati danneggiati o incompatibili, il gioco lo archivia nella stessa cartella con data e suffisso `.bak`, ripristina le impostazioni e mostra il percorso della copia e la CLI attiva. Se avevi già avviato un’azione puoi scegliere se inviarla alla CLI ripristinata.

Se Windows impedisce di leggere il file o di salvarne una copia, il gioco segnala il problema e interrompe la richiesta. Controlla i permessi, l’eventuale blocco da parte di un altro programma e lo spazio libero.

## Aggiungere un’ambientazione personale

1. Apri la cartella `ambientazioni` accanto a `VerbaFabula.exe`.
2. Copia al suo interno la cartella completa dello scenario, con un nome diverso da quelli già presenti. Anche uno scenario in una sola lingua ha una sottocartella per quella lingua, per esempio `ambientazioni\porto-lunare\ita\ambientazione.json`. Mantieni insieme il manifesto, `personaggio.md` e la cartella `wiki`.
3. Avvia il gioco oppure premi **Aggiorna elenco** sul PC o **Aggiorna** sul Web. In **Nuova campagna** troverai una sola voce per lo scenario.

Il catalogo mostra titolo e descrizione nella lingua dei menu. Se manca, usa la prima lingua disponibile in ordine alfabetico di codice. Per esempio, con i menu in italiano e uno scenario in tedesco (`deu`) e inglese (`eng`), vedrai l’anteprima tedesca. Se scegli di giocare in francese e serve una traduzione, il gioco partirà dall’inglese. Sfogliare il catalogo non consuma quota IA.

## Creare una campagna

In **Nuova campagna** seleziona un’ambientazione e controlla la lingua narrativa. Puoi usare il personaggio predefinito oppure scegliere **Crea il tuo personaggio**. Se mancano materiali nella lingua scelta, il gioco li traduce e li salva prima di aprire l’editor. Se il salvataggio fallisce, libera spazio o controlla i permessi e scegli **Riprova salvataggio**. Finché il gioco conserva i risultati e le fonti sono invariate, il tentativo non consuma altra quota di traduzione.

![La descrizione di Bertox e i commenti del Biografo nell’editor del personaggio](immagini/ita/pg-creator.png)

Scrivi o incolla la descrizione e premi **Crea campagna** in basso a destra. La chat è facoltativa. Puoi partire da una pagina vuota e chiedere al **Biografo** di inventare una maga, oppure chiedergli di arricchire un particolare della tua bozza. Una domanda sui luoghi o sulle usanze riceve risposta in chat. Il Biografo consulta la wiki pubblica e usa la lingua narrativa sia in chat sia nella descrizione.

Continua a scrivere mentre aspetti. Il gioco applica automaticamente le modifiche compatibili. Se avete modificato lo stesso passaggio, scegli **Mantieni il mio testo** o **Usa la proposta**. Su PC puoi selezionare un conflitto alla volta dal menu numerato. Nel browser premi **Vedi conflitti** anche dalla chat per raggiungere le alternative. Dopo averli risolti puoi creare la campagna.

Puoi annullare l’intervento del Biografo. Se premi **Crea campagna** mentre il Biografo sta lavorando, il gioco chiede conferma prima di interromperlo e usare il testo visibile.

Testo e conversazione si salvano automaticamente sul PC. Ritrovi una bozza per ogni ambientazione e lingua narrativa anche dopo il riavvio. Tutti i dispositivi abbinati possono leggerla. Per continuare su un altro dispositivo, attendi **Salvato**, torna indietro e riapri la bozza sul dispositivo desiderato. Sul telefono puoi passare dalla descrizione alla conversazione con le due schede.

**Nuovo personaggio** (o **Nuovo** sugli schermi più piccoli) chiede conferma prima di azzerare la bozza e la chat. Quando la campagna viene salvata, la bozza usata viene eliminata. Il Game Master riceve la descrizione confermata e può chiedere chiarimenti. Rispondi nella chat al turno zero. I chiarimenti restano nello storico e non fanno avanzare il turno. Dopo il salvataggio della scheda valida, l’Autore prepara l’arco principale e le vicende locali. Il Game Master apre la prima scena.

Per il primo arco l’Autore propone sei idee distinte. In una seconda richiesta sviluppa quella estratta a caso insieme alle trame locali. Il gioco conserva la scelta in privato finché le trame non sono pronte. Se compare **Preparazione interrotta**, leggi il messaggio sul PC, risolvi il problema indicato e usa **Riprendi preparazione** per ripartire dallo stato salvato senza rifare la scheda. Le storie possono comunque avere elementi in comune. Gli archi seguenti tengono conto degli eventi della partita.


La scheda di un personaggio personale parte dalla descrizione inviata e conserva spazi, paragrafi e formattazione Markdown. Le informazioni successive possono completarla. Per il personaggio predefinito, il profilo originale resta nell'ambientazione e viene copiato nella campagna solo quando lo scegli.

## Giocare e consultare

Scrivi al Game Master nella chat per compiere un'azione. Una richiesta di chiarimento non cambia scena o turno e la risposta completa l'azione in attesa. Il Consulente risponde a tempo fermo usando le informazioni della campagna accessibili al suo ruolo. La chat supporta paragrafi, grassetto ed elenchi puntati.

La scheda completa e le sue sezioni sono disponibili in **Diario → Scheda e inventario**. Il gioco la mantiene nella wiki pubblica della campagna. Le sezioni comprendono anagrafica, aspetto, biografia, capacità, inventario, finanze, condizioni, personalità, relazioni e obiettivi.

Usa **Cerca nella chat** per ritrovare le conversazioni. Lo storico `storico.json` registra gli scambi del giocatore con il Game Master e il Consulente, in ordine. Mostra inoltre luogo, data, ora e meteo della scena.

## Giocare da un altro dispositivo

Apri **Accesso remoto** sul PC per continuare la stessa partita nel browser di un altro dispositivo. Il PC esegue gli agenti e conserva campagne e note. Tienilo acceso, con VerbaFabula aperto. Il server HTTPS è spento a ogni avvio del gioco e puoi usare il gioco sul PC senza configurarlo.

### Prima connessione

1. Collega il PC e il dispositivo alla stessa rete domestica. Sul PC apri **Accesso remoto** e scegli **Associa con QR**. VerbaFabula seleziona la rete privata salvata o l’unica disponibile. Se necessario, scegli la rete corretta con **Cambia rete**. Se manca, controlla il profilo nelle impostazioni di Windows. Usa il profilo privato solo su una rete che conosci.
2. Se il gioco propone di configurare il firewall, scegli **Configura** e conferma la richiesta di Windows come amministratore. **Continua senza modifiche** lascia le regole invariate e il dispositivo potrebbe non riuscire a collegarsi. Evita di aprire porte sul router.
3. Il server si avvia e appare il QR. Lascia aperta la finestra. Inquadra il QR con la fotocamera e apri il collegamento nel browser. Se hai già installato il certificato di questo PC, passa direttamente all’associazione HTTPS. Altrimenti scarica `VerbaFabula-CA.crt`.
4. **Verifica il certificato prima di installarlo.** La guida HTTP può essere alterata sulla rete. Calcola l’impronta SHA-256 del file con uno strumento affidabile sul dispositivo e confrontala per intero con quella nella finestra Windows. Se non coincide o non puoi verificarla, elimina il download e usa il trasferimento manuale descritto sotto. Una CA attendibile può certificare anche altri siti.
5. Installa il file verificato come **certificato CA** seguendo le istruzioni del tuo sistema operativo. Torna alla stessa scheda del browser e scegli **Continua in HTTPS**.
6. Controlla che l’indirizzo HTTPS corrisponda a quello sul PC. Se il browser segnala un problema di sicurezza, fermati. Sul PC scegli **Mostra codice**. **Inserisci le sei cifre solo su HTTPS.** Scegli un nome riconoscibile e tocca **Richiedi accesso**. Sul PC controlla il nome e scegli **Autorizza** solo per la tua richiesta. La guida si chiude all’approvazione, al rifiuto, all’annullamento, dopo 10 minuti o dopo cinque codici errati.

Per aggiungere un altro dispositivo scegli di nuovo **Associa con QR**. Puoi farlo mentre qualcuno è collegato. **Annulla associazione** e la chiusura della finestra interrompono la procedura in corso e lasciano il server acceso. Per spegnerlo scegli **Arresta server**.

### Installare il certificato

I menu dipendono dal sistema operativo e dalla versione. Queste indicazioni riguardano il certificato. La compatibilità del gioco con iPhone e iPad resta da verificare.

- **Android** — Nelle impostazioni cerca **Installa un certificato**, scegli **Certificato CA** e seleziona il file verificato. Consulta la [guida di Google sui certificati](https://support.google.com/googlepixeltablet/answer/2844832?hl=it).
- **iPhone e iPad** — Dopo aver installato il profilo del certificato verificato, abilita l’attendibilità per la sola CA di VerbaFabula in **Impostazioni → Generali → Info → Attendibilità certificati**. Consulta la [guida di Apple](https://support.apple.com/it-it/102390).

### Trasferimento manuale e QR diretto

Sul PC apri **Opzioni avanzate → Esporta certificato CA** oppure scegli **Esporta certificato CA per USB** accanto al QR. Trasferisci il certificato pubblico direttamente via USB. Installa sul dispositivo solo il file proveniente dal tuo PC. Se hai già installato questa CA, puoi saltare il trasferimento. Scegli **Opzioni avanzate → QR diretto HTTPS** per evitare di avviare la guida HTTP. In alternativa apri l’indirizzo HTTPS e inserisci l’ID manuale sotto **Il QR non si apre?**.

Se la porta della guida è occupata, il gioco propone direttamente il QR HTTPS. Se la guida non si apre, controlla il firewall e prova **Il QR non si apre? → Usa l’indirizzo IP nel QR** oppure usa il trasferimento manuale.

### Tornare a giocare

Apri **Accesso remoto → Avvia server** e visita lo stesso indirizzo con il browser già autorizzato, di solito `https://verbafabula.local`. Se il browser lo consente, puoi aggiungere VerbaFabula alla schermata Home. Anche dall’icona serve la connessione al PC.

Per impostazione predefinita il gioco impedisce la sospensione automatica del PC finché il server è attivo. Puoi disattivare **Impedisci la sospensione automatica del PC con il server attivo** in **Opzioni avanzate**. VerbaFabula ricorda la scelta anche dopo il riavvio.

La porta HTTPS predefinita è `443`. Se è occupata, il gioco propone **Usa 8443** quando disponibile. Puoi anche scegliere una porta tra `1024` e `65535` in **Opzioni avanzate** a server spento. Dopo la scelta premi **Avvia server** oppure **Associa con QR** e configura il firewall se richiesto. Il gioco ricorda la porta. Usa l’indirizzo aggiornato, per esempio `https://verbafabula.local:8443`. Aggiorna i segnalibri e, se necessario, ricrea l’icona sulla schermata Home. Il solo cambio di porta non richiede di reinstallare il certificato.

Ogni dispositivo autorizzato può vedere il catalogo, creare o aprire campagne, giocare, leggere e modificare le note. **Campagne** torna al menu su tutti i dispositivi. L’eliminazione delle campagne e le impostazioni IA restano sul PC. Una sola azione per volta viene accettata. Se chiudi il browser durante un turno, l’elaborazione continua. Quando riapri la pagina, controlla l’ultimo scambio prima di inviare di nuovo il messaggio.

Sul telefono usa la barra in basso per passare tra **Partita**, **Consulente**, **Scheda**, **Diario** e **Note**. Scorri il racconto per rileggere i turni. Per giocare, scrivi nel campo in basso e tocca il pulsante di invio sopra la tastiera. Se in orizzontale la tastiera lascia spazio soltanto per scrivere, chiudila per ritrovare le cinque sezioni. Su un tablet in orizzontale, quando c’è spazio, puoi tenere il racconto e una seconda sezione affiancati.

Un solo editor alla volta può modificare le note. Per passare all’altro dispositivo, attendi il salvataggio e cambia scheda. Dopo circa un minuto senza contatti il PC rilascia l’editor. Per documenti con formattazione complessa usa l’editor sul PC.

Se la connessione cade mentre scrivi, il browser sospende le modifiche e lascia il testo selezionabile. **Copia la bozza prima di chiudere o ricaricare la pagina**, perché rimane solo in memoria. Attendi la riconnessione oppure premi **Riprova**. Se sul PC trovi un testo diverso, il browser ti chiede conferma prima di scartare la bozza. Copia le parti che vuoi conservare e reinseriscile dopo aver riletto le note.

Se il PC segnala un errore durante il salvataggio, l’uscita dalla campagna si interrompe. Il PC ritenta dopo 10 secondi. Controlla il messaggio sul PC e premi **Riprova** nel browser prima di uscire.

### Risolvere problemi e interrompere l’accesso

- **Il nome locale non si apre.** Prova l’indirizzo IP sotto **Il collegamento non si apre?** oppure attiva **Usa l’indirizzo IP nel QR** durante l’associazione. Verifica che la rete consenta la comunicazione tra dispositivi. Le reti ospiti spesso li isolano. Puoi ripetere **Opzioni avanzate → Configura firewall** se hai cambiato rete, porta o percorso dell’eseguibile.
- **Il browser chiede di nuovo l’associazione.** L’autorizzazione vale per quel browser e quel nome o indirizzo IP. Passando dal nome locale all’IP, cancellando i cookie o dopo 180 giorni potrebbe servirne una nuova. Revoca le autorizzazioni inutilizzate.
- **La connessione si interrompe.** Controlla la rete e lo stato in **Accesso remoto**. Quando la rete privata scelta scompare, il server si arresta. Aggiorna l’elenco delle reti e riavvialo sulla rete desiderata.
- **Vuoi disconnettere un dispositivo.** Usa **Revoca** accanto al nome sul PC, anche se il dispositivo è offline. **Arresta server** disconnette tutti e conserva le associazioni. Puoi continuare a giocare sul PC.
- **Vuoi dismettere l’accesso remoto.** Revoca i dispositivi, arresta il server e scegli **Opzioni avanzate → Rimuovi regole**. Su ogni dispositivo rimuovi solo il certificato CA di VerbaFabula dalle impostazioni dei certificati. Conserva sul PC la cartella privata `%LOCALAPPDATA%\VerbaFabula\remoto\`, separata dalle campagne.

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
