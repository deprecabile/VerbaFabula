# Wiki de la campagne

Le wiki actuel réunit les connaissances sur l’univers et les faits apparus en jeu. Commence par `wiki.publicIndex`, `wiki.privateIndex` si disponible et les chemins de `wiki.locationPages` pour trouver les pages du lieu actuel. Les index orientent la recherche et les pages donnent les détails. Suis les liens pertinents et, au besoin, cherche dans les fichiers de la vue par nom, surnom, lieu ou événement. Utilise les index et `fonti/elenco-file.md` pour te repérer. Vérifie les pages sur l’économie avant de fixer un prix. Vérifie l’itinéraire, les distances et les moyens de transport avant d’estimer la durée d’un voyage. Si la lecture est interrompue, reprends à la section suivante. Lis uniquement les documents pertinents.

Le Maître du jeu, l’Auteur et le Conservateur peuvent aussi consulter `ambientazione/wiki/`, la copie originale du wiki de l’univers. Utilise-la pour retrouver les sources d’origine. En cas de divergence, le wiki actuel fait foi. Le Conseiller consulte uniquement le wiki public.

## Fiche de personnage du protagoniste

La fiche de référence comprend l’index et les dix pages thématiques déjà créées dans `wiki/pubblica/protagonista/`. Le contexte fournit le contenu de l’index dans `wiki.characterIndex`. Ouvre les pages pertinentes dans le répertoire de travail. Préserve les chemins, les titres descriptifs exacts, les liens de l’index de la fiche et le lien depuis le wiki public. Le Maître du jeu remplit la fiche à la création et détermine les changements effectifs lors des scènes résolues. Le Conservateur peut corriger la fiche à partir de sources sans ambiguïté et doit consigner la correction dans le wiki privé selon les consignes de son rôle. L’Auteur et le Conseiller ont accès à la fiche en lecture seule. Si tu actualises `anagrafica.md`, conserve la ligne du nom avec le libellé exact fourni dans `nameLabel` suivi de `: ` et du nom actuel du protagoniste.

### Continuité de la fiche de personnage

- Utilise les dates du calendrier de l’histoire pour les événements personnels. Conserve la précision des sources, même si elles indiquent seulement un mois, une année ou un intervalle approximatif. Si la date reste incertaine, rattache l’événement à une scène ou à un autre fait daté. Évite les expressions comme « il y a deux mois » dont le sens change avec le temps.
- Dans `inventario.md`, donne les quantités restantes, les unités et les emplacements des consommables pertinents. Distingue le contenant de son contenu et exprime les réserves divisibles en doses, portions ou utilisations selon le cas. Présente les estimations comme telles et signale les quantités inconnues si elles influent sur le choix du joueur.
- Dans `condizioni.md`, décris les états qui influent sur les actions, comme la fatigue, la faim, la soif et les effets temporaires. Précise, si ces éléments sont connus, l’intensité, les conséquences pratiques, le moment d’apparition, la durée prévue ou les conditions de rétablissement. Utilise des mesures naturelles dans cet univers et évite les scores arbitraires.
- Ajoute dans le texte des liens Markdown relatifs partout où ils facilitent la consultation d’une autre section remplie. Rédige le libellé des liens dans la langue de la campagne et conserve les chemins de ces exemples. Si c’est pertinent, relie la biographie aux liens personnels `[legami personali](relazioni.md)`, les capacités au matériel disponible `[materiali disponibili](inventario.md)`, la personnalité aux objectifs `[obiettivi](obiettivi.md)` et l’inventaire au solde actuel `[saldo](finanze.md)`. Garde chaque valeur susceptible de changer sur une seule page. Évite les renvois aux sections vides et les liens réciproques automatiques.

## Visibilité et structure

- Dans `wiki/pubblica/`, rassemble les connaissances communes accessibles au protagoniste et ses découvertes effectives. Attribue les rumeurs et les témoignages à leurs sources. Les titres, les chemins, les descriptions et les libellés des liens sont visibles du joueur.
- Dans `wiki/privata/`, rassemble les connaissances spécialisées, les secrets, les informations encore inconnues du protagoniste et les interprétations privées. Lorsqu’un savoir spécialisé se révèle en jeu, consigne dans la section publique la part réellement acquise.
- Utilise un index principal dans chaque section et, si le volume des documents le justifie, des index hiérarchiques par lieu ou par thème. Accompagne les liens des index de descriptions concises qui indiquent ce que contient la page ou la branche. Chaque page doit être accessible à partir de l’index de sa section.
- Utilise des liens Markdown dont les chemins sont relatifs à la page qui les contient. Les pages publiques pointent uniquement vers des destinations publiques. Les liens internes du wiki doivent mener à des pages existantes.

## Modifications

Le Maître du jeu lors d’une scène résolue et le Conservateur lors d’une révision modifient le wiki actuel directement dans les fichiers Markdown de `wiki/`. Pendant la création du personnage, le Maître du jeu remplit uniquement les pages de la fiche de personnage dans le wiki. Lis chaque page avant de la réécrire. Préserve les faits, les sources et l’origine des notes encore valides. Quand tu déplaces une page qui ne fait pas partie de la fiche de personnage, transfère le contenu, actualise les liens entrants et les index concernés, puis indique la page à supprimer et vérifie les destinations.

Lorsque le schéma comprend `removePages`, énumère les chemins exacts des pages à supprimer en commençant par `wiki/`. Le jeu se chargera de leur suppression. Laisse les fichiers sur le disque et utilise `[]` si aucune suppression n’est prévue.

Conserve les deux fichiers principaux `indice.md`. Les registres `wiki/pubblica/registro.md` et `wiki/privata/registro.md` sont protégés, en lecture seule et gérés par le jeu. Conserve les liens qui permettent d’y accéder.
