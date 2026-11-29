# Verifie si la molette du GameDAC fait bouger le volume de Windows.
#
# C'est l'hypothese sur laquelle repose la liberation automatique de l'ecran :
# si elle est fausse, seule la liberation manuelle du menu de l'icone fonctionne.
# Ce script ne fait que lire.
param([int]$Secondes = 30)

$dll = Join-Path $PSScriptRoot 'publish\NAudio.Wasapi.dll'
if (-not (Test-Path $dll)) {
    "NAudio.Wasapi.dll introuvable. Lancer d'abord : dotnet publish -c Release -o publish"
    exit 1
}
Add-Type -Path $dll

$enumerateur = New-Object NAudio.CoreAudioApi.MMDeviceEnumerator
$sortie = $enumerateur.GetDefaultAudioEndpoint(
    [NAudio.CoreAudioApi.DataFlow]::Render,
    [NAudio.CoreAudioApi.Role]::Multimedia)

"Peripherique de sortie : $($sortie.FriendlyName)"
"Tourne la molette du GameDAC pendant $Secondes secondes."
('-' * 70)

$precedent = $sortie.AudioEndpointVolume.MasterVolumeLevelScalar
"Volume de depart : $([math]::Round($precedent * 100, 1)) %"

$fin = (Get-Date).AddSeconds($Secondes)
$changements = 0
while ((Get-Date) -lt $fin) {
    Start-Sleep -Milliseconds 150
    $courant = $sortie.AudioEndpointVolume.MasterVolumeLevelScalar
    if ([math]::Abs($courant - $precedent) -gt 0.0005) {
        $changements++
        "{0:HH:mm:ss.fff}  volume : {1} % -> {2} %" -f (Get-Date),
            [math]::Round($precedent * 100, 1), [math]::Round($courant * 100, 1)
        $precedent = $courant
    }
}

('-' * 70)
if ($changements -eq 0) {
    "AUCUN changement. La molette ne pilote pas le volume de Windows :"
    "la liberation automatique de l'ecran ne peut pas fonctionner."
} else {
    "$changements changement(s) detecte(s). La liberation automatique est viable."
}
