# Ambientazioni

Le ambientazioni definiscono il mondo iniziale e le fonti che gli agenti possono consultare. Nel repository si trovano sotto `ambientazioni/`. Nel pacchetto sono incluse nella cartella `ambientazioni` accanto all'eseguibile. Ogni campagna riceve una copia indipendente del pacchetto, che può poi evolvere nella propria wiki.

## Struttura di un pacchetto

Un'ambientazione v2 contiene `ambientazione.json`, `personaggio.md` e una wiki Markdown UTF-8 organizzata in `wiki/pubblica/` e `wiki/privata/`. Il gioco distingue le informazioni pubbliche dai segreti in base alla cartella che contiene ciascuna pagina. Il manifesto descrive il mondo iniziale.

```json
{
  "formatVersion": 2,
  "title": "Città orbitale",
  "description": "Un porto artificiale sull'orlo dello sciopero.",
  "startLocation": "porto-orbitale",
  "calendar": "gregorian",
  "startYear": 6541,
  "defaultCharacter": "Ada"
}
```

`startLocation` usa lettere ASCII minuscole, numeri e trattini. `calendar` e `startYear` sono facoltativi. Il calendario `gregorian` applica i nomi dei mesi italiani e gli anni bisestili. `startYear` specifica l'anno della scena iniziale. Il nome di `defaultCharacter` deve corrispondere al profilo in `personaggio.md`.

## Scrivere la wiki iniziale

Entrambe le sezioni devono avere un `indice.md`. Crea pagine Markdown e collegamenti relativi, poi inserisci ogni pagina nell'indice della propria sezione. Non inserire segreti nei documenti pubblici. Il gioco riserva a sé i registri `wiki/pubblica/registro.md` e `wiki/privata/registro.md`, la cartella `wiki/pubblica/protagonista/` e i rapporti di correzione del Curatore. I collegamenti devono restare nella wiki. Le pagine pubbliche possono rimandare soltanto ad altre pagine pubbliche.

Un documento il cui nome corrisponde all'identificatore del luogo può essere fornito agli agenti quando il protagonista si trova lì. Per esempio, `wiki/pubblica/geografia/porto-orbitale.md` oppure `wiki/pubblica/geografia/porto-orbitale/indice.md` può descrivere il luogo `porto-orbitale`.

Il campo `formatVersion` identifica la struttura del pacchetto di ambientazione. Per aggiungere un pacchetto a una release installata, copialo nella cartella `ambientazioni` accanto all'eseguibile e aggiorna l'elenco nel gioco.

## Personaggio predefinito

Scrivi `personaggio.md` come profilo utilizzabile dal Game Master. Il profilo e il nome predefiniti restano nel pacchetto originale. Il gioco li copia nella cartella della campagna solo quando il giocatore sceglie quel personaggio. Le schede dei personaggi creati dai giocatori sono invece salvate nella wiki della singola campagna.
