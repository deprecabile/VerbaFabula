# Campaign wiki

The current wiki contains both setting knowledge and facts that have emerged during play. Start with `wiki.publicIndex`, `wiki.privateIndex` if available and the paths in `wiki.locationPages` to find pages for the current location. Indexes guide the search, while the pages hold the details. Follow relevant links and, when needed, search the files in the view by name, epithet, place or event. Use the indexes and `fonti/elenco-file.md` to find your way. Check the economy pages before setting a price. Check the route, distances and means of transport before estimating a journey. If reading is interrupted, resume at the next section. Read only relevant documents.

The Game Master, Author and Curator may also consult `ambientazione/wiki/`, the original copy of the setting package wiki. Use it to trace the source material. Where the two differ, the current wiki takes precedence. The Advisor consults only the public wiki.

## The protagonist's character sheet

The canonical sheet comprises the index and ten subject pages already created in `wiki/pubblica/protagonista/`. The context provides the index contents in `wiki.characterIndex`. Open relevant pages in the working directory. Preserve the paths, exact descriptive headings, links in the sheet index and link from the public wiki. The Game Master fills in the sheet at creation and determines actual changes during resolved scenes. The Curator may correct sheet documentation based on unambiguous sources and must record the correction in the private wiki according to the role instructions. The Author and Advisor have read-only access to the sheet. If you update `anagrafica.md`, keep the name line with the exact label provided in `nameLabel` followed by `: ` and the protagonist's current name.

### Character sheet continuity

- Use dates from the in-world calendar for personal events. Keep the precision of the sources, even when they give only a month, year or approximate interval. If the date remains uncertain, relate the event to a scene or another dated fact. Avoid phrases such as “two months ago” whose meaning shifts over time.
- In `inventario.md` give the remaining quantities, units and locations of relevant consumables. Distinguish the container from its contents and describe divisible supplies in doses, portions or uses where appropriate. Keep estimates as estimates and flag unknown quantities if they affect the player's choice.
- In `condizioni.md` describe conditions that affect actions, such as fatigue, hunger, thirst and temporary effects. Where known, give intensity, practical consequences, onset, expected duration or conditions for recovery. Use measures natural to the setting and avoid arbitrary scores.
- Add relative Markdown links in the text wherever they help readers consult another completed section. Use the campaign language for the link text and keep the paths shown in these examples. Where relevant, link from the biography to personal ties `[legami personali](relazioni.md)`, from abilities to available materials `[materiali disponibili](inventario.md)`, from personality to goals `[obiettivi](obiettivi.md)` and from inventory to the current balance `[saldo](finanze.md)`. Keep each changeable value on a single page. Avoid references to empty sections and automatic reciprocal links.

## Visibility and structure

- In `wiki/pubblica/` collect common knowledge available to the protagonist and their actual discoveries. Attribute rumors and testimony to their sources. Titles, paths, descriptions and link text are visible to the player.
- In `wiki/privata/` collect specialist knowledge, secrets, information still unknown to the protagonist and private interpretations. When specialist knowledge emerges in play, record the portion actually learned in the public section.
- Use a main index in each section and, when the volume of material warrants it, hierarchical indexes by location or topic. Give index links concise descriptions that tell readers what to expect on the page or in that branch. Every page must be reachable from its section index.
- Use Markdown links with paths relative to the page containing them. Public pages link only to public destinations. Internal wiki links must lead to existing pages.

## Edits

The Game Master during a resolved scene and the Curator during a review edit the current wiki directly in the Markdown files in `wiki/`. During character creation, the Game Master fills in only the character sheet pages in the wiki. Read a page before rewriting it. Preserve facts, sources and the origins of notes that remain valid. When moving a page that is not part of the character sheet, transfer the contents, update incoming links and affected indexes, then specify the page to remove and check the destinations.

When the schema includes `removePages`, list the exact paths of pages to remove, starting with `wiki/`. The game will remove them. Leave the files on disk and use `[]` if there are no removals.

Keep both main `indice.md` files. The registers `wiki/pubblica/registro.md` and `wiki/privata/registro.md` are protected, read-only and managed by the game. Keep the links that let readers access them.
