# RegistaFM – éditeur gratuit en temps réel pour Football Manager 27 (FM27)

**RegistaFM by Kelyane est un éditeur FM27 en temps réel, gratuit et open source.** Charge ta partie, ouvre l'éditeur, et modifie les joueurs, le staff, les contrats et les clubs pendant que le jeu tourne.

[English](README.md) · [Türkçe](README.tr.md)

> RegistaFM s'appelait avant « Fm Editor By Kelyane ».

![La page « Mon club » : tactique, finances, transferts à venir, blessures et contrats](docs/images/my-club-fr.png)

> **Statut : 0.3 (préversion).** Windows, parties solo uniquement. Vérifié avec Football Manager 27.2.1 : sur une autre version, l'éditeur reste en lecture seule. Fais toujours une copie de ta partie avant de la modifier.
>
> **Mac :** une version pour macOS est en préparation. Elle n'est pas encore disponible.

## Les nouveautés de décembre 2026

- **« Mon club » redessiné :** la vue d'ensemble et le bilan prennent les couleurs de ton club, avec des cartes pour les joueurs.
- **Historique des saisons :** classement, trophées et meilleurs joueurs de chaque saison.
- **Joueurs similaires :** un nouvel onglet sur la page du joueur, avec tous les rôles de FM27.
- **Étiquettes « Blessé », « Suspendu » et « Mécontent »** dans les listes de joueurs.
- **Pages des compétitions et des pays :** logo ou blason, couleurs, et photo du trophée pour les compétitions.
- **Mise à jour automatique :** une nouvelle blessure ou suspension apparaît dans les listes sans appuyer sur F5.
- **Plus rapide :** la partie se lit plus vite et les pages des compétitions s'ouvrent plus vite.
- **Traductions complétées** dans les 12 langues, y compris les postes et les abréviations de rôles.

## Ce qu'il sait faire

**Mon club**
- Ta tactique, tes finances, tes transferts à venir, tes promesses, les blessures, les suspensions et les contrats qui se terminent sur une seule page, avec des boutons pour agir.
- Soigner un joueur, lever une suspension, prolonger un contrat, prolonger une promesse ou la marquer comme tenue.
- Inscrire des joueurs en championnat et en Europe, n'importe quel jour.
- Bilan de la saison : classement, résultats, meilleurs joueurs, trophées gagnés, et les chiffres de chaque joueur dans chaque compétition jouée.
- Historique des saisons : l'éditeur garde les saisons qu'il a lues, même quand le jeu en oublie les détails.

**Joueurs**
- Attributs (même cachés), CA / PA, postes, traits, condition, moral, valeur et réputation.
- Des modèles tout prêts, pour un joueur ou toute une sélection.
- Figer un joueur pour que le jeu ne puisse plus baisser ses attributs.
- Exporter le profil d'un joueur et l'importer sur un autre.
- Joueurs similaires : jusqu'à 20 joueurs d'autres clubs pour le même rôle, avec un prix et un âge maximum.

**Transferts et contrats**
- Transférer, prêter ou libérer un joueur, et signer un joueur libre.
- Changer le prix d'un transfert conclu mais pas encore effectué, et le contrat qui attend le joueur.
- Modifier le salaire, les dates, les primes et les clauses libératoires, et ajouter de nouvelles clauses.
- Donner à un joueur le permis de travail demandé par le pays de son club.

**Staff, clubs et compétitions**
- Attributs, postes et contrats du staff, avec les attributs importants pour chaque poste mis en évidence.
- Budgets, installations, stade, réputation et relations des clubs.
- Blessures, suspensions et mécontentement en étiquettes de couleur dans l'effectif, et un bouton qui lève toutes les suspensions d'un effectif.
- Primes de championnat et règles de remplacement.
- Une page pour chaque compétition et chaque pays, avec ses couleurs. Le nom d'un championnat ou d'un pays est cliquable depuis les pages des joueurs et des clubs.

**S'y retrouver**
- Recherche partout avec **Ctrl+F**, sans se soucier des accents, et filtres par poste, âge, niveau et plus.
- 12 langues, thèmes sombre et clair, montants en £, €, $ ou ₺.
- Les logos, les visages, les maillots et les photos de trophées viennent des packs graphiques que tu utilises déjà dans le jeu. Sans photo de trophée, le bilan et l'historique montrent le logo de la compétition.
- Les pages des clubs, des joueurs et du staff prennent les couleurs du club, et ses maillots s'affichent en haut de sa page.

![Les cartes de « Mon club » : meilleurs joueurs, espoirs, blessés et suspendus](docs/images/my-club-actions-fr.png)

![Le haut de sept pages de clubs, chacune aux couleurs de son club](docs/images/club-colours-fr.png)

![La page du contrat d'un joueur, avec ses primes et ses clauses](docs/images/contract-fr.png)

![Le bilan de la saison : classement, meilleurs joueurs, trophées gagnés et chiffres par compétition](docs/images/season-review-fr.png)

![Les cartes des joueurs dans le bilan : note, matchs, minutes, buts et passes](docs/images/season-review-players-fr.png)

![L'historique des saisons : classement, trophées gagnés et meilleurs joueurs de chaque saison](docs/images/season-history-fr.png)

![Un effectif avec ses joueurs blessés, suspendus et mécontents](docs/images/squad-fr.png)

![La page d'une compétition, avec son trophée, ses règles et ses primes](docs/images/competition-fr.png)

![Les joueurs similaires pour le même rôle](docs/images/similar-fr.png)

## Fait pour protéger ta partie

- **Annuler :** Ctrl+Z revient sur tes modifications.
- **Copie de secours :** un bouton copie ta dernière sauvegarde.
- **Cadenas de version :** sur une version du jeu qui n'a pas été vérifiée, l'éditeur lit mais n'écrit pas.
- **Contrôler :** après une mise à jour du jeu, un bouton compare ce que l'éditeur lit avec des valeurs connues et montre ce qui a bougé.
- **Autre partie chargée :** les modifications s'arrêtent jusqu'à ce que la nouvelle soit lue.

## Obtenir l'éditeur

Il n'y a pas encore de téléchargement prêt à l'emploi. Pour créer le `.exe` toi-même, va à [Créer l'exe](#créer-lexe).

## Comment l'utiliser

1. Lance Football Manager 27 et charge ta partie.
2. Lance `RegistaFM.exe`. Il se connecte tout seul ; lire une grosse partie prend souvent 10 à 20 secondes, plus sur un ordinateur lent.
3. Cherche un joueur, un membre du staff ou un club, change une valeur et appuie sur **Entrée**. **Échap** annule la saisie, **Ctrl+Z** annule la modification.
4. Sauvegarde dans Football Manager pour garder tes changements.

Si le jeu affiche encore une ancienne valeur, ferme le profil et rouvre-le, ou clique sur Continuer.

## Pour les curieux

Le fonctionnement technique et l'organisation des dossiers sont expliqués dans la [version anglaise](README.md#under-the-hood).

### Créer l'exe

Il faut le [SDK .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0).

```
dotnet run -c Release --project tests/SquadEditor.Tests
dotnet publish src/SquadEditor.App/SquadEditor.App.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish_folder
```

L'exe n'est pas signé, donc Windows SmartScreen peut afficher un avertissement : **Informations complémentaires → Exécuter quand même**.

## Contribuer

Les propositions de modification (pull requests) sont les bienvenues. Mettre à jour `layouts/fm27.json` est le moyen le plus simple d'ajouter un champ ou d'en corriger un après une mise à jour du jeu.

## Remerciements

- Basé sur [SquadEditor](https://github.com/yunusemreyilmaz93-pixel/SquadEditor), le projet open source d'origine (MIT).
- Certaines positions de champs ont été recoupées avec les recherches publiées par [FMLibreEditor](https://github.com/tozmoz/FMLibreEditor) et [fm-editor](https://github.com/barak14/fm-editor) ; merci à leurs auteurs. Aucun code de ces projets n'est utilisé.

## Avertissement

RegistaFM est un projet indépendant, sans lien avec Sports Interactive ou SEGA et sans leur approbation. *Football Manager* est une marque de Sports Interactive / SEGA. À utiliser sur des parties solo, à tes risques, en gardant des copies de secours.

## Licence

[MIT](LICENSE)
