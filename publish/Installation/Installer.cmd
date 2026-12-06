@echo off
rem Installe ® Envoyer vers le NAS ¯ pour l'utilisateur actuel (pas besoin d'ˆtre administrateur).
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0installer.ps1"
pause
