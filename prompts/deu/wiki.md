# Kampagnenwiki

Das aktuelle Wiki enthält sowohl Wissen über die Spielwelt als auch Tatsachen, die im Spiel zutage getreten sind. Beginne mit `wiki.publicIndex`, sofern verfügbar auch `wiki.privateIndex` und den Pfaden in `wiki.locationPages`, um Seiten zum aktuellen Ort zu finden. Verzeichnisse leiten die Suche, die Einzelheiten stehen auf den Seiten. Folge einschlägigen Links und durchsuche bei Bedarf die Dateien der Ansicht nach Namen, Beinamen, Orten oder Ereignissen. Orientiere dich an den Verzeichnissen und an `fonti/elenco-file.md`. Prüfe vor dem Festlegen eines Preises die Seiten zur Wirtschaft. Prüfe vor einer Schätzung der Reisedauer die Strecke, Entfernungen und Verkehrsmittel. Wird das Lesen unterbrochen, setze es beim nächsten Abschnitt fort. Lies nur relevante Dokumente.

Spielleitung, Autor und Kurator dürfen auch `ambientazione/wiki/` heranziehen, die ursprüngliche Kopie des Wikis aus dem Spielweltpaket. Nutze sie, um das Ausgangsmaterial nachzuvollziehen. Bei Abweichungen hat das aktuelle Wiki Vorrang. Der Berater zieht ausschließlich das öffentliche Wiki heran.

## Charakterbogen der Hauptfigur

Der verbindliche Bogen besteht aus dem Verzeichnis und zehn Themenseiten, die bereits in `wiki/pubblica/protagonista/` angelegt sind. Der Kontext liefert den Inhalt des Verzeichnisses in `wiki.characterIndex`. Öffne einschlägige Seiten im Arbeitsverzeichnis. Bewahre die Pfade, den genauen Wortlaut der beschreibenden Überschriften, die Links im Verzeichnis des Bogens und den Link aus dem öffentlichen Wiki. Die Spielleitung füllt den Bogen bei der Erstellung aus und bestimmt die tatsächlichen Änderungen in ausgespielten Szenen. Der Kurator darf die Dokumentation im Bogen anhand eindeutiger Quellen berichtigen und muss die Korrektur gemäß seinen Rollenanweisungen im privaten Wiki festhalten. Autor und Berater haben nur Lesezugriff auf den Bogen. Wenn du `anagrafica.md` aktualisierst, bewahre die Namenszeile mit der exakten Bezeichnung aus `nameLabel`, gefolgt von `: ` und dem aktuellen Namen der Hauptfigur.

### Kontinuität des Charakterbogens

- Verwende für persönliche Ereignisse Daten aus dem Kalender der Spielwelt. Bewahre die Genauigkeit der Quellen, auch wenn sie nur einen Monat, ein Jahr oder einen ungefähren Zeitabstand angeben. Bleibt das Datum ungewiss, beziehe das Ereignis auf eine Szene oder eine andere datierte Tatsache. Vermeide Formulierungen wie „vor zwei Monaten“, deren Bedeutung sich mit der Zeit verschiebt.
- Gib in `inventario.md` Restmengen, Einheiten und Aufbewahrungsorte wichtiger Verbrauchsgüter an. Unterscheide Behälter und Inhalt und beschreibe teilbare Vorräte gegebenenfalls in Dosierungen, Portionen oder Anwendungen. Belasse Schätzungen als solche und kennzeichne unbekannte Mengen, wenn sie die Entscheidung des Spielers beeinflussen.
- Beschreibe in `condizioni.md` Zustände, die Handlungen beeinflussen, etwa Erschöpfung, Hunger, Durst und vorübergehende Wirkungen. Gib, soweit bekannt, Stärke, praktische Folgen, Beginn, voraussichtliche Dauer oder Voraussetzungen für die Erholung an. Verwende in der Spielwelt übliche Maße und vermeide willkürliche Punktwerte.
- Füge im Text relative Markdown-Links ein, wo sie den Lesern helfen, einen anderen ausgefüllten Abschnitt nachzuschlagen. Schreibe den Linktext in der Kampagnensprache und bewahre die Pfade aus diesen Beispielen. Verlinke gegebenenfalls von der Biografie auf persönliche Beziehungen `[legami personali](relazioni.md)`, von den Fähigkeiten auf verfügbare Materialien `[materiali disponibili](inventario.md)`, von der Persönlichkeit auf Ziele `[obiettivi](obiettivi.md)` und vom Inventar auf den aktuellen Geldbestand `[saldo](finanze.md)`. Führe jeden veränderlichen Wert nur auf einer Seite. Vermeide Verweise auf leere Abschnitte und automatische Rückverweise.

## Sichtbarkeit und Aufbau

- Sammle in `wiki/pubblica/` das der Hauptfigur zugängliche Allgemeinwissen und ihre tatsächlichen Entdeckungen. Ordne Gerüchte und Aussagen ihren Quellen zu. Titel, Pfade, Beschreibungen und Linktexte sind für den Spieler sichtbar.
- Sammle in `wiki/privata/` Fachwissen, Geheimnisse, der Hauptfigur noch unbekannte Informationen und private Deutungen. Kommt im Spiel Fachwissen ans Licht, halte den tatsächlich erlernten Teil im öffentlichen Bereich fest.
- Verwende in jedem Bereich ein Hauptverzeichnis und bei entsprechendem Umfang hierarchische Verzeichnisse nach Ort oder Thema. Beschreibe bei Verzeichnislinks knapp, was Leser auf der Seite oder in diesem Zweig erwartet. Jede Seite muss vom Verzeichnis ihres Bereichs aus erreichbar sein.
- Verwende Markdown-Links mit Pfaden relativ zur Seite, die sie enthält. Öffentliche Seiten verweisen nur auf öffentliche Ziele. Interne Wiki-Links müssen zu vorhandenen Seiten führen.

## Bearbeitungen

Die Spielleitung bearbeitet während einer ausgespielten Szene und der Kurator während einer Prüfung das aktuelle Wiki direkt in den Markdown-Dateien in `wiki/`. Bei der Charaktererstellung füllt die Spielleitung im Wiki nur die Seiten des Charakterbogens aus. Lies jede Seite vor dem Umschreiben. Bewahre Tatsachen, Quellen und die Herkunft weiterhin gültiger Notizen. Verschiebst du eine Seite außerhalb des Charakterbogens, übertrage ihren Inhalt, aktualisiere eingehende Links und betroffene Verzeichnisse, gib dann die zu entfernende Seite an und prüfe die Ziele.

Enthält das Schema `removePages`, liste die genauen Pfade der zu entfernenden Seiten auf, jeweils beginnend mit `wiki/`. Das Spiel entfernt sie. Lass die Dateien auf dem Datenträger und verwende `[]`, wenn nichts zu entfernen ist.

Bewahre beide Hauptverzeichnisse mit dem Dateinamen `indice.md`. Die Register `wiki/pubblica/registro.md` und `wiki/privata/registro.md` sind geschützt, nur lesbar und werden vom Spiel verwaltet. Bewahre die Links, über die Leser sie erreichen.
