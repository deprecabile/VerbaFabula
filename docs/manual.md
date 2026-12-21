# Player Manual

**English** · [Italiano](manual.it.md)

VerbaFabula is a narrative role-playing game. Write to the Game Master to act in the world or to the Advisor to think things through while the story is paused. The game saves each campaign automatically, including its character sheet, journal, conversations, and wiki.

## Updates

Official releases check for updates once when the game starts. Open **Updates** from the icon between **Remote access** and **Settings** to see your installed version and use **Check now**. You can turn off **Check at startup**. **Ignore this version** hides the notification for that release, which you can still find in the panel. If GitHub fails to respond, you can retry from the panel.

**Download update** and **Release notes** open your browser when selected. Extract the ZIP into a new folder and keep a copy of your custom settings, prompts, and other content before switching to the new version. The game leaves your installed files in place. Local builds display DEV and skip update checks.

## Interface language

On first launch, the game uses the Windows display language if available and defaults to English otherwise. In **Settings → Language** on the PC, you can choose English, Italian, Spanish, French, German, Turkish, Simplified Chinese, or Japanese. Connected devices use the same choice.

New campaigns default to **Same as the display language**. To choose another language, search by its translated name, native name, or code. If it is missing, select **Custom language** and enter its name. Click **Save** to store your preferences in `%LOCALAPPDATA%\VerbaFabula\lingua.json`.

The official settings, instructions, and narrative terms are available in all eight interface languages. You can play in French with Italian menus, for example, without using any quota for translation. A custom setting may offer fewer languages. If the selected edition is missing, the game translates it from English. If English is unavailable, it uses the first language in alphabetical order by code.

Before creating a campaign, check the language shown in the menu. If the setting or instructions need translation, the game warns you that this will take extra time and use AI quota. After changing the language, the warning may disappear once the game has checked the available translations. If you edit the files while the game is open, refresh the catalog to check again. You can cancel translation. If you stop it or it fails, the game keeps the description you wrote and leaves the incomplete campaign out of the list. Translation and narrative quality depend on the model you choose.

The game reuses verified translations for the same language. For example, a second campaign in The Lands of the Seven Tides in Vietnamese uses the previous translation if the source materials are unchanged. Another setting can also reuse the Vietnamese prompts. Each campaign starts from the opening situation and keeps its own copy of the documents. Language preferences apply to new campaigns.

## Installation and sign-in

The package is for Windows x64. Extract the entire package and start `VerbaFabula.exe`. Keep the executable in its folder alongside the settings, prompts, and project configuration.

On Windows, the Codex CLI must support the MXC sandbox that the game uses. Antigravity uses the native permissions configured for each role’s view.

If there is no preferences file, the game selects and saves the first CLI it detects in the order defined by the bundled profiles. The initial order is Antigravity, Codex, then Claude Code. The game only needs to find the executable to make this selection. To play, you also need to sign in. If the game finds no CLI, it displays setup instructions and leaves the preferences file absent.

If the initial save fails, a notice tells you that you can keep playing. You can save from **Settings → AI** or wait for the game to retry on its next launch.

If the saved CLI is unavailable, the game temporarily switches to the first detected CLI and displays a notice in the menu. **Close** hides the notice. **Cancel** keeps your preferences as they are. At the next detection, the game returns to your preferred CLI if it is available. To make the change permanent, click **Save** in **Settings → AI**.

At startup and when you open **Settings → AI**, the game searches the Windows PATH and the default installation folders.

- Google Antigravity uses `agy.exe` in `%USERPROFILE%\.gemini\bin`.
- OpenAI Codex uses `codex.exe` in `%LOCALAPPDATA%\Programs\OpenAI\Codex\bin`.
- Claude Code uses `claude.exe` in `%USERPROFILE%\.local\bin`.

The list shows only detected CLIs. If you install a CLI or change the Windows PATH while playing, reopen **Settings → AI**. **Refresh models** asks the selected CLI for the available models and reasoning levels. The list may vary by CLI version and account. If it fails to load, check your sign-in and try again.

Without a CLI, you can open saved campaigns, read conversations, the character sheet and journal, edit notes, or delete a save. Campaign creation, actions, advice, and preparation remain unavailable in both the desktop app and the browser. Pending wiki reviews stay queued. On a remote device, follow the notice and configure the CLI on the PC hosting the game.

The game sends requests to the active CLI. For OpenAI Codex, install the CLI, run `codex login`, and verify your sign-in with `codex login status`. For Google Antigravity, run `agy` and follow the sign-in instructions. For Claude Code, use version 2.1.352 or later and run `claude` to sign in to your personal account. The game verifies a Pro, Max, or Ultra subscription and excludes API keys from the process it starts.

In the game, choose a provider, then set the model and reasoning level for the Game Master, Advisor, Author, Curator, Translator, and Biographer. You can change providers during a campaign. Changes take effect with the next request.

![AI settings showing the active CLI and the model and reasoning controls for each role](immagini/eng/impostazioni-ia.png)

The game suggests a model and reasoning level for each role. Choose **CLI default** to let the provider decide. With Claude Code, you can choose an alias that follows updates or pin an explicit version. If the CLI maps `fable` to Fable 5.2, for example, you can select the alias or pin version 5.2. Check your plan terms. In noninteractive mode, Fable can use additional credits without asking for confirmation. [Anthropic’s model configuration guide](https://code.claude.com/docs/en/model-config#fable-and-usage-credits)

If a selected model is no longer in the catalog, the game keeps your selection and blocks requests that use it. Click **Refresh models** to check again. If it is still missing, choose another option or **CLI default**, then click **Save**. If the catalog is temporarily unavailable, your saved selections remain visible as configured.

The game checks the Translator’s model when translation is needed. For a custom character, this happens before the editor opens. The Biographer’s model is used only when you send a message. During campaign creation, the game checks the models for the Game Master, Author, Advisor, and Curator. For each distinct model it needs to check, it sends the Italian prompt `sei operativo e funzionante?` once at the lowest available reasoning level. These requests may use quota or credits.

If a check fails, the game names the affected roles and stops creation before translating or saving the campaign. Change the model in **Settings → AI** and try again. A successful check confirms access at that moment. Your quota can still run out later. Loading or resuming an existing campaign skips these additional checks.

If a CLI exits with an error, the game displays a short diagnosis and keeps raw logs private. If the CLI reports that the Game Master session requested for resumption is missing, the game retries once using the saved context.

If Claude Code reports that extra usage is disabled, check which models your plan covers. The CLI catalog may also list models outside your subscription. If preparation stopped, choose a covered model under **Settings → AI** and save, or keep the model and check your credits with Anthropic. Then click **Resume preparation** in the saved campaign. [Claude Fable models on your plan](https://support.claude.com/en/articles/15424964-claude-fable-models-on-your-plan)

With Claude Code, read-only roles get the Read tool. The Game Master and Curator also get Edit and Write with a rule for the wiki. The CLI controls these permissions. Operating-system isolation is outside their scope.

The game stores your choices in `%LOCALAPPDATA%\VerbaFabula\agenti.json`. The first automatic save also records the profiles with the models configured at that point. **Settings → AI** shows only detected providers. If an update adds a provider, the game fills in the missing profile from the defaults and preserves your other settings. If the file contains corrupted or incompatible data, the game archives it in the same folder with a timestamp and the `.bak` suffix, restores the settings, and shows the backup path and active CLI. If you had already started an action, you can choose whether to send it to the restored CLI.

If Windows prevents the game from reading or backing up the file, the game reports the problem and stops the request. Check the permissions, whether another program has the file open, and the available disk space.

## Add a custom setting

1. Open the `ambientazioni` folder next to `VerbaFabula.exe`.
2. Copy the complete setting folder into it, using a name that is new to the folder. A setting with a single language still needs a subfolder for that language, for example `ambientazioni\porto-lunare\ita\ambientazione.json`. Keep the manifest, `personaggio.md`, and the `wiki` folder together.
3. Start the game or click **Refresh list** on the PC or **Refresh** in the browser. The setting appears as a single entry under **New campaign**.

The catalog shows the title and description in the interface language. If that edition is missing, it uses the first available language in alphabetical order by code. With Italian menus and a setting available in German (`deu`) and English (`eng`), for example, you will see the German preview. If you decide to play in French and a translation is needed, the game translates from English. Browsing the catalog uses no AI quota.

## Create a campaign

Under **New campaign**, choose a setting and check the campaign language. You can use the preset character or select **Create your own character**. If materials are missing in the selected language, the game translates and saves them before opening the editor. If saving fails, free up space or check your permissions and select **Retry saving**. The retry uses no additional translation quota as long as the game still has the results and the sources are unchanged.

![The character description and the Biographer’s suggestions in the character editor](immagini/eng/pg-creator.png)

Write or paste the description and click **Create campaign** at the bottom right. The chat is optional. You can start with a blank page and ask the **Biographer** to invent a sorceress or ask for help fleshing out part of your draft. Ask about places or customs and the Biographer replies in the chat. The Biographer consults the public wiki and uses the campaign language in both the chat and the description.

Keep writing while you wait. The game applies compatible edits automatically. If you and the Biographer edit the same passage, choose **Keep my text** or **Use proposal**. On the PC, select one conflict at a time from the numbered menu. In the browser, click **View conflicts**, which is also available from the chat. Once the conflicts are resolved, you can create the campaign.

You can cancel the Biographer’s work. If you click **Create campaign** while the Biographer is working, the game asks for confirmation before stopping it and using the text currently shown.

The description and conversation are saved automatically on the PC. You can reopen one draft per setting and campaign language, even after restarting. All paired devices can read it. To continue on another device, wait for **Saved**, go back, and reopen the draft on that device. On a phone, use the two tabs to switch between the description and the conversation.

**New character** (**New** on smaller screens) asks for confirmation before clearing the draft and chat. Once the campaign is saved, the game removes the draft it used. The Game Master receives the confirmed description and may ask for clarification. Reply in the chat at turn zero. Clarifications stay in the history while the turn remains at zero. Once a valid character sheet is saved, the Author prepares the main arc and local storylines. The Game Master opens the first scene.

For the first arc, the Author proposes six distinct ideas. A second request develops one chosen at random along with the local storylines. The game keeps the choice private until the storylines are ready. If **Preparation interrupted** appears, read the message on the PC, fix the reported problem, and use **Resume preparation** to continue from the saved state without rebuilding the character sheet. Stories can still share elements. Later arcs take the events of your campaign into account.

A custom character sheet starts with your submitted description and preserves its whitespace, paragraphs, and Markdown formatting. Later information can fill it out. The preset character’s original profile stays in the setting and is copied into the campaign only when you choose that character.

## Play and ask for advice

Write to the Game Master in the chat to take an action. A request for clarification pauses the pending action in the same scene and turn. Your reply completes the action. The Advisor answers while the story is paused, using the campaign information available to that role. The chat supports paragraphs, bold text, and bulleted lists.

Find the full character sheet and its sections under **Journal → Character sheet and inventory**. The game maintains it in the campaign’s public wiki. Sections include personal details, appearance, biography, abilities, inventory, finances, conditions, personality, relationships, and goals.

Use **Search chat** to find earlier conversations. The history file, `storico.json`, records the player’s exchanges with the Game Master and Advisor in order. It also records the scene’s location, date, time, and weather.

## Play from another device

Open **Remote access** on the PC to continue the same game in the browser on another device. The PC runs the agents and stores campaigns and notes. Keep the PC on and VerbaFabula open. The HTTPS server starts out off every time you launch the game. You can play on the PC without setting it up.

### First connection

1. Connect the PC and the device to the same home network. On the PC, open **Remote access** and choose **Pair with QR**. VerbaFabula selects the saved private network or the only network available. If needed, choose the correct one with **Change network**. If the network is missing, check its profile in Windows Settings. Use the private profile only on a network you know.
2. If the game offers to configure the firewall, choose **Configure** and approve the Windows prompt as an administrator. **Continue without changes** leaves the rules as they are and your device may be unable to connect. Keep those ports closed on your router.
3. The server starts and the QR code appears. Leave the window open. Scan the code with the camera and open the link in your browser. If you have already installed this PC’s certificate, go straight to HTTPS pairing. Otherwise, download `VerbaFabula-CA.crt`.
4. **Verify the certificate before installing it.** Someone on the network could tamper with the HTTP guide. Use a trusted tool on your device to calculate the file’s SHA-256 fingerprint and compare it in full with the one in the Windows window. If it differs or you cannot verify it, delete the download and use the manual transfer described below. A trusted CA can certify other sites too.
5. Install the verified file as a **CA certificate** using your operating system’s instructions. Return to the same browser tab and choose **Continue with HTTPS**.
6. Check that the HTTPS address matches the one on the PC. Stop if your browser shows a security warning. On the PC, choose **Show code**. **Enter the six digits only over HTTPS.** Choose a recognizable device name and tap **Request access**. On the PC, check the name and select **Authorize** only for your own request. The guide closes after approval, denial, cancellation, 10 minutes, or five incorrect codes.

To add another device, choose **Pair with QR** again. You can do this while someone is connected. **Cancel pairing** or closing the window ends the current pairing and keeps the server running. To turn it off, choose **Stop server**.

### Install the certificate

The menus vary by operating system and version. These steps cover certificate installation. Game compatibility with iPhone and iPad is still unverified.

- **Android**. In Settings, search for **Install a certificate**, choose **CA certificate**, and select the verified file. [Google’s certificate guide](https://support.google.com/googlepixeltablet/answer/2844832?hl=en)
- **iPhone and iPad**. After installing the verified certificate profile, enable trust for the VerbaFabula CA only under **Settings → General → About → Certificate Trust Settings**. [Apple’s certificate guide](https://support.apple.com/en-us/102390)

### Manual transfer and direct QR code

On the PC, open **Advanced options → Export CA certificate** or choose **Export CA certificate for USB** next to the QR code. Transfer the public certificate directly over USB. Install only the file from your PC on your device. If this CA is already installed, you can skip the transfer. Choose **Advanced options → Direct HTTPS QR code** to skip the HTTP guide. You can also open the HTTPS address and enter the manual ID under **Can’t open the QR code?**

If the guide’s port is in use, the game offers the direct HTTPS QR code. If the guide fails to open, check the firewall and try **Can’t open the QR code? → Use IP address in QR code** or use manual transfer.

### Resume playing

Open **Remote access → Start server** and visit the same address with the browser you already authorized, usually `https://verbafabula.local`. If your browser supports it, you can add VerbaFabula to your Home Screen. The shortcut still needs a connection to the PC.

By default, the game keeps the PC awake while the server is running. You can turn off **Keep the PC awake while the server is running** in **Advanced options**. VerbaFabula remembers your choice after restarting.

The default HTTPS port is `443`. If it is in use, the game offers **Use 8443** when available. With the server off, you can also choose a port from `1024` through `65535` in **Advanced options**. Then click **Start server** or **Pair with QR** and configure the firewall if prompted. The game remembers the port. Use the updated address, for example `https://verbafabula.local:8443`. Update your bookmarks and recreate the Home Screen shortcut if needed. You can keep using the same certificate after changing only the port.

Each authorized device can view the catalog, create or open campaigns, play, and read and edit notes. **Campaigns** returns every device to the menu. Campaign deletion and AI settings are available on the PC. The game accepts one action at a time. If you close the browser during a turn, the game keeps processing it. When you reopen the page, check the last exchange before sending the message again.

On a phone, use the bottom bar to switch between **Game**, **Advisor**, **Sheet**, **Journal**, and **Notes**. Scroll through the story to reread past turns. To play, type in the field at the bottom and tap the send button above the keyboard. In landscape mode, close the keyboard to see all five sections if it leaves room only for typing. On a landscape tablet, you can keep the story and a second section side by side when there is enough room.

Only one editor can modify the notes at a time. To switch devices, wait for the save and switch tabs. After about a minute without contact, the PC releases the editor. Use the PC editor for documents with complex formatting.

If the connection drops while you are writing, the browser pauses editing and keeps the text selectable. **Copy your draft before closing or reloading the page.** It exists only in memory. Wait for the connection to return or click **Retry**. If the saved text on the PC has changed, the browser asks for confirmation before discarding the draft. Copy the parts you want to keep and add them back after reviewing the notes.

If the PC reports a save error, the game stops you from leaving the campaign. The PC retries after 10 seconds. Check the message on the PC and click **Retry** in the browser before leaving.

### Troubleshoot and stop remote access

- **The local hostname fails to open.** Try the IP address under **Can’t connect?** or enable **Use IP address in QR code** during pairing. Check that the network allows devices to talk to each other. Guest networks often isolate them. If you changed the network, port, or executable path, you can rerun **Advanced options → Configure firewall**.
- **The browser asks you to pair again.** Authorization applies to that browser and hostname or IP address. Switching from the local hostname to the IP, clearing cookies, or waiting 180 days may require a new pairing. Revoke authorizations you no longer use.
- **The connection drops.** Check the network and the status in **Remote access**. The server stops if the selected private network becomes unavailable. Refresh the network list and restart it on the network you want.
- **You want to disconnect one device.** Click **Revoke** next to its name on the PC, even if the device is offline. **Stop server** disconnects every device and keeps the pairings. You can keep playing on the PC.
- **You want to retire remote access.** Revoke your devices, stop the server, and choose **Advanced options → Remove rules**. On each device, remove only the VerbaFabula CA certificate from its certificate settings. Keep the private `%LOCALAPPDATA%\VerbaFabula\remoto\` folder on the PC, separate from campaigns.

## Campaigns, wiki, and local data

Each campaign has its own copy of the setting. The wiki has public information and private secrets, and grows with pages for commitments, discoveries, relationships, and events. The game manages the indexes and records for both sections. A Curator checks the wiki for continuity periodically and when an arc ends or is abandoned.

Campaign data lives under `%LOCALAPPDATA%\VerbaFabula\campagne\<id-ambientazione>\campagna_<numero>\`. The folder contains `ambientazione/`, `stato/`, and, once you first save notes, `note.rtf`. In `stato/`, you will find `campagna.json`, `storico.json`, `wiki/`, and `trame/`. The public wiki starts at `stato/wiki/pubblica/indice.md`. The `stato/wiki/privata/` and `stato/trame/` folders may contain spoilers. The game keeps separate working views for each role under `%LOCALAPPDATA%\VerbaFabula\workspace\`. They stay on disk until the campaign is deleted and synchronize with committed data before every request. Personal notes stay outside these views. The campaign’s `workspace.txt` records the workspace folder key for reference.

You can keep a wiki page open for reading while you play. If the editor allows reading but prevents replacement, the game keeps the change in `.transazione/` and updates the other files immediately. The open page may show an older version. Close the file and reopen the campaign or keep playing to complete the update. A conflict means the file on disk differs from every expected version. Keep a copy of the entire folder, including `.transazione/`. If you edited a file, save your work elsewhere and restore the original file before retrying.

To back up or transfer a campaign, close the game and copy the entire campaign folder. Include folders beginning with a dot, because `.transazione/` may contain committed changes that have yet to reach the final files. After an interruption, reopen the campaign and check the last saved exchange before repeating an action. If the Game Master’s conversation was interrupted, the game starts a new one from the committed state. If preparation was interrupted, use **Resume preparation**. When you move a campaign, `workspace.txt` is updated the next time it loads.

## Personal notes

Open **Notes** next to the Advisor to keep local notes in RTF format. The editor supports bold, italic, underlining, and lists. Notes are saved after three seconds of inactivity, when you switch tabs or return to the menu, and when you close the game.

The `note.rtf` file is in the campaign folder alongside `ambientazione/` and `stato/`. The file is stored as ordinary RTF without encryption. Your notes stay out of requests to the Game Master, Advisor, Author, and Curator. If a save fails, the editor reports the problem and retries after 10 seconds. When you exit, you can retry, return to your notes to copy them, or confirm that you want to discard your changes. If the file is unreadable, you can keep playing while the editor stays disabled to protect the original.

## Wiki reviews

By default, the Curator reviews the wiki every 25 turns and when a main arc ends or is abandoned. If both events coincide, the Curator runs a single review. You can change the interval in `gioco.settings.json` next to the executable or at the project root.

```json
{
  "wikiReviewIntervalTurns": 25
}
```

Use a positive integer. If the file is missing, the game uses 25. If it is unreadable or contains an invalid value, the game displays a warning. If a review fails, the previous wiki remains valid. You can retry by reopening the campaign, playing the next turn, or choosing **Resume preparation**.

At the end of an arc, if the review still fails after an explicit retry, the Author can continue using the last saved wiki. The review remains pending.
