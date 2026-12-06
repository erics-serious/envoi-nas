# Installe (ou met à jour) « Envoyer vers le NAS » pour l'utilisateur actuel.
# Copie l'appli dans %LOCALAPPDATA%\Programs\EnvoiNAS et crée trois raccourcis :
# Bureau, menu Démarrer, et clic droit > Envoyer vers.
param([switch]$Desinstaller)
$ErrorActionPreference = 'Stop'
$dest = Join-Path $env:LOCALAPPDATA 'Programs\EnvoiNAS'
$nom = 'Envoyer vers le NAS'
$raccourcis = @(
    (Join-Path ([Environment]::GetFolderPath('Desktop')) "$nom.lnk"),
    (Join-Path ([Environment]::GetFolderPath('Programs')) "$nom.lnk"),
    (Join-Path ([Environment]::GetFolderPath('SendTo')) "$nom.lnk")
)
Get-Process EnvoiNAS -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep -Seconds 1

if ($Desinstaller) {
    foreach ($r in $raccourcis) { Remove-Item $r -ErrorAction SilentlyContinue }
    Remove-Item $dest -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host "L'appli est désinstallée (les journaux d'envoi restent dans $env:LOCALAPPDATA\EnvoiNAS)."
    return
}

New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'EnvoiNAS.exe') $dest -Force
Copy-Item (Join-Path $PSScriptRoot 'config.exemple.json') $dest -Force
Copy-Item (Join-Path $PSScriptRoot 'LICENSE.txt') $dest -Force
# Préréglage facultatif : un config.json posé à côté de ce script est copié aussi.
if (Test-Path (Join-Path $PSScriptRoot 'config.json')) { Copy-Item (Join-Path $PSScriptRoot 'config.json') $dest -Force }
Get-ChildItem $dest | Unblock-File
$exe = Join-Path $dest 'EnvoiNAS.exe'
$sh = New-Object -ComObject WScript.Shell
foreach ($r in $raccourcis) {
    $l = $sh.CreateShortcut($r)
    $l.TargetPath = $exe
    $l.WorkingDirectory = $dest
    $l.IconLocation = "$exe,0"
    $l.Description = 'Copier des photos et des fichiers sur un NAS'
    $l.Save()
}
Write-Host ""
Write-Host "C'est installé !" -ForegroundColor Green
Write-Host "  - Icône « $nom » sur le Bureau et dans le menu Démarrer"
Write-Host "  - Clic droit sur des fichiers > Envoyer vers > $nom"
Start-Process $exe
