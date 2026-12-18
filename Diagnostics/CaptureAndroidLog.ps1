param([string]$AdbPath = "")
$ErrorActionPreference = "Stop"
if (-not $AdbPath) {
    $cmd = Get-Command adb.exe -ErrorAction SilentlyContinue
    if ($cmd) { $AdbPath = $cmd.Source }
}
if (-not $AdbPath) {
    $AdbPath = "C:\Program Files\Unity\Hub\Editor\6000.6.10f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe"
}
if (-not (Test-Path -LiteralPath $AdbPath)) {
    throw "adb.exe not found. Pass -AdbPath with the full path to adb.exe."
}
& $AdbPath devices
$destination = Join-Path (Get-Location) ("Unlimited_AndroidLog_" + (Get-Date -Format "yyyyMMdd_HHmmss") + ".txt")
# Dump retained Unity messages; do not clear the device log buffer.
& $AdbPath logcat -d -v threadtime -s Unity '*:S' 2>&1 | Out-File -FilePath $destination -Encoding utf8
if ($LASTEXITCODE -ne 0) { throw "ADB logcat failed. Check USB debugging authorization and connected devices." }
Write-Host "Saved: $destination"
