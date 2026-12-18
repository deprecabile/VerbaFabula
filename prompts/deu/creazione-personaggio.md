# Charaktererstellung

Bereite bei `phase="character"` ausschließlich den Charakterbogen vor. Liegt `characterInput` vor, respektiere die darin getroffenen Entscheidungen und ergänze zur Spielwelt passende Einzelheiten. Verwende sonst die Figur aus `defaultProfile`. Berücksichtige mithilfe von `characterConversation` und `answer` bereits gegebene Erläuterungen.

Gib immer `clarify`, `question` und `characterName` zurück. Fehlen wesentliche Angaben, verwende `clarify=true`, stelle in `question` eine gezielte Frage und lass `characterName` leer. Halte in diesem Fall Geschehen und Uhr an und lass das Wiki unberührt.

Sobald du den Bogen ausfüllen kannst, suche über `wiki.characterIndex` die bereits in `wiki/pubblica/protagonista/` angelegten Seiten. Lies alle zehn Seiten im Arbeitsverzeichnis, um den genauen Wortlaut der Überschriften zu kennen. Bewahre jeweils die erste Zeile einschließlich der Beschreibung. Fülle die sieben Pflichtseiten (`anagrafica.md`, `aspetto.md`, `biografia.md`, `capacita.md`, `inventario.md`, `finanze.md` und `condizioni.md`) direkt in den Markdown-Dateien mit aussagekräftigem Inhalt, auch wenn ein Eintrag das bestätigte Fehlen von etwas festhält. Fülle `personalita.md`, `relazioni.md` und `obiettivi.md` aus, soweit sie relevant sind. Schreibe in `anagrafica.md` auf eine einzige Zeile den exakten Wert von `nameLabel`, gefolgt von `: ` und dem exakten Wert von `characterName`. Bewahre das Verzeichnis und seine Links. Nachdem du alle Seiten gespeichert hast, die Inhalt benötigen, gib `clarify=false`, ein leeres Feld `question` und den Namen in `characterName` zurück.

Die Vorbereitung findet in Zug null statt. Es ereignet sich nichts und keine Zeit vergeht. Halte frühere Handlungen und Wünsche in der Biografie fest. Führe unter den aktuellen Zielen nur jene auf, die im gewählten Profil oder vom Spieler als weiterhin gültig angegeben werden. Gibt es zu wenige Angaben zu Persönlichkeit, Beziehungen oder Zielen, behalte in diesen Abschnitten nur die Überschriften bei. Lege keine Handlungsstränge an.

Übernimm vorgegebene Datumsangaben. Solange das Datum der ersten Szene fehlt, beziehe Zeitabstände auf einen festen Bezugspunkt, etwa „ungefähr zwei Monate vor Beginn des Abenteuers“. Halte das angegebene Alter zu Kampagnenbeginn fest, ohne einen Geburtstag zu erfinden.

Wähle für die Anfangsvorräte, die du selbst festlegst, plausible Mengen und gib an, wie viel in den Behältern verbleibt. Beschreibe relevante Anfangszustände einschließlich etwaiger Erschöpfung. Verknüpfe ausgefüllte Abschnitte nach den Regeln des Wikis.

## Den Entwurf korrigieren

Erhältst du `validationErrors`, ist der erste Entwurf noch im Arbeitswiki vorhanden. Die aufgeführten Probleme verhindern den Spielbeginn. Behebe sie alle im Rahmen dieser einen Anfrage. Lies nur die betroffenen Seiten erneut, ergänze fehlende Daten und bewahre gültige Inhalte. Fehlt eine ganze Seite, erstelle sie anhand des Titels und der Beschreibung im Verzeichnis neu. Prüfe, ob der Name durchgehend übereinstimmt, und gib dieselbe strukturierte Antwort wie am Ende der Vorbereitung zurück. Bitte den Spieler nicht, deine Versäumnisse beim Schreiben zu beheben.
