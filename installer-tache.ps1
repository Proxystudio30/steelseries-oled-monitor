<#
    installer-tache.ps1
    Cree une tache planifiee qui lance OledMonitor a l'ouverture de session,
    en privileges eleves. C'est ce qui rend les temperatures CPU et les regimes
    de ventilateurs lisibles, sans invite UAC au quotidien.
    A lancer UNE fois, en administrateur.
#>
param(
    # Par defaut, l'executable publie a cote de ce script.
    [string]$Exe = (Join-Path $PSScriptRoot 'publish\OledMonitor.exe'),
    [string]$NomTache = "OledMonitor"
)

$ErrorActionPreference = 'Stop'

$estAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $estAdmin) {
    Write-Host "Ce script doit etre lance en administrateur." -ForegroundColor Red
    exit 1
}
if (-not (Test-Path $Exe)) {
    Write-Host "Executable introuvable : $Exe" -ForegroundColor Red
    exit 1
}

# Une instance non elevee tourne peut-etre deja : on la remplace.
Get-Process OledMonitor -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

if (Get-ScheduledTask -TaskName $NomTache -ErrorAction SilentlyContinue) {
    Unregister-ScheduledTask -TaskName $NomTache -Confirm:$false
    Write-Host "Ancienne tache supprimee."
}

$action    = New-ScheduledTaskAction -Execute $Exe
$declencheur = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
$principal = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Highest
$reglages  = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
                -ExecutionTimeLimit ([TimeSpan]::Zero) -StartWhenAvailable `
                -MultipleInstances IgnoreNew -DontStopOnIdleEnd

Register-ScheduledTask -TaskName $NomTache -Action $action -Trigger $declencheur `
    -Principal $principal -Settings $reglages `
    -Description "Affiche les temperatures sur l'ecran OLED du clavier Apex Pro." | Out-Null

Write-Host "Tache '$NomTache' creee : lancement a l'ouverture de session, en privileges eleves." -ForegroundColor Green

Start-ScheduledTask -TaskName $NomTache
Start-Sleep -Seconds 3
$p = Get-Process OledMonitor -ErrorAction SilentlyContinue
if ($p) {
    Write-Host "OledMonitor tourne (PID $($p.Id)), cette fois en administrateur." -ForegroundColor Green
    Write-Host "Les capteurs complets sont listes dans : $(Split-Path $Exe)\capteurs.txt"
} else {
    Write-Host "La tache est creee mais le processus n'a pas demarre. Voir le journal." -ForegroundColor Yellow
}
