<p align="center">
  <img src="docs/banner.png" alt="BL4 Trainer : éditeur de sauvegarde, armurerie et trainer en direct pour Borderlands 4" width="100%">
</p>

<p align="center">
  <a href="https://github.com/TheUnknownMurda/BL4Trainer/releases/latest"><b>⬇&nbsp;Télécharger la dernière version</b></a>
  <br>
  <sub>Windows 10/11 64 bits · Borderlands 4 sur Steam · en français · gratuit</sub>
</p>

L'outil tout-en-un pour Borderlands 4 en solo : modifie ton personnage et ton inventaire, prends n'importe quelle
arme du jeu (légendaires comprises) et active des triches pendant que tu joues.

![Accueil de BL4 Trainer](docs/screenshots/accueil.png)

## Installation

1. Télécharge **`BL4Trainer-Setup-2.0.0.exe`** sur la [page des versions](https://github.com/TheUnknownMurda/BL4Trainer/releases/latest).
2. Ouvre-le. Si Windows affiche « Windows a protégé votre ordinateur », clique **Informations complémentaires**
   puis **Exécuter quand même**. Ce message s'affiche pour tous les programmes non signés (un certificat est payant).
3. Clique sur **Suivant** jusqu'à la fin. Pas de droits administrateur, rien d'autre à installer : tout est inclus.

BL4 Trainer s'ouvre à la fin, et tu le retrouves ensuite dans le menu Démarrer (et sur le bureau si la case est restée cochée).

| | |
|---|---|
| **Sans installation** | Prends `BL4Trainer-2.0.0-portable.exe` : un seul fichier, à lancer depuis n'importe quel dossier. |
| **Mettre à jour** | Installe la nouvelle version par-dessus, rien n'est perdu. Le lien **Mises à jour** en bas à gauche de l'appli ouvre la page des versions. |
| **Désinstaller** | Paramètres Windows → Applications → Applications installées → BL4 Trainer → Désinstaller. Tes sauvegardes et leurs copies de sécurité restent en place. |

## Utilisation

**Modifier une sauvegarde**

1. Ferme le jeu (l'enregistrement est bloqué tant qu'il tourne).
2. Ouvre BL4 Trainer : tes personnages s'affichent en haut, le dernier joué est déjà ouvert.
3. Fais tes changements, puis **Enregistrer** (ou Ctrl+S). Une copie de sécurité est faite juste avant.
4. Relance le jeu. Si Steam signale un conflit de synchronisation Cloud, choisis les **fichiers locaux**.

**Trainer en direct**

1. Lance le jeu et charge ta partie en **solo**.
2. Ouvre la page **Trainer** : la connexion au jeu se fait toute seule (une dizaine de secondes).
3. Active les triches avec les interrupteurs ou le pavé numérique (Verr. Num activé). Un bip confirme chaque raccourci.

## Ce que ça fait

| Page | Contenu |
|---|---|
| **Accueil** | Personnage, niveau et barre d'XP, argent, éridium, temps de jeu, ennemis tués ; actions rapides : niveau max, argent et éridium max, munitions pleines, équipement au niveau du perso, objets perdus, armurerie, trainer |
| **Personnage** | Niveau de 1 à 70 (l'XP et les points de compétence suivent), monnaies, munitions |
| **Inventaire / Banque** | Nom, rareté et niveau de chaque objet ; recherche, coller des codes d'objets, dupliquer, mettre au niveau du perso, envoyer à la banque, récupérer les objets perdus, supprimer |
| **Armurerie** | Toutes les armes du jeu, ajoutées en un clic dans le sac ou la banque |
| **Profil & cartes** | Banque partagée et jetons des cartes de coffre |
| **Trainer** | Triches en direct (tableau plus bas) |
| **Copies de sécurité** | Les copies faites avant chaque enregistrement, restauration en un clic |
| **Avancé** | Tout le contenu de la sauvegarde (YAML), avec validation, recherche, export et import |

### Armurerie

![Armurerie](docs/screenshots/armurerie.png)

Les 30 types d'armes du jeu (26 armes et 4 armes lourdes), toutes les raretés, avec les légendaires et les perles
sous leur nom (Bloodstarved, Lucian, Sideshow…). Filtres par fabricant, type et rareté, recherche, niveau, élément
et quantité. Chaque arme est construite comme le fait le jeu : rareté, une pièce par emplacement, pièces uniques des
légendaires, accessoires compatibles selon les règles lues dans le jeu. Les perles sont expérimentales.

Après une mise à jour du jeu, le bouton **Mettre à jour depuis le jeu** (jeu lancé, une arme en main) relit le
catalogue dans le jeu.

### Trainer en direct

![Trainer en direct](docs/screenshots/trainer.png)

| Triche | Raccourci | Effet |
|---|---|---|
| Mode dieu | Num 1 | aucun dégât reçu, vie et bouclier toujours pleins |
| Kit de réparation sans recharge | Num − | le kit se recharge presque instantanément |
| Dégâts infligés (×1 à ×100) | Num 0 | multiplie tous les dégâts que tu infliges |
| Cadence de tir (×1 à ×5) | Num / | arme en main |
| Précision parfaite | Num * | aucune dispersion des tirs, aucun balancement de visée |
| Munitions infinies | Num 2 | chargeur toujours plein, pas de surchauffe |
| Compétence d'action sans recharge | Num 3 | prête dès qu'elle se termine |
| Vitesse de déplacement (×1 à ×5) | Num 4 | |
| Super saut (×1 à ×5) | Num 5 | |
| Gravité réduite (×0,1 à ×1) | Num 6 | |
| Vol | Num 7 | |
| Vitesse du jeu (×0,1 à ×3) | Num 8 | ralenti ou accéléré |
| Énergie de mouvement infinie | Num 9 | double saut, vol plané, dash |
| Argent / éridium infinis | — | gardés à 999 999 999 |

- **Solo uniquement** : tout se met en pause, valeurs d'origine remises, dès qu'un autre joueur est dans la partie.
- Les valeurs d'origine reviennent quand tu désactives une triche ou que tu fermes l'appli (sauf l'argent et l'éridium gagnés).
- Aucune injection de code ni de fichier modifié dans le jeu : l'appli lit et écrit la mémoire du jeu, comme les trainers classiques.

### Inventaire

![Inventaire](docs/screenshots/inventaire.png)

## Sécurité de tes sauvegardes

- L'enregistrement est bloqué tant que le jeu tourne.
- Chaque enregistrement fait d'abord une copie dans `Documents\My Games\Borderlands 4\BL4Trainer_Backups\`
  (page **Copies de sécurité** pour revenir en arrière).
- Seules les lignes modifiées sont réécrites, le reste du fichier reste identique.
- Le fichier est relu et vérifié avant de remplacer l'original.

## Limites

- Version **Steam** uniquement : les sauvegardes Epic Games sont chiffrées autrement.
- Testé sur la build Steam 26007962. Une grosse mise à jour du jeu peut casser une partie du trainer en attendant
  une nouvelle version ; l'éditeur de sauvegarde est beaucoup moins sensible aux mises à jour.
- Les SDU ne sont pas modifiables : le jeu recalcule les jetons au chargement.
- Les points de compétence suivent le niveau (niveau − 1) pour éviter une réinitialisation de l'arbre.
- À utiliser en solo : modifier une partie partagée en coop gâche le jeu des autres.

## Questions fréquentes

**Mon antivirus ou Windows bloque le fichier.** Normal pour un programme non signé qui lit la mémoire d'un jeu
(c'est le principe d'un trainer). Le code source complet est ici, et tu peux compiler l'appli toi-même (plus bas).

**Le trainer reste sur « Connexion au jeu… ».** Attends d'être en jeu (pas dans le menu principal) avec ton personnage chargé.

**Mes changements n'apparaissent pas en jeu.** Ferme le jeu avant d'enregistrer, puis choisis les fichiers locaux
si Steam Cloud propose un conflit.

---

## Pour les développeurs

C# / WPF sur .NET 8. Prérequis : SDK .NET 8, et Inno Setup 6 pour l'installateur
(`winget install JRSoftware.InnoSetup`).

```powershell
dotnet run --project src/BL4Trainer.App   # lancer l'appli
.\build.ps1                               # release\ : installateur, version portable, ligne de commande
.\build.ps1 -Version 2.1.0                # autre numéro de version (sinon celui de Directory.Build.props)
.\build.ps1 -Logo                         # régénère aussi le logo et les images de l'installateur
```

```
src/BL4Trainer.Core        chiffrement, éditeur YAML, modèle de sauvegarde, codes d'objets, générateur d'armes
src/BL4Trainer.Core/Live   mémoire du processus, réflexion Unreal Engine 5, boucle du trainer, triches
src/BL4Trainer.App         interface WPF
src/BL4Trainer.Cli         ligne de commande (bl4save) : auto-test, exploration du jeu en direct
installer/                 script Inno Setup et images de l'assistant
tools/LogoExport           dessine le logo (docs/, icône de l'appli, images de l'installateur)
```

### Ligne de commande

`bl4save-<version>-win-x64.zip` sur la page des versions (nécessite le runtime .NET 8).

```powershell
bl4save decrypt 2.sav 2.yaml          # Steam ID déduit du chemin, sinon --id 7656…
bl4save encrypt 2.yaml 2.sav --id 7656…
bl4save selftest "<dossier des sauvegardes>"   # déchiffre, rechiffre et simule des modifications, sans rien écrire
bl4save weapons check 2.yaml          # décrit les objets d'une sauvegarde déchiffrée, vérifie l'aller-retour des codes
bl4save weapons generate bloodstarved # génère et vérifie toutes les armes, affiche celles qui correspondent
bl4save live info                     # jeu lancé : chaîne du joueur (contrôleur, personnage, monde, joueurs)
bl4save live dump pawn.DamageState 2  # propriétés et valeurs, sur 2 niveaux
bl4save live test god,speed 4         # active des triches 4 s puis restaure
bl4save live catalog                  # extrait le catalogue des armes du jeu (une arme en main)
```

### Formats

**Sauvegardes** : `AES-256-ECB( PKCS7( zlib(yaml) + longueur du yaml en uint32 little-endian ) )`.
La clé est une clé de base de 32 octets dont les 8 premiers sont combinés (XOR) avec le Steam ID 64 bits.

**Codes d'objets** : `@U` + Base85 (alphabet propre au jeu) d'un flux de bits (bit de poids faible d'abord) qui
commence par `0010000`, puis des jetons `00` « | », `01` « , », `100` VARINT, `110` VARBIT, `101` pièce.
Une arme s'écrit `type, 0, 1, niveau | 2, graine || {rareté} {pièce} … {1:élément} …`.
L'encodeur redonne à l'identique tous les objets réels testés.

**Trainer** : les structures d'Unreal Engine 5 (noms, objets, offsets des propriétés) sont détectées au lancement,
donc la plupart des patchs ne cassent rien. Deux détails non exposés par le moteur sont figés (tableau des jauges,
nom de leur définition) et pourraient changer avec une grosse mise à jour.

## Licence

Code sous licence [MIT](LICENSE) : tu peux le réutiliser, le modifier et le redistribuer, en gardant la mention de copyright.

## Avertissement

Projet de fan, non officiel, sans lien avec Gearbox Software, 2K ou Take-Two Interactive.
Borderlands est une marque de Take-Two Interactive Software, Inc. Utilisation à tes risques : l'appli fait une copie
de ta sauvegarde avant chaque enregistrement, garde-les.
