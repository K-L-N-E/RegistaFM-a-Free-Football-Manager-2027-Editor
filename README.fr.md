# RegistaFM – éditeur gratuit en temps réel pour Football Manager 27 (FM27)

**Modifie tes joueurs, ton staff, tes contrats et tes clubs pendant que Football Manager 27 tourne.** RegistaFM by K-L-N est un éditeur FM27 gratuit et open source.

[English](README.md) · [Türkçe](README.tr.md)

[![Télécharger RegistaFM 1.0 bêta](https://img.shields.io/badge/T%C3%A9l%C3%A9charger-1.0%20b%C3%AAta-7C3AED?style=for-the-badge)](https://github.com/K-L-N-E/RegistaFM-a-Free-Football-Manager-2027-Editor/releases/download/v1.0-beta/RegistaFM.exe)

![La page « Mon club » : tactique, finances, transferts à venir, blessures et contrats](docs/images/my-club-fr.png)

> **Version 1.0 bêta** · Windows · parties solo uniquement · vérifié avec Football Manager 27.2.1

## Pourquoi l'utiliser

- **En direct :** tu changes une valeur dans RegistaFM, le jeu la prend en compte sans recharger la partie.
- **Tout ton club sur une page :** tactique, finances, transferts, blessures, suspensions et contrats, avec des boutons pour agir.
- **Transferts et contrats :** transférer, prêter, prolonger, changer les clauses ou le prix d'un transfert déjà conclu.
- **Bilan et historique des saisons :** classement, trophées et meilleurs joueurs, saison après saison.
- **Joueurs similaires :** jusqu'à 20 joueurs d'autres clubs pour le même rôle.
- **Pensé pour protéger ta partie :** annulation avec Ctrl+Z, copie de secours en un clic, et aucune écriture sur une version du jeu non vérifiée.

## En images

Clique sur une image pour l'agrandir.

<table>
<tr>
<td width="50%" align="center"><a href="docs/images/my-club-actions-fr.png"><img src="docs/images/my-club-actions-fr.png" alt="Les cartes de « Mon club » : meilleurs joueurs, espoirs, blessés et suspendus"></a><br><sub>Joueurs à surveiller, blessés et suspendus</sub></td>
<td width="50%" align="center"><a href="docs/images/season-review-fr.png"><img src="docs/images/season-review-fr.png" alt="Le bilan de la saison : classement, meilleurs joueurs, trophées gagnés et chiffres par compétition"></a><br><sub>Bilan de la saison</sub></td>
</tr>
<tr>
<td width="50%" align="center"><a href="docs/images/season-review-players-fr.png"><img src="docs/images/season-review-players-fr.png" alt="Les cartes des joueurs dans le bilan : note, matchs, minutes, buts et passes"></a><br><sub>Les joueurs dans le bilan</sub></td>
<td width="50%" align="center"><a href="docs/images/season-history-fr.png"><img src="docs/images/season-history-fr.png" alt="L'historique des saisons : classement, trophées gagnés et meilleurs joueurs de chaque saison"></a><br><sub>Historique des saisons</sub></td>
</tr>
<tr>
<td width="50%" align="center"><a href="docs/images/squad-fr.png"><img src="docs/images/squad-fr.png" alt="Un effectif avec ses joueurs blessés, suspendus et mécontents"></a><br><sub>Effectif et étiquettes</sub></td>
<td width="50%" align="center"><a href="docs/images/contract-fr.png"><img src="docs/images/contract-fr.png" alt="La page du contrat d'un joueur, avec ses primes et ses clauses"></a><br><sub>Contrat, primes et clauses</sub></td>
</tr>
<tr>
<td width="50%" align="center"><a href="docs/images/similar-fr.png"><img src="docs/images/similar-fr.png" alt="Les joueurs similaires pour le même rôle"></a><br><sub>Joueurs similaires</sub></td>
<td width="50%" align="center"><a href="docs/images/competition-fr.png"><img src="docs/images/competition-fr.png" alt="La page d'une compétition, avec son trophée, ses règles et ses primes"></a><br><sub>Page d'une compétition</sub></td>
</tr>
</table>

Chaque page prend les couleurs du club :

![Le haut de sept pages de clubs, chacune aux couleurs de son club](docs/images/club-colours-fr.png)

## Installer en 3 étapes

1. Télécharge [`RegistaFM.exe`](https://github.com/K-L-N-E/RegistaFM-a-Free-Football-Manager-2027-Editor/releases/download/v1.0-beta/RegistaFM.exe). Il n'y a rien d'autre à installer.
2. Lance Football Manager 27 et charge ta partie.
3. Ouvre `RegistaFM.exe`. Il se connecte tout seul ; lire une grosse partie prend souvent 10 à 20 secondes, plus sur un ordinateur lent.

**Windows affiche un avertissement ?** L'exe n'est pas signé, c'est-à-dire qu'il n'a pas de certificat payant qui prouve son origine. Clique sur **Informations complémentaires → Exécuter quand même**.

### Faire une modification

1. Cherche un joueur, un membre du staff ou un club avec **Ctrl+F**.
2. Change une valeur et appuie sur **Entrée**. **Échap** annule la saisie, **Ctrl+Z** annule la modification.
3. Sauvegarde dans Football Manager pour garder tes changements.

Si le jeu affiche encore une ancienne valeur, ferme le profil et rouvre-le, ou clique sur Continuer.

## Questions fréquentes

**Est-ce vraiment gratuit ?**
Oui. Le code est public, sous licence MIT.

**Est-ce que ça marche sur Mac ?**
Pas encore. Une version pour macOS est en préparation.

**Avec quelle version du jeu ?**
RegistaFM est vérifié avec Football Manager 27.2.1. Sur une autre version, il lit ta partie mais ne modifie rien.

**Est-ce risqué pour ma partie ?**
Un éditeur modifie ta partie, donc le risque zéro n'existe pas. Fais toujours une copie avant : le bouton « Copie de secours » copie ta dernière sauvegarde.

**Je peux l'utiliser en ligne ?**
Non, il est fait pour les parties solo.

**D'où viennent les logos, les visages et les maillots ?**
Des packs graphiques que tu utilises déjà dans le jeu. RegistaFM n'en fournit pas.

## Tout ce qu'il sait faire

<details>
<summary><b>Voir la liste complète</b></summary>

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

</details>

<details>
<summary><b>Les nouveautés de décembre 2026</b></summary>

- **« Mon club » redessiné :** la vue d'ensemble et le bilan prennent les couleurs de ton club, avec des cartes pour les joueurs.
- **Historique des saisons :** classement, trophées et meilleurs joueurs de chaque saison.
- **Joueurs similaires :** un nouvel onglet sur la page du joueur, avec tous les rôles de FM27.
- **Étiquettes « Blessé », « Suspendu » et « Mécontent »** dans les listes de joueurs.
- **Pages des compétitions et des pays :** logo ou blason, couleurs, et photo du trophée pour les compétitions.
- **Mise à jour automatique :** une nouvelle blessure ou suspension apparaît dans les listes sans appuyer sur F5.
- **Plus rapide :** la partie se lit plus vite et les pages des compétitions s'ouvrent plus vite.
- **Traductions complétées** dans les 12 langues, y compris les postes et les abréviations de rôles.

</details>

<details>
<summary><b>Comment ta partie est protégée</b></summary>

- **Annuler :** Ctrl+Z revient sur tes modifications.
- **Copie de secours :** un bouton copie ta dernière sauvegarde.
- **Cadenas de version :** sur une version du jeu qui n'a pas été vérifiée, l'éditeur lit mais n'écrit pas.
- **Contrôler :** après une mise à jour du jeu, un bouton compare ce que l'éditeur lit avec des valeurs connues et montre ce qui a bougé.
- **Autre partie chargée :** les modifications s'arrêtent jusqu'à ce que la nouvelle soit lue.

</details>

## Pour les curieux

Le fonctionnement technique et l'organisation des dossiers sont expliqués dans la [version anglaise](README.md#under-the-hood).

### Créer l'exe

Il faut le [SDK .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0).

```
dotnet run -c Release --project tests/SquadEditor.Tests
dotnet publish src/SquadEditor.App/SquadEditor.App.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish_folder
```

## Contribuer

Les propositions de modification (pull requests) sont les bienvenues. Mettre à jour `layouts/fm27.json` est le moyen le plus simple d'ajouter un champ ou d'en corriger un après une mise à jour du jeu.

## Remerciements

- Basé sur [SquadEditor](https://github.com/yunusemreyilmaz93-pixel/SquadEditor), le projet open source d'origine (MIT).
- Certaines positions de champs ont été recoupées avec les recherches publiées par [FMLibreEditor](https://github.com/tozmoz/FMLibreEditor) et [fm-editor](https://github.com/barak14/fm-editor) ; merci à leurs auteurs. Aucun code de ces projets n'est utilisé.

## Avertissement

RegistaFM est un projet indépendant, sans lien avec Sports Interactive ou SEGA et sans leur approbation. *Football Manager* est une marque de Sports Interactive / SEGA. À utiliser sur des parties solo, à tes risques, en gardant des copies de secours.

## Licence

[MIT](LICENSE)
