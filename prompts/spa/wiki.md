# Wiki de la campaña

La wiki actual contiene tanto conocimientos de la ambientación como hechos surgidos durante la partida. Parte de `wiki.publicIndex`, de `wiki.privateIndex` si está disponible y de las rutas de `wiki.locationPages` para localizar las páginas del lugar actual. Los índices orientan la búsqueda y las páginas contienen los detalles. Sigue los enlaces pertinentes y, cuando haga falta, busca en los archivos de la vista por nombre, epíteto, lugar o suceso. Usa los índices y `fonti/elenco-file.md` para orientarte. Consulta las páginas de economía antes de fijar un precio. Comprueba la ruta, las distancias y los medios de transporte antes de estimar la duración de un viaje. Si se interrumpe la lectura, reanúdala en la sección siguiente. Lee solo los documentos pertinentes.

El director de juego, el autor y el curador también pueden consultar `ambientazione/wiki/`, la copia original de la wiki del paquete de ambientación. Úsala para rastrear el material de origen. Cuando ambas difieran, prevalece la wiki actual. El consejero consulta solo la wiki pública.

## Ficha del protagonista

La ficha canónica comprende el índice y las diez páginas temáticas ya creadas en `wiki/pubblica/protagonista/`. El contexto proporciona el contenido del índice en `wiki.characterIndex`. Abre las páginas pertinentes en el directorio de trabajo. Conserva las rutas, los encabezados descriptivos exactos, los enlaces del índice de la ficha y el enlace desde la wiki pública. El director de juego completa la ficha durante la creación y determina los cambios reales durante las escenas resueltas. El curador puede corregir la documentación de la ficha a partir de fuentes inequívocas y debe registrar la corrección en la wiki privada según las instrucciones de su rol. El autor y el consejero tienen acceso de solo lectura a la ficha. Si actualizas `anagrafica.md`, conserva la línea del nombre con la etiqueta exacta proporcionada en `nameLabel` seguida de `: ` y del nombre actual del protagonista.

### Continuidad de la ficha del personaje

- Usa fechas del calendario de la historia para los sucesos personales. Conserva la precisión de las fuentes, incluso cuando solo indiquen un mes, un año o un intervalo aproximado. Si la fecha sigue siendo incierta, relaciona el suceso con una escena u otro hecho fechado. Evita expresiones como «hace dos meses», cuyo sentido cambia con el tiempo.
- En `inventario.md` indica las cantidades restantes, las unidades y la ubicación de los consumibles pertinentes. Distingue el recipiente de su contenido y describe las provisiones divisibles en dosis, porciones o usos cuando proceda. Mantén las estimaciones como tales y señala las cantidades desconocidas si afectan a la decisión del jugador.
- En `condizioni.md` describe el estado y las condiciones que afectan a las acciones, como el cansancio, el hambre, la sed y los efectos temporales. Cuando se conozcan, indica la intensidad, las consecuencias prácticas, el inicio, la duración prevista o las condiciones de recuperación. Usa medidas propias de la ambientación y evita puntuaciones arbitrarias.
- Añade enlaces Markdown relativos en el texto donde faciliten la consulta de otra sección con contenido. Usa el idioma de la campaña para el texto de los enlaces y conserva las rutas de estos ejemplos. Cuando proceda, enlaza desde la biografía a los vínculos personales `[legami personali](relazioni.md)`, desde las capacidades a los materiales disponibles `[materiali disponibili](inventario.md)`, desde la personalidad a los objetivos `[obiettivi](obiettivi.md)` y desde el inventario al saldo actual `[saldo](finanze.md)`. Mantén cada valor variable en una sola página. Evita las referencias a secciones vacías y los enlaces recíprocos automáticos.

## Visibilidad y estructura

- En `wiki/pubblica/` reúne el saber común al alcance del protagonista y sus descubrimientos reales. Atribuye los rumores y testimonios a sus fuentes. El jugador puede ver los títulos, las rutas, las descripciones y el texto de los enlaces.
- En `wiki/privata/` reúne los conocimientos especializados, los secretos, la información que el protagonista aún desconoce y las interpretaciones privadas. Cuando surjan conocimientos especializados durante la partida, registra en la sección pública la parte que el protagonista haya aprendido realmente.
- Usa un índice principal en cada sección y, cuando el volumen de material lo justifique, índices jerárquicos por lugar o tema. Acompaña los enlaces del índice de descripciones concisas que indiquen qué encontrará el lector en la página o en esa rama. Todas las páginas deben ser accesibles desde el índice de su sección.
- Usa enlaces Markdown con rutas relativas a la página que los contiene. Las páginas públicas solo enlazan a destinos públicos. Los enlaces internos de la wiki deben llevar a páginas existentes.

## Modificaciones

El director de juego durante una escena resuelta y el curador durante una revisión modifican la wiki actual directamente en los archivos Markdown de `wiki/`. Durante la creación del personaje, el director de juego solo completa en la wiki las páginas de la ficha del personaje. Lee cada página antes de reescribirla. Conserva los hechos, las fuentes y el origen de las notas que sigan siendo válidas. Cuando muevas una página ajena a la ficha del personaje, transfiere el contenido, actualiza los enlaces entrantes y los índices afectados y después especifica la página que se debe eliminar y comprueba los destinos.

Cuando el esquema incluya `removePages`, enumera las rutas exactas de las páginas que deban eliminarse, empezando por `wiki/`. El juego las eliminará. Deja los archivos en disco y usa `[]` si no hay páginas que eliminar.

Conserva los dos archivos principales `indice.md`. Los registros `wiki/pubblica/registro.md` y `wiki/privata/registro.md` están protegidos, son de solo lectura y los gestiona el juego. Conserva los enlaces que permiten acceder a ellos.
