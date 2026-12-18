# VerbaFabula

VerbaFabula è un gioco di ruolo narrativo per Windows. Scrivi cosa vuoi fare e il **Game Master** racconta come reagisce il mondo. Puoi chiedere consiglio al **Consulente** senza far passare il tempo nella storia.

Nelle *Terre delle Sette Maree* inizi al guado di Veyra, nell’anno 6541. Vesti i panni di Iria, una corriera che sogna di imbarcarsi per le Isole di Rame, oppure inventa il tuo protagonista.

![Iria riconosce un sigillo sul pontile di Veyra e chiede consiglio prima della partenza](docs/immagini/partita.png)

## Caratteristiche

- Scegli liberamente le azioni del protagonista e segui le conseguenze nel diario.
- Consulta scheda, inventario e conversazioni. Le note personali sono escluse dalle richieste IA.
- Continua la stessa partita nel browser di un altro dispositivo tramite [Accesso remoto](docs/manuale.md#giocare-da-un-altro-dispositivo). Il PC deve restare acceso sulla stessa rete privata.
- Riprendi una campagna salvata automaticamente, con la sua storia e la sua wiki.
- Scegli tra OpenAI Codex e Google Antigravity e configura i modelli per ciascun ruolo.
- Scegli fra otto lingue per l’interfaccia. Per le nuove campagne puoi indicare anche una lingua diversa, ad esempio il vietnamita, in **Impostazioni → Lingua**.

<details>
<summary>Guarda la scheda del personaggio</summary>

![Scheda di Iria del Guado con anagrafica, aspetto e biografia](docs/immagini/personaggio.png)

</details>

## Requisiti

- Windows x64 e PowerShell.
- .NET 11 SDK per compilare il gioco. La release include i runtime desktop e ASP.NET Core.
- Una delle due CLI installata e autenticata per giocare. Le richieste usano la quota del tuo account.
- Se usi Codex su Windows, la CLI deve supportare la sandbox MXC.

## Creare la release

Scarica ed estrai i sorgenti. Apri PowerShell nella cartella che contiene `VerbaFabula.slnx` ed esegui

```powershell
.\build_release.ps1 --publicOnly
```

Lo script compila il gioco, esegue i controlli offline e verifica il pacchetto Windows con le sole ambientazioni ufficiali. Trovi il gioco in `release\verba_fabula\` e l’archivio da distribuire in `release\verba_fabula.zip`.

## Configurare l’intelligenza artificiale

Installa una CLI e accedi al tuo account. Al primo avvio VerbaFabula preferisce **Google Antigravity**. Se trova solo **OpenAI Codex**, lo usa finché la CLI preferita non torna disponibile. Premi **Salva** in **Impostazioni → IA** per rendere permanente la scelta.

Il gioco cerca gli eseguibili nel PATH di Windows e nelle cartelle di installazione predefinite. Se **Crea campagna** è disabilitato perché manca una CLI, apri **Impostazioni → IA** per ripetere la ricerca. Riapri il pannello anche dopo aver modificato il PATH.

- **Codex** — esegui `codex login` e controlla l’accesso con `codex login status`.
- **Antigravity** — esegui `agy` e completa l’accesso.

## Avviare il gioco

Dalla stessa finestra di PowerShell esegui

```powershell
.\release\verba_fabula\VerbaFabula.exe
```

Se usi lo ZIP, estrai l’intero archivio e apri `VerbaFabula.exe` nella cartella estratta.

Apri **Impostazioni → IA**, scegli la CLI a cui hai effettuato l’accesso e salva. In **Nuova campagna** scegli l’ambientazione e il protagonista, poi premi **Crea campagna**. Se il Game Master chiede chiarimenti, rispondi nella chat per completare la scheda.

## Documentazione

- [Manuale di gioco](docs/manuale.md)
- [Creare ambientazioni](docs/ambientazioni.md) e [personalizzare i prompt](docs/prompt.md)
- [Architettura](docs/architettura.md) e [sviluppo e verifiche](docs/sviluppo.md)

## Licenza

Copyright © 2026 deprecabile. VerbaFabula è distribuito sotto [GNU GPL versione 3](LICENSE) (`GPL-3.0-only`).
