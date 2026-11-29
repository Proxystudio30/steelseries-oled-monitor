# Ecoute passive de l'interface HID du GameDAC : on n'ecrit rien, on lit.
# Sert a etablir si la molette et le bouton emettent des rapports exploitables.
param([int]$Secondes = 25)

$dll = Join-Path $PSScriptRoot 'publish\HidSharp.dll'
if (-not (Test-Path $dll)) {
    "HidSharp.dll introuvable. Lancer d'abord : dotnet publish -c Release -o publish"
    exit 1
}
Add-Type -Path $dll

$dev = [HidSharp.DeviceList]::Local.GetHidDevices(0x1038, 0x1282) | Select-Object -First 1
if (-not $dev) { 'GameDAC introuvable'; exit 1 }

$flux = $dev.Open()
$flux.ReadTimeout = 1000
$tampon = New-Object byte[] $dev.GetMaxInputReportLength()
$fin = (Get-Date).AddSeconds($Secondes)
$n = 0
"Ecoute pendant $Secondes s. Tourne la molette et appuie sur le bouton."
while ((Get-Date) -lt $fin) {
    try {
        $lus = $flux.Read($tampon, 0, $tampon.Length)
        if ($lus -gt 0) {
            $n++
            $hex = ($tampon[0..([Math]::Min($lus,16)-1)] | ForEach-Object { '{0:X2}' -f $_ }) -join ' '
            "{0:HH:mm:ss.fff}  {1} octets : {2}" -f (Get-Date), $lus, $hex
        }
    } catch { }
}
$flux.Close()
"TERMINE : $n rapports recus"
