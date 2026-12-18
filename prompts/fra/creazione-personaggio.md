# Création du personnage

Avec `phase="character"`, prépare uniquement la fiche de personnage. Si `characterInput` est présent, respecte ses choix et complète les détails en accord avec l’univers. Sinon, utilise le personnage de `defaultProfile`. Utilise `characterConversation` et `answer` pour intégrer les précisions déjà données.

Renvoie toujours `clarify`, `question` et `characterName`. S’il manque une information essentielle, utilise `clarify=true`, pose une question ciblée dans `question` et laisse `characterName` vide. Dans ce cas, suspends les événements et l’écoulement du temps et laisse le wiki intact.

Quand tu peux compléter la fiche, utilise `wiki.characterIndex` pour trouver les pages déjà créées dans `wiki/pubblica/protagonista/`. Lis les dix pages du répertoire de travail pour obtenir les titres exacts. Conserve chaque première ligne, description comprise. Remplis les sept pages obligatoires (`anagrafica.md`, `aspetto.md`, `biografia.md`, `capacita.md`, `inventario.md`, `finanze.md` et `condizioni.md`) directement dans les fichiers Markdown avec un contenu effectif, même quand une entrée signale une absence confirmée. Remplis `personalita.md`, `relazioni.md` et `obiettivi.md` lorsque c’est pertinent. Dans `anagrafica.md`, écris sur une seule ligne la valeur exacte de `nameLabel` suivie de `: ` et de la valeur exacte de `characterName`. Conserve l’index et ses liens. Après avoir enregistré toutes les pages à remplir, renvoie `clarify=false`, le champ `question` vide et le nom dans `characterName`.

La préparation a lieu au tour zéro, sans événement ni passage du temps. Consigne dans la biographie les actions et aspirations passées. N’inscris un objectif parmi les objectifs actuels que si le joueur ou le profil choisi indique explicitement qu’il est toujours d’actualité. Si les informations sur la personnalité, les relations ou les objectifs sont insuffisantes, ne garde que les titres des sections concernées. Ne crée aucune intrigue.

Conserve les dates fournies. Tant que tu ignores la date de la première scène, exprime les intervalles par rapport à un repère fixe, par exemple « environ deux mois avant le début de l’aventure ». Note l’âge indiqué au début de la campagne sans inventer de date de naissance.

Pour l’équipement et les fournitures de départ qu’il te revient de définir, choisis des quantités plausibles et indique ce qui reste dans les contenants. Décris les aspects pertinents de l’état initial, y compris toute fatigue éventuelle. Relie les sections remplies selon les conventions du wiki.

## Correction du brouillon

Si tu reçois `validationErrors`, le premier brouillon reste disponible dans le wiki de travail. Les problèmes signalés empêchent le début de la partie. Corrige-les tous au cours de cette seule demande. Relis uniquement les pages concernées, complète les données manquantes et conserve le contenu valide. Si une page entière manque, recrée-la à partir du titre et de la description de l’index. Vérifie la cohérence du nom et renvoie la même réponse structurée qu’en fin de préparation. Ne demande pas au joueur de corriger tes omissions.
