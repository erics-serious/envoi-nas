# Composants tiers

Le code de ce dépôt est sous licence [MIT](LICENSE). Les éléments suivants viennent d'ailleurs :

| Composant | Rôle | Licence | Redistribué ? |
|---|---|---|---|
| [.NET](https://github.com/dotnet/runtime) et [WPF](https://github.com/dotnet/wpf) | environnement d'exécution, inclus dans l'exe autonome | MIT (© .NET Foundation et contributeurs) | oui, dans `EnvoiNAS.exe` |
| `robocopy.exe` | outil de copie | fait partie de Windows | non : l'appli utilise celui de Windows |
| Polices Segoe UI, Segoe Fluent Icons / Segoe MDL2 Assets | texte et icônes de l'interface | fournies avec Windows | non : lues sur le système |
| [Inno Setup](https://jrsoftware.org/isinfo.php) | fabrication de l'installeur | [licence Inno Setup](https://jrsoftware.org/files/is/license.txt) : utilisation libre, y compris commerciale ; les installeurs produits peuvent être distribués librement | seulement le petit programme d'installation intégré à `Installer-EnvoiNAS.exe` |

Aucune bibliothèque NuGet externe n'est utilisée. L'icône de l'appli est dessinée par `outils/creer-icone.ps1` (même licence que le projet).
