<p align="center"><img src="docs/logo.png" width="96" alt="Logo"></p>

<h1 align="center">Envoyer vers le NAS</h1>

<p align="center">
Une petite appli Windows, simple et sans risque, pour copier des photos et des fichiers vers un NAS ou un dossier partagé du réseau.<br>
Pensée pour les personnes qui ne sont pas à l'aise avec l'informatique.
</p>

<p align="center">
<a href="../../releases/latest"><b>⬇ Télécharger la dernière version</b></a> ·
<a href="#installation">Installation</a> ·
<a href="#utilisation">Utilisation</a> ·
<a href="#ce-qui-rend-lenvoi-sûr">Sécurité</a> ·
<a href="#compiler-le-projet">Compiler</a> ·
<a href="CONTRIBUTING.md">Contribuer</a>
</p>

![Fenêtre principale](docs/captures/accueil.png)

## Pourquoi cette appli ?

Copier beaucoup de petits fichiers (des milliers de photos, par exemple) vers un partage réseau avec l'Explorateur Windows est lent : il copie un fichier après l'autre. L'outil `robocopy`, présent dans Windows, sait copier plusieurs fichiers en même temps, mais il s'utilise en ligne de commande, et une option mal choisie (`/MIR`, `/PURGE`…) peut effacer des fichiers.

« Envoyer vers le NAS » donne à `robocopy` une interface claire, à la manière de WinSCP :

1. on choisit **ce qu'on envoie** (glisser-déposer ou boutons) ;
2. on choisit **où le mettre** sur le NAS (navigation dans les dossiers, création de dossier) ;
3. on clique sur **Envoyer**, et on suit la progression ;
4. un **résumé clair** dit ce qui est arrivé, ce qui était déjà là, et ce qui a posé problème.

Elle fonctionne avec n'importe quel NAS ou serveur qui partage des dossiers en SMB (Synology, QNAP, TrueNAS, Freebox, partage Windows, Samba sous Linux…), ainsi qu'avec les lecteurs réseau (`Z:`) et n'importe quel autre dossier (disque externe, autre partage).

## Fonctionnalités

- **Glisser-déposer** de fichiers et de dossiers, ou boutons « Ajouter des fichiers… » / « Ajouter un dossier… ».
- **Clic droit > Envoyer vers > Envoyer vers le NAS** depuis l'Explorateur.
- **Choix de la destination** : partages du NAS trouvés automatiquement, lecteurs réseau, ou « Autre dossier… » ; navigation dans les sous-dossiers, bouton « Nouveau dossier » ; l'appli se souvient du dernier dossier utilisé.
- **Copie rapide** : `robocopy` multithread (16 fichiers à la fois) pour les petits fichiers, et les gros fichiers un par un avec leur pourcentage.
- **Progression** : barre, nombre de fichiers, volume, vitesse, temps restant, fichier en cours, progression dans la barre des tâches.
- **Arrêt possible** à tout moment, et **reprise** simplement en relançant le même envoi.
- **Résumé final** : fichiers envoyés, déjà présents, renommés, en erreur (avec la raison en clair), bouton « Réessayer ce qui manque ».
- **Journal** de chaque envoi (gardé 6 mois), consultable depuis l'appli.
- **Connexion** au NAS avec la fenêtre standard de Windows (case « Mémoriser » incluse) : l'appli n'enregistre jamais aucun mot de passe.
- L'ordinateur **ne se met pas en veille** pendant un envoi.
- Aucun prérequis : un seul `.exe`, .NET est inclus. Installation sans droits administrateur.

| Premier lancement | Envoi en cours |
|---|---|
| ![Premier lancement](docs/captures/premier-lancement.png) | ![Envoi en cours](docs/captures/envoi.png) |

| Fichier déjà présent mais différent | Résumé |
|---|---|
| ![Conflit](docs/captures/conflit.png) | ![Résumé](docs/captures/resume.png) |

## Ce qui rend l'envoi sûr

L'objectif est qu'on ne puisse **rien perdre**, même en cliquant n'importe où.

- **Rien n'est jamais effacé ni remplacé sur le NAS.** L'appli n'utilise jamais `/MIR` ni `/PURGE`, et lance `robocopy` avec `/XC /XN /XO` : un fichier déjà présent sur le NAS n'est jamais réécrit.
- **Comparaison avant la copie.** Pour chaque fichier, l'appli regarde ce qu'il y a déjà sur le NAS (taille et date de modification, à 2 secondes près) :
  - même fichier : il est sauté (pas renvoyé) ;
  - même nom mais contenu différent : l'appli **demande** quoi faire : « Garder les deux » (le fichier arrive à côté sous le nom `photo (2).jpg`) ou « Ne pas envoyer ». Si une copie renommée identique existe déjà, aucun nouveau doublon n'est créé.
- **Reprise.** Relancer le même envoi ne recopie que ce qui manque.
- **Pas de fichier abîmé.** Si on arrête l'envoi, ou si la connexion est coupée, la copie inachevée est retirée. Seuls les fichiers **créés par cet envoi** peuvent être retirés, jamais ceux qui étaient déjà sur le NAS. Si l'ordinateur s'éteint en plein envoi, ce nettoyage se fait au lancement suivant.
- **Vérification finale.** Chaque fichier est contrôlé sur le NAS (taille et date ; contenu complet pour un fichier modifié juste avant l'envoi).
- **Contrôles avant de commencer** : NAS joignable, droit d'écriture, place libre suffisante.
- **Messages compréhensibles** : NAS éteint ou réseau coupé, identifiants refusés, NAS plein, fichier ouvert dans un autre programme, nom trop long, fichier OneDrive non téléchargé…
- **Fichiers ignorés** : `Thumbs.db`, `desktop.ini`, `.DS_Store` et les fichiers temporaires d'Office (`~$…`).
- Les jonctions et liens symboliques ne sont pas suivis (pas de boucle infinie).

## Installation

Windows 10 ou 11, 64 bits.

**Avec l'installeur (recommandé)** : téléchargez `Installer-EnvoiNAS.exe` depuis la [dernière version](../../releases/latest), double-cliquez dessus, puis « Installer » et « Terminer ».

**Sans installeur** : téléchargez `EnvoiNAS-installation.zip`, faites clic droit > « Extraire tout… », puis double-cliquez sur `Installer.cmd`.

Dans les deux cas, l'installation se fait pour l'utilisateur actuel, **sans droits administrateur**, dans `%LOCALAPPDATA%\Programs\EnvoiNAS`, avec une icône sur le Bureau, une dans le menu Démarrer et une entrée dans le menu « Envoyer vers ». Pour désinstaller : Paramètres > Applications (installeur), ou `Desinstaller.cmd` (zip).

> L'exe n'est pas signé numériquement. Au premier lancement, Windows peut afficher « Windows a protégé votre ordinateur » : cliquez sur **Informations complémentaires**, puis **Exécuter quand même**.

## Utilisation

1. **Au premier lancement**, l'appli demande l'adresse du NAS : son nom (`NAS`, `diskstation`…) ou son adresse IP (`192.168.1.10`). On peut aussi coller directement le chemin d'un dossier partagé, comme `\\NAS\Photos`. Si le NAS demande un mot de passe, cliquez sur « Se connecter… » et cochez « Mémoriser mes informations » dans la fenêtre de Windows.
2. **Ajoutez** ce que vous voulez envoyer : glissez des fichiers ou dossiers dans la fenêtre, ou utilisez les boutons.
3. **Choisissez la destination** : cliquez sur un partage, double-cliquez sur un dossier pour y entrer, ou créez-en un avec « Nouveau dossier ». Le cadre « Les fichiers iront dans » montre où ils arriveront.
4. Cliquez sur **Envoyer**.
5. À la fin, lisez le **résumé**. En cas de problème, corrigez-le (NAS allumé, fichier fermé…) puis cliquez sur « Réessayer ce qui manque ».

« Changer de NAS » et « Autre dossier… » se trouvent sous la liste des dossiers.

### Préparer l'appli pour quelqu'un d'autre (facultatif)

Pour qu'une personne n'ait rien à configurer, posez un fichier `config.json` à côté de `EnvoiNAS.exe` (ou à côté de `Installer.cmd` avant l'installation par le zip). Un modèle, `config.exemple.json`, est fourni :

```jsonc
{
  "Serveur": "192.168.1.10",       // nom ou adresse IP du NAS
  "NomDuNas": "NAS de la famille", // nom affiché dans l'appli
  // Facultatif : liste imposée de destinations (sinon, les partages du NAS sont listés)
  "Destinations": [ { "Nom": "Photos", "Chemin": "\\\\192.168.1.10\\Photos" } ]
}
```

### Où sont les fichiers de l'appli ?

| Quoi | Où |
|---|---|
| Programme | `%LOCALAPPDATA%\Programs\EnvoiNAS` |
| Réglages (adresse du NAS, dernier dossier) | `%LOCALAPPDATA%\EnvoiNAS\souvenirs.json` |
| Journaux d'envoi | `%LOCALAPPDATA%\EnvoiNAS\Journaux` |
| Mots de passe du NAS | gérés par Windows (Gestionnaire d'identification), jamais par l'appli |

## Fonctionnement technique

```
Choix des fichiers et de la destination
        │
        ▼
Analyse (Planner) : chaque fichier est comparé au NAS → nouveau / identique / conflit
        │
        ▼
Contrôles : NAS joignable, écriture possible, place libre ; question si conflits
        │
        ▼
Copie (CopyEngine) : robocopy /MT:16 pour les fichiers ≤ 64 Mo,
                     robocopy un par un (avec %) pour les plus gros,
                     conflits « garder les deux » copiés sous un nouveau nom
        │
        ▼
Vérification fichier par fichier, nettoyage des copies inachevées, résumé et journal
```

- Options de `robocopy` utilisées : `/XC /XN /XO /FFT /R:2 /W:3 /XJD /DCOPY:T /COPY:DAT /XF Thumbs.db desktop.ini .DS_Store ~$*`, plus `/MT:16 /MAX:…` ou `/MIN:…`. Jamais `/MIR`, `/PURGE` ni `/MOV`.
- `robocopy` écrit son journal en Unicode (`/UNILOG`) et l'appli le lit au fil de l'eau. Elle n'y lit que des nombres (tailles, pourcentages, codes d'erreur Windows) et des chemins : elle fonctionne donc quelle que soit la langue de Windows.
- Le mode reprise `/Z` n'est pas utilisé : mesuré environ 30 fois plus lent. La reprise se fait en relançant l'envoi, qui saute ce qui est déjà arrivé.
- Une trace de l'envoi en cours (`envoi-en-cours.json`) permet de retirer, au lancement suivant, une copie restée inachevée après un arrêt brutal.

### Organisation du code

```
src/EnvoiNAS.Core      moteur, sans interface
  Planner.cs           comparaison source / NAS (nouveau, identique, conflit)
  CopyEngine.cs        déroulement de l'envoi, progression, vérification, nettoyage
  RobocopyRunner.cs    lancement de robocopy et lecture de son journal
  Nas.cs               partages, lecteurs réseau, connexion Windows, place libre
  ErrorMessages.cs     codes d'erreur Windows → phrases claires
  AppFiles.cs          journaux, trace d'envoi interrompu
  Settings.cs          config.json et réglages de l'utilisateur
src/EnvoiNAS           interface WPF (MainWindow, Dialogs)
tests/EnvoiNAS.Tests   tests du moteur
installeur/            script Inno Setup
publish/Installation/  installation par zip (Installer.cmd, installer.ps1)
outils/                création de l'icône, captures d'écran
```

## Compiler le projet

Prérequis : [SDK .NET 10](https://dotnet.microsoft.com/download), et pour l'installeur [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`).

```powershell
# Lancer l'appli en développement
dotnet run --project src/EnvoiNAS

# Tests du moteur (dossier de travail, puis destination ; un chemin \\serveur\partage teste le vrai réseau)
dotnet run --project tests/EnvoiNAS.Tests -c Release -- C:\Temp\EnvoiNAS-tests \\MonNAS\Partage\tests

# Exe autonome (un seul fichier, .NET inclus) → publish/app/EnvoiNAS.exe
dotnet publish src/EnvoiNAS -c Release -o publish/app

# Installeur → publish/Installer-EnvoiNAS.exe
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installeur\EnvoiNAS.iss

# Zip d'installation
Copy-Item publish/app/EnvoiNAS.exe publish/Installation/
Compress-Archive publish/Installation/* publish/EnvoiNAS-installation.zip -Force
```

Les tests vident leur dossier de travail au début : donnez-leur un dossier dédié.

## Contribuer

Les contributions sont les bienvenues : signalement de bug, idée, traduction, correction. Ouvrez une *issue* ou une *pull request* ; voir [CONTRIBUTING.md](CONTRIBUTING.md).

## Licence

[MIT](LICENSE) : vous pouvez utiliser, copier, modifier et redistribuer ce logiciel, y compris dans un cadre commercial, à condition de garder la mention de licence. Les composants tiers sont listés dans [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
