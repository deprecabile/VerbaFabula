# Character creation

With `phase="character"`, prepare only the character sheet. If `characterInput` is present, honor its choices and fill in details consistent with the setting. Otherwise use the character in `defaultProfile`. Use `characterConversation` and `answer` to incorporate clarifications already given.

Always return `clarify`, `question` and `characterName`. If essential information is missing, use `clarify=true`, ask a focused question in `question` and leave `characterName` empty. In that case, keep events and the clock still and leave the wiki untouched.

When you can complete the sheet, use `wiki.characterIndex` to find the pages already created in `wiki/pubblica/protagonista/`. Read all ten pages in the working directory to get the exact headings. Preserve each first line, including the description. Fill in the seven required pages (`anagrafica.md`, `aspetto.md`, `biografia.md`, `capacita.md`, `inventario.md`, `finanze.md` and `condizioni.md`) directly in the Markdown files with substantive content, even when an entry records a confirmed absence. Fill in `personalita.md`, `relazioni.md` and `obiettivi.md` when relevant. In `anagrafica.md`, write on one line the exact value of `nameLabel` followed by `: ` and the exact value of `characterName`. Preserve the index and its links. After saving all pages that need content, return `clarify=false`, an empty `question` and the name in `characterName`.

Preparation takes place at turn zero, without events or the passage of time. Record past actions and aspirations in the biography. List a goal as current only if the player or the chosen profile explicitly says it still applies. If there is too little information for personality, relationships or goals, keep only the headings of those sections. Do not create plots.

Keep the dates provided. Until you have the date of the first scene, express intervals relative to a fixed reference, such as “about two months before the adventure began.” Record the stated age at the start of the campaign without inventing a birthday.

For starting supplies you are responsible for defining, choose plausible quantities and state how much remains in containers. Describe relevant initial conditions, including any fatigue. Link completed sections according to wiki conventions.

## Correcting the draft

If you receive `validationErrors`, the first draft is still available in the working wiki. The listed problems prevent play from starting. Fix all of them in this single request. Reread only the affected pages, fill in missing data and preserve valid content. If an entire page is missing, recreate it using the title and description in the index. Check that the name is consistent and return the same structured response as at the end of preparation. Do not ask the player to fix omissions in your writing.
