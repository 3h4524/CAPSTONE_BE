param(
    [string]$Project = 'apcs-prod',
    [string]$Zone = 'asia-southeast1-b',
    [string]$Instance = 'vm-apcs-db',
    [ValidateRange(1024, 65535)][int]$LocalPort = 15432
)

$ErrorActionPreference = 'Stop'
$gcloudName = if ($IsWindows -or $env:OS -eq 'Windows_NT') { 'gcloud.cmd' } else { 'gcloud' }
$gcloud = (Get-Command $gcloudName -ErrorAction Stop).Source

$client = [System.Net.Sockets.TcpClient]::new()
try {
    $listening = $client.ConnectAsync('127.0.0.1', $LocalPort).Wait(300) -and $client.Connected
} catch {
    $listening = $false
} finally {
    $client.Dispose()
}
if ($listening) {
    Write-Host "localhost:$LocalPort is already listening; reusing it."
    return
}

Write-Host "Dev database on localhost:$LocalPort through IAP. Keep this window open; Ctrl+C closes the tunnel."
& $gcloud compute start-iap-tunnel $Instance 5432 `
    "--project=$Project" "--zone=$Zone" "--local-host-port=127.0.0.1:$LocalPort"
if ($LASTEXITCODE -ne 0) {
    throw "The tunnel exited with code $LASTEXITCODE. Run 'gcloud auth login' and check that your account has IAP tunnel access to $Instance."
}
