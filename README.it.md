# VerbaFabula

[English](README.md) · **Italiano**

VerbaFabula è un gioco di ruolo narrativo per Windows. Scrivi cosa vuoi fare e il **Game Master** racconta come reagisce il mondo. Puoi chiedere consiglio al **Consulente** senza far passare il tempo nella storia.

Nelle *Terre delle Sette Maree* inizi al guado di Veyra, nell’anno 6541. Vesti i panni di Iria, una corriera che sogna di imbarcarsi per le Isole di Rame, oppure inventa il tuo protagonista.

In *2099 – Vita su licenza* dieci multinazionali governano la Terra e trattano con intelligenze artificiali autonome. A Siracusa, il camionista Dario Caruso attende la sentenza che potrebbe condannarlo al lavoro forzato per debiti. Puoi giocare la sua storia o creare un personaggio e partire da qualsiasi città del mondo.

![Il Game Master racconta la partenza di Bertox all’alba da Veyra, accanto al pannello del Consulente](docs/immagini/ita/partita.png)

## Caratteristiche

- Scegli liberamente le azioni del protagonista e segui le conseguenze nel diario.
- Consulta scheda, inventario e conversazioni. Le note personali sono escluse dalle richieste IA.
- Continua la stessa partita nel browser di un altro dispositivo tramite [Accesso remoto](docs/manual.it.md#giocare-da-un-altro-dispositivo). Il PC deve restare acceso sulla stessa rete privata.
- Riprendi una campagna salvata automaticamente, con la sua storia e la sua wiki.
- Scegli tra OpenAI Codex, Google Antigravity e Claude Code e configura i modelli per ciascun ruolo.
- Scegli fra otto lingue per l’interfaccia. Per le nuove campagne puoi indicare anche una lingua diversa, ad esempio il vietnamita, in **Impostazioni → Lingua**.

<details>
<summary>Guarda la scheda del personaggio</summary>

![Scheda di Bertox con anagrafica e aspetto fisico](docs/immagini/ita/personaggio.png)

</details>

## Requisiti

- Windows x64 e PowerShell.
- .NET 11 SDK per compilare il gioco. La release include i runtime desktop e ASP.NET Core.
- Una delle tre CLI installata e autenticata per giocare. Le richieste usano la quota del tuo account.
- Se usi Codex su Windows, la CLI deve supportare la sandbox MXC. Claude Code richiede la versione 2.1.352 o successiva e un abbonamento personale compatibile.

## Creare la release

Scarica ed estrai i sorgenti. Apri PowerShell nella cartella che contiene `VerbaFabula.slnx` ed esegui

```powershell
.\build_release.ps1 --publicOnly
```

Lo script compila il gioco, esegue i controlli offline e verifica il pacchetto Windows con le sole ambientazioni ufficiali. Trovi il gioco in `release\verba_fabula\` e l’archivio da distribuire in `release\verba_fabula.zip`.

## Configurare l’intelligenza artificiale

Installa una CLI e accedi al tuo account. Al primo avvio VerbaFabula cerca prima **Google Antigravity**, poi **OpenAI Codex** e infine **Claude Code**. Salva automaticamente la prima CLI che trova. Puoi cambiare scelta in **Impostazioni → IA** e premere **Salva**. Se il salvataggio iniziale fallisce, il gioco mostra un avviso e riprova al prossimo avvio.

Il gioco cerca gli eseguibili nel PATH di Windows e nelle cartelle di installazione predefinite. Se **Crea campagna** è disabilitato perché manca una CLI, apri **Impostazioni → IA** per ripetere la ricerca. Riapri il pannello anche dopo aver modificato il PATH.

- **Codex** — esegui `codex login` e controlla l’accesso con `codex login status`.
- **Antigravity** — esegui `agy` e completa l’accesso.
- **Claude Code** — accedi con il tuo account personale tramite `claude`. Verifica l’accesso con `claude auth status --json`. Il gioco richiede un abbonamento Pro, Max o Ultra riconosciuto dalla CLI.

## Avviare il gioco

Dalla stessa finestra di PowerShell esegui

```powershell
.\release\verba_fabula\VerbaFabula.exe
```

Se usi lo ZIP, estrai l’intero archivio e apri `VerbaFabula.exe` nella cartella estratta.

Apri **Impostazioni → IA**, scegli la CLI a cui hai effettuato l’accesso e salva. In **Nuova campagna** scegli l’ambientazione e il protagonista, poi premi **Crea campagna**. Se il Game Master chiede chiarimenti, rispondi nella chat per completare la scheda.

## Documentazione

- [Manuale di gioco](docs/manual.it.md)
- [Creare ambientazioni](docs/ambientazioni.md) e [personalizzare i prompt](docs/prompt.md)
- [Architettura](docs/architettura.md) e [sviluppo e verifiche](docs/sviluppo.md)

## Licenza

Copyright © 2026 deprecabile. VerbaFabula è distribuito sotto [GNU GPL versione 3](LICENSE) (`GPL-3.0-only`).
