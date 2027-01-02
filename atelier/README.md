# Viginti : l'atelier

Viginti, « vingt » en latin, réunit l'atelier et la table de jeu. L'atelier est l'outil
de préparation, sur PC, au calme avant la partie. Il est séparé de la table :
il tourne sur un serveur de la maison, la table sur le Raspberry Pi.

## Ce qui marche

- **Campagnes** : nom, jeu, présentation.
- **Univers** : fiches de lieux, PNJ, groupes et secrets, avec recherche. Un PNJ a
  aussi « Comment le jouer » et ses jets utiles.
- **Liens** : taper `@` dans un texte pour citer une fiche. Chaque fiche montre
  celles qui la citent. Renommer une fiche ne casse aucun lien.
- **Images des PNJ et des lieux** : choisies dans les bibliothèques ou envoyées
  depuis la fiche. À la table, le MJ les voit sur la fiche et peut les montrer aux joueurs,
  en carte posée sur l'écran partagé, qu'il agrandit au besoin.
- **Enregistrement automatique**. Si la même fiche est modifiée à deux endroits,
  l'atelier demande quelle version garder.

- **Images et sons** : la bibliothèque de la campagne. Ce qui est envoyé depuis une de ses pages y va.
- **Bibliothèque commune** : une par système de jeu, pour ce que plusieurs campagnes reprennent, avec
  mots-clés et recherche.
- **Déplacer ou copier** des fichiers d'une bibliothèque à l'autre, un par un ou en les cochant. Les
  fiches, scènes, ambiances et cartes qui s'en servent ne changent pas.
- **Ambiances** : une musique, des fonds sonores, des effets, une à trois couleurs et un mouvement de lumière.
- **Sessions** : le scénario expliqué au conteur, puis les scènes, en fil ou en plan
  de lieux au choix des joueurs. Chaque scène réunit texte, fiches, ambiance et
  illustration ou carte, et signale ce qui lui manque.
- **Cartes** : une image ou un plan simple, découpé en pièces que l'écran commun dévoilera
  une à une, avec le départ des joueurs et les pions à placer. Une carte de Dungeondraft ou d'un autre outil
  s'importe au format Universal VTT (`.dd2vtt`, `.df2vtt`, `.uvtt`) : l'image et la grille sont prêtes, et les murs,
  portes et lumières du fichier sont gardés pour plus tard.
- **Objets** à poser sur les cartes (table, lampe, chaise…) : une forme en cases, une image si on veut, et
  traversable ou non. L'image d'un PNJ peut servir de pion.
- **Étapes génériques** : des scènes proposées dans toutes les sessions.

- **Systèmes de jeu** : des packs à importer, qui disent de quoi une fiche est faite et comment
  se lisent les dés. Ars Magica 5e, L'Appel de Cthulhu 7e, Shadowrun 5e et Shadowrun Anarchy 2.0 sont fournis ;
  [PACKS.md](PACKS.md) explique comment en écrire un. Le pack part avec la campagne.
- **Livres** : les PDF de règles et de companions, rangés par système de jeu et partagés par toutes ses
  campagnes. L'atelier compte les pages et reconnaît les scans, où l'on ne pourra pas chercher. Chaque livre est
  visible ou non des joueurs, réglage qui servira à la consultation sur la table, à venir.
- **Couvertures** : les campagnes sont des livres sur une étagère. La couverture se choisit dans
  « Présentation », parmi les images de la campagne.
- **Équipes** : la table envoie une copie de chaque équipe après les parties. On y relit les
  fiches, le journal et, pour chaque campagne, les scènes déjà jouées.
- **Export et import** : une campagne et ses médias dans un seul fichier `.vcampaign`,
  pour la sauvegarder ou la passer à un autre atelier.
- **Aide d'une IA** : Claude lit une campagne, cherche les incohérences, prépare et étoffe du
  contenu. Il écrit directement ; « Changements de l'IA » montre l'avant et l'après, et revient en arrière.

À venir : envoi vers la table, et consultation des livres pendant la partie.

## Installer avec Komodo

Créer une pile `viginti` avec le contenu de [`compose.yaml`](compose.yaml), adapter les deux
lignes marquées « À adapter », puis la démarrer.
L'atelier est sur `http://<serveur>:5090`.

- MongoDB est en 4.4, la dernière version qui tourne sans les instructions AVX. Elle ne
  reçoit plus de correctifs : garder l'atelier sur le réseau local, sans ouvrir le port
  de la base.
- Il n'y a ni compte ni mot de passe : ne pas ouvrir le port 5090 sur Internet. Seul le port
  5091 est fait pour cela, voir ci-dessous.

Pour mettre à jour, dans le dossier de la pile :

```sh
docker compose pull && docker compose up -d
```

GitHub publie l'image `ghcr.io/viginti-app/viginti-atelier` à chaque changement de
`main`. Pour revenir en arrière, remplacer `latest` par l'identifiant complet d'un commit.

## Se faire aider par une IA

Le port 5091 est un serveur MCP, séparé de l'atelier : ni les pages ni l'API de l'atelier n'y
existent. Claude (site, téléphone, ordinateur) s'y connecte depuis les serveurs d'Anthropic, donc
par Internet, en HTTPS.

1. Dans la pile, ajouter le port `5091:8091`, comme dans [`compose.yaml`](compose.yaml).
2. Donner un nom à ce port dans le proxy inverse, avec un certificat. Par exemple avec nginx :

   ```nginx
   server {
     listen 443 ssl;
     server_name mcp.exemple.fr;
     # ssl_certificate et ssl_certificate_key, comme pour les autres sites
     location / {
       proxy_pass http://<serveur>:5091;
       proxy_http_version 1.1;
       proxy_buffering off;
       proxy_read_timeout 300s;
       # Les images et les sons envoyés par un lien d'envoi
       client_max_body_size 200m;
     }
   }
   ```

   Pour n'accepter que Claude, autoriser seulement `160.79.104.0/21`, sauf pour `/authorize` et `/upload`, que ton
   navigateur ouvre lui-même.
3. Dans l'atelier, « Configuration », « Aide d'une IA » : enregistrer `https://mcp.exemple.fr`.
4. Dans Claude, [Connecteurs](https://claude.ai/customize/connectors), ajouter un connecteur personnalisé avec l'adresse
   affichée, puis « Connecter ».
5. Une page demande un code : il vient du bouton « Donner un code d'accès » de l'atelier. Il sert une
   seule fois, pendant dix minutes.

L'IA lit toutes les campagnes, secrets compris, ainsi que le journal des équipes. Elle peut ajouter et
modifier fiches, sessions, scènes, ambiances, cartes et présentation, mais rien supprimer. Un accès se retire dans « Configuration ». Effacer l'adresse ferme le port.

Elle voit les images de la bibliothèque, les renomme et les classe, comme les sons, et les associe aux
fiches, scènes, ambiances et cartes. Une IA ne peut pas mettre un fichier dans sa demande. Il arrive donc :

- par un lien public en https, que l'atelier télécharge ;
- par un lien d'envoi, valable trente minutes : l'IA y envoie le fichier, ou te donne le lien pour que
  tu choisisses les fichiers, sur ton téléphone ou ton ordinateur.

Un fichier pèse au plus 200 Mo. Ce qui arrive va dans la bibliothèque de la campagne. L'IA peut ensuite le
déplacer ou le copier dans une autre. « Annuler » le retire de la campagne, sans jamais supprimer le fichier.

Avec Claude Code : `claude mcp add --transport http viginti https://mcp.exemple.fr/mcp`.

## Ranger la bibliothèque

Toutes les bibliothèques partagent le même dossier : c'est l'atelier qui retient où va chaque fichier, et rien
n'est déplacé ni dupliqué sur le disque. Un fichier copié dans deux bibliothèques garde donc un seul nom et
les mêmes mots-clés. Ceux qui ne sont encore nulle part, comme un fichier copié à la main dans le dossier,
attendent dans « À ranger », sur la page de la bibliothèque commune. Une campagne garde toujours les
fichiers dont elle se sert, même quand on les déplace ailleurs.

Tous les sous-dossiers sont lus, et leurs noms servent à la recherche. Un son est une
musique, sauf dans un dossier `ambiances` (ou `fonds`) ou `effets` (ou `bruitages`).
Le type et les mots-clés se changent ensuite dans l'atelier, qui ne modifie ni ne
supprime jamais un fichier existant.

- Le dossier est relu toutes les dix minutes, ou avec « Relire le dossier ».
- Un fichier est reconnu à son contenu : le renommer ou le déplacer ne casse rien.
- Images : JPEG, PNG, WebP, GIF, AVIF. Sons : WAV, MP3, FLAC, OGG, Opus, M4A, AAC.
- Si le NAS est monté après le démarrage de la pile, redémarrer la pile.

Les PDF envoyés depuis « Livres » vont dans `livres/`, un dossier par jeu. Un PDF copié à la main dans ce
dossier n'est pas pris : il faut l'envoyer depuis la page. Retirer un livre laisse son fichier en place.

## Passer une campagne à un autre atelier

« Exporter la campagne », dans la page Présentation, télécharge un fichier `.vcampaign`.
« Importer une campagne », sur la page des campagnes, le relit. Si la campagne est déjà là :

- **Remplacer** garde l'ancienne version sous le nom « … (avant l'import du …) ».
- **Garder les deux** ajoute une copie indépendante.

Il n'y a pas de fusion. Les médias déjà présents ne sont pas copiés une seconde fois, et
gardent leur nom et leurs mots-clés d'ici.

Les livres ne sont pas dans le fichier : ils sont lourds, et chacun a les siens.

Le fichier est un zip : les textes dans `campagne.json`, les images et les sons dans
`medias/`. À l'import, il attend dans le dossier temporaire du conteneur : prévoir sa
taille en place libre sur le disque du serveur.

## Sauvegarder

La base contient les textes, les ambiances et les mots-clés, pas les fichiers du NAS.

```sh
docker compose exec -T mongo mongodump --quiet --archive --gzip --db atelier > atelier.dump
docker compose exec -T mongo mongorestore --archive --gzip --drop < atelier.dump
```

La seconde commande remplace tout le contenu de l'atelier par celui de la sauvegarde.

## Développer

Il faut .NET 10, Node 22 ou plus récent, et Docker.

```sh
docker run -d --name atelier-mongo -p 127.0.0.1:27017:27017 mongo:4.4
dotnet run --project server/Atelier.Server
npm --prefix ui install && npm --prefix ui run dev
```

La bibliothèque est alors dans `server/Atelier.Server/donnees/bibliotheque`, à créer.

L'image se construit depuis la racine du dépôt :

```sh
docker build --build-context design=design-system --build-arg VERSION="$(tools/version.sh)" -t viginti-atelier atelier
```

Tests : `dotnet test` (démarre son propre MongoDB) et `npm --prefix ui test`.

## Choix

- Un document MongoDB par fiche, avec un numéro de version : un enregistrement fait
  depuis une copie dépassée est refusé.
- Les textes sont en Markdown. Un lien vers une fiche s'écrit `[@Nom](fiche:id)`.
- Une image ou un son a pour identifiant l'empreinte SHA-256 du fichier.
- Le port de l'IA demande OAuth 2.1, avec PKCE : c'est ce que Claude accepte. Il n'y a pas de mot de passe,
  seulement un code à usage unique que l'atelier donne, et l'atelier ne se voit que de la maison.
  Après l'accord, on ne peut revenir que vers Claude ou vers l'ordinateur lui-même. Les jetons ne sont gardés que hachés.
- Annuler un changement de l'IA ne touche que les champs qu'elle a changés, et refuse si quelqu'un a réécrit dessus.
- Un lien donné par l'IA n'est suivi que vers une adresse publique, vérifiée au moment de se connecter et à
  chaque redirection : il ne doit pas mener à la box, au NAS ou à l'atelier. Le contenu décide du type de fichier,
  pas son nom.
- Une suppression garde le document dans la base, avec une date de suppression.
