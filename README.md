# VerbaFabula

**English** · [Italiano](README.it.md)

VerbaFabula is a narrative role-playing game for Windows. Write what you want to do, and the **Game Master** describes how the world responds. Ask the **Advisor** for guidance without advancing time in the story.

In *The Lands of the Seven Tides*, your story begins at the ford of Veyra in the year 6541. Play as Iria, a courier who dreams of sailing to the Isole di Rame, or create your own protagonist.

In *2099 – Life Under License*, ten multinationals govern Earth and bargain with autonomous AIs. In Siracusa, truck driver Dario Caruso awaits a sentence that could condemn him to forced labor for debt. Play his story or create a character and start in any city in the world.

![The Game Master opens Carlos White’s story in Los Angeles, with the Advisor panel beside the scene](docs/immagini/eng/partita.png)

## Features

- Choose your character’s actions freely and follow the consequences in the journal.
- Review your character sheet, inventory, and conversations. Personal notes are kept out of AI requests.
- Continue the same game in a browser on another device with [Remote access](docs/manual.md#play-from-another-device). Keep the PC running on the same private network.
- Resume an automatically saved campaign with its story and wiki.
- Choose from OpenAI Codex, Google Antigravity, and Claude Code, and configure the model for each role.
- Choose from eight interface languages. For new campaigns, you can also choose a different language, such as Vietnamese, under **Settings → Language**.

<details>
<summary>View the character sheet</summary>

![Carlos White’s character sheet showing his personal details and physical appearance](docs/immagini/eng/personaggio.png)

</details>

## Requirements

- Windows x64 and PowerShell.
- The .NET 11 SDK to build the game. The release includes the desktop and ASP.NET Core runtimes.
- One of the three CLIs installed and signed in to play. Requests count toward your account quota.
- The Codex CLI must support the MXC sandbox on Windows. Claude Code requires version 2.1.352 or later and a compatible personal subscription.

## Build the release

Download and extract the source code. Open PowerShell in the folder containing `VerbaFabula.slnx` and run the following command.

```powershell
.\build_release.ps1 --publicOnly
```

The script builds the game, runs the offline checks, and verifies the Windows package, which contains only the official settings. The game is in `release\verba_fabula\` and the distributable archive is at `release\verba_fabula.zip`.

## Set up the AI provider

Install a CLI and sign in to your account. On first launch, VerbaFabula looks for **Google Antigravity**, **OpenAI Codex**, and **Claude Code**, in that order. It automatically saves the first CLI it finds. To change it, go to **Settings → AI**, select a provider, and click **Save**. If saving the initial selection fails, the game shows a warning and tries again the next time it starts.

The game looks for executables in the Windows PATH and in the default installation folders. If **Create campaign** is disabled because a CLI is missing, open **Settings → AI** to search again. Reopen this panel after changing the PATH as well.

- **Codex**. Run `codex login` and verify your sign-in with `codex login status`.
- **Antigravity**. Run `agy` and follow the sign-in instructions.
- **Claude Code**. Run `claude` and sign in with your personal account. Verify your sign-in with `claude auth status --json`. The game requires a Pro, Max, or Ultra subscription recognized by the CLI.

## Launch the game

Run the following command in the same PowerShell window.

```powershell
.\release\verba_fabula\VerbaFabula.exe
```

If you’re using the ZIP, extract the entire archive and open `VerbaFabula.exe` in the extracted folder.

Open **Settings → AI**, select the CLI you signed in to, and save. Under **New campaign**, choose a setting and a protagonist, then click **Create campaign**. If the Game Master asks for clarification, reply in the chat to complete the character sheet.

## Documentation

- [Player manual](docs/manual.md)
- [Creating settings](docs/ambientazioni.md) and [customizing prompts](docs/prompt.md) (in Italian)
- [Architecture](docs/architettura.md) and [development and testing](docs/sviluppo.md) (in Italian)

## License

Copyright © 2026 deprecabile. VerbaFabula is licensed under the [GNU GPL version 3](LICENSE) (`GPL-3.0-only`).
