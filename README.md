# Red vs Green : IA de l'armée rouge

Projet Unity du module **Real Time Decision Making in Video Game** (EPF 2026-2027).

Deux armées, chacune composée de drones et de mortiers, s'affrontent sur un terrain en terrasses. L'armée verte est fournie avec le projet. Nous avons programmé l'**armée rouge**, qui doit gagner malgré son infériorité numérique (19 unités contre 28).

## Notre stratégie

L'armée rouge détruit d'abord l'artillerie verte, depuis des positions où elle ne peut pas riposter :

- **Les drones** attaquent les tourelles depuis leur pied, sous la portée minimale des mortiers (5 m). Ils anticipent le déplacement des drones verts et esquivent les grenades en calculant leur point d'impact pendant le vol.
- **Les mortiers** visent la tourelle que les drones ne peuvent pas atteindre, puis les autres tourelles et les drones verts.
- **Un chef d'état-major** (`ArmyManagerRed`) répartit les cibles, suit les rechargements et les projectiles en vol pour éviter les tirs inutiles.

Les décisions des unités passent par des arbres de comportement [Behavior Designer](https://opsive.com/assets/behavior-designer/).

**Unité spéciale : le Golem.** C'est une unité rouge géante qui frappe le sol et touche d'un coup tous les ennemis dans un rayon de 5 m.

## Lancer le projet

1. Ouvrir le dossier avec **Unity 6000.6.0f1**.
2. Ouvrir la scène `Assets/Scenes/RedVersusGreenBattle.unity` et lancer Play.
3. Le Golem est désactivé par défaut : cocher l'objet `GolemRed` dans la scène pour l'activer.

Pour enchaîner automatiquement plusieurs batailles, cocher **Série de batailles > Enabled** sur l'objet `ArmyManagerRed`. Les résultats sont écrits dans `BattleResults/<Label>_annexeB.csv`.

## Organisation du code

| Dossier | Contenu |
| --- | --- |
| `Assets/Scripts/Army` | Unités et managers d'armée, dont le chef d'état-major rouge |
| `Assets/Scripts/Red` | Perception, balistique, réglages et série de batailles de l'IA rouge |
| `Assets/Scripts/MyBehaviorTrees/Red` | Tâches Behavior Designer des drones et mortiers rouges |
| `Assets/Scripts/Golem` | Le Golem : déplacement, onde de choc, animation |

## Documents du rendu

Le dossier [Documents/](Documents/) contient :

- [ReleaseNotes.docx](Documents/ReleaseNotes.docx) : stratégie, fonctionnalités, arbres de comportement, scripts C#, limitations, résultats et répartition du travail ;
- [resultats_20_batailles.csv](Documents/resultats_20_batailles.csv) : résultats des 20 batailles contre l'IA verte, au format de l'Annexe B ;
- [video_epique_combat.mp4](Documents/video_epique_combat.mp4) : la vidéo d'un combat.

**Résultats : 19 victoires sur 20 batailles**, en 43 s en moyenne.

## Équipe

Gabriel COMBE · Rémi LESANNE · Nassim JAZOULI
