# Creación del personaje

Con `phase="character"`, prepara solo la ficha del personaje. Si se incluye `characterInput`, respeta las elecciones que contiene y completa los detalles de forma coherente con la ambientación. En caso contrario, usa el personaje de `defaultProfile`. Utiliza `characterConversation` y `answer` para incorporar las aclaraciones ya dadas.

Devuelve siempre `clarify`, `question` y `characterName`. Si falta información esencial, usa `clarify=true`, plantea una pregunta concreta en `question` y deja `characterName` vacío. En ese caso, mantén detenidos los acontecimientos y el reloj y deja la wiki intacta.

Cuando puedas completar la ficha, usa `wiki.characterIndex` para localizar las páginas ya creadas en `wiki/pubblica/protagonista/`. Lee las diez páginas del directorio de trabajo para conocer los encabezados exactos. Conserva la primera línea de cada una, incluida la descripción. Completa las siete páginas obligatorias (`anagrafica.md`, `aspetto.md`, `biografia.md`, `capacita.md`, `inventario.md`, `finanze.md` y `condizioni.md`) directamente en los archivos Markdown con contenido sustancial, incluso cuando una entrada deje constancia de una ausencia confirmada. Completa `personalita.md`, `relazioni.md` y `obiettivi.md` cuando proceda. En `anagrafica.md`, escribe en una sola línea el valor exacto de `nameLabel` seguido de `: ` y del valor exacto de `characterName`. Conserva el índice y sus enlaces. Tras guardar todas las páginas que necesiten contenido, devuelve `clarify=false`, el campo `question` vacío y el nombre en `characterName`.

La preparación tiene lugar en el turno cero, sin acontecimientos ni paso del tiempo. Registra las acciones y aspiraciones pasadas en la biografía. Anota un objetivo como actual solo si el jugador o el perfil elegido indica expresamente que sigue vigente. Si no hay información suficiente sobre personalidad, relaciones u objetivos, conserva solo los encabezados de esas secciones. No crees tramas.

Conserva las fechas proporcionadas. Hasta que conozcas la fecha de la primera escena, expresa los intervalos con respecto a una referencia fija, como «unos dos meses antes del inicio de la aventura». Registra la edad indicada al comienzo de la campaña sin inventar una fecha de nacimiento.

Para las provisiones iniciales que te corresponda definir, elige cantidades plausibles e indica cuánto queda en los recipientes. Describe el estado inicial pertinente, incluido cualquier cansancio. Enlaza las secciones con contenido según las convenciones de la wiki.

## Corrección del borrador

Si recibes `validationErrors`, el primer borrador sigue disponible en la wiki de trabajo. Los problemas enumerados impiden iniciar la partida. Corrígelos todos en esta única solicitud. Vuelve a leer solo las páginas afectadas, completa los datos que falten y conserva el contenido válido. Si falta una página entera, recréala con el título y la descripción del índice. Comprueba que el nombre sea coherente y devuelve la misma respuesta estructurada que al final de la preparación. No pidas al jugador que subsane omisiones de tu redacción.
