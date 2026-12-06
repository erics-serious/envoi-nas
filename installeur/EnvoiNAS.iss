; Installeur « Envoyer vers le NAS » (Inno Setup 6).
; Installation pour l'utilisateur actuel, sans droits administrateur.
; Compiler : ISCC.exe installeur\EnvoiNAS.iss  → publish\Installer-EnvoiNAS.exe

#define AppName "Envoyer vers le NAS"
#define AppVersion "1.0.0"

[Setup]
AppId={{6E4C1B7A-3F2D-4C8E-9A51-2B7D0E9F4A13}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName}
AppPublisher=Contributeurs EnvoiNAS
AppPublisherURL=https://github.com/erics-serious/envoi-nas
AppSupportURL=https://github.com/erics-serious/envoi-nas/issues
DefaultDirName={localappdata}\Programs\EnvoiNAS
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
PrivilegesRequired=lowest
OutputDir=..\publish
OutputBaseFilename=Installer-EnvoiNAS
SetupIconFile=..\src\EnvoiNAS\app.ico
UninstallDisplayIcon={app}\EnvoiNAS.exe
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"

[Files]
Source: "..\publish\app\EnvoiNAS.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\publish\Installation\config.exemple.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\EnvoiNAS.exe"; Comment: "Copier des photos et des fichiers sur un NAS"
Name: "{userprograms}\{#AppName}"; Filename: "{app}\EnvoiNAS.exe"; Comment: "Copier des photos et des fichiers sur un NAS"
Name: "{usersendto}\{#AppName}"; Filename: "{app}\EnvoiNAS.exe"

[Run]
Filename: "{app}\EnvoiNAS.exe"; Description: "Ouvrir {#AppName} maintenant"; Flags: nowait postinstall skipifsilent
