# Contribuer

Merci de votre intérêt ! Toute aide est la bienvenue : signaler un bug, proposer une idée, améliorer un texte, traduire, corriger du code.

## Signaler un problème

Ouvrez une [issue](../../issues) en indiquant :
- la version de Windows et de l'appli ;
- le type de NAS ou de partage (Synology, partage Windows, Samba…) ;
- ce que vous avez fait, ce qui s'est passé, et ce que vous attendiez ;
- si possible, le journal de l'envoi (lien « Voir les anciens journaux d'envoi » dans l'appli). **Relisez-le avant de le joindre** : il contient des noms de fichiers et de dossiers.

## Proposer une modification

1. Faites un *fork* du dépôt et créez une branche (`git checkout -b ma-modification`).
2. Faites vos changements, puis vérifiez :
   - que le projet compile : `dotnet build` ;
   - que les tests passent : `dotnet run --project tests/EnvoiNAS.Tests -c Release -- <dossier de test> [\\serveur\partage\dossier-de-test]`.
3. Ouvrez une *pull request* en expliquant ce qui change et pourquoi.

## Règles du projet

- **Sécurité des données avant tout.** Aucune modification ne doit pouvoir effacer ou remplacer un fichier déjà présent sur la destination. Pas de `/MIR`, `/PURGE`, `/MOV`, `/MOVE`, ni de suppression de fichiers que l'envoi n'a pas créés lui-même.
- **Simplicité.** L'appli s'adresse à des personnes peu à l'aise avec l'informatique : textes courts et clairs, pas de jargon, une seule action évidente par écran.
- **Rien de personnel dans le code** : pas d'adresse IP, de nom de machine, de compte ni de mot de passe. Les exemples utilisent `192.168.1.10` ou `\\NAS\Photos`.
- Code et commentaires en français, comme le reste du projet.

En contribuant, vous acceptez que votre contribution soit publiée sous la [licence MIT](LICENSE) du projet.
