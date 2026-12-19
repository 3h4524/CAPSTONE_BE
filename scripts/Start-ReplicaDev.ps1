param(
    [string]$Project = 'apcs-prod',
    [string]$Zone = 'asia-southeast1-b',
    [ValidateRange(10, 600)][int]$TunnelTimeoutSeconds = 180
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$gcloud = (Get-Command gcloud.cmd -ErrorAction Stop).Source
$settings = @{}
foreach ($line in Get-Content -LiteralPath (Join-Path $repoRoot '.env')) {
    if ($line -match '^\s*(ConnectionStrings__\w+)=(.*)$') {
        $settings[$Matches[1]] = $Matches[2].Trim().Trim('"').Trim("'")
    }
}
$primary = $settings['ConnectionStrings__DefaultConnection']
if (!$primary) { throw 'DefaultConnection is missing from .env.' }
$primaryHost = [regex]::Match($primary, '(?i)(?:^|;)\s*Host=([^;]+)').Groups[1].Value
$primaryPort = [regex]::Match($primary, '(?i)(?:^|;)\s*Port=([^;]+)').Groups[1].Value
if (!$primaryPort) { $primaryPort = '5432' }
if (!$primaryHost -or $primaryHost.Contains(',')) { throw 'The dev primary must specify a single host.' }

function Test-LocalPort([int]$Port) {
    $client = [System.Net.Sockets.TcpClient]::new()
    try {
        $pending = $client.ConnectAsync('127.0.0.1', $Port)
        return $pending.Wait(300) -and $client.Connected
    } catch { return $false } finally { $client.Dispose() }
}

$tunnels = @()
$previous = @{}
try {
    foreach ($replica in @(
        @{ Name = 'vm-apcs-db-replica-1'; Port = 15443 },
        @{ Name = 'vm-apcs-db-replica-2'; Port = 15444 }
    )) {
        if (Test-LocalPort $replica.Port) { continue }
        $logBase = Join-Path ([System.IO.Path]::GetTempPath()) ('apcs-tunnel-' + [guid]::NewGuid())
        $process = Start-Process -FilePath $gcloud -ArgumentList @(
            'compute', 'start-iap-tunnel', $replica.Name, '5432',
            "--project=$Project", "--zone=$Zone",
            "--local-host-port=127.0.0.1:$($replica.Port)", '--quiet'
        ) -WindowStyle Hidden -PassThru -RedirectStandardOutput "$logBase.out" -RedirectStandardError "$logBase.err"
        $tunnels += $process
        Write-Host "Opening $($replica.Name) on localhost:$($replica.Port). Tunnel log: $logBase.err"
    }
    $deadline = [DateTime]::UtcNow.AddSeconds($TunnelTimeoutSeconds)
    while (!(Test-LocalPort 15443) -or !(Test-LocalPort 15444)) {
        if ([DateTime]::UtcNow -gt $deadline) { throw 'Replica tunnels did not open. Check the tunnel logs and gcloud authentication.' }
        foreach ($process in $tunnels) {
            if ($process.HasExited) { throw 'A tunnel process exited. Check the tunnel log.' }
        }
        Start-Sleep -Milliseconds 500
    }
    $hosts = "127.0.0.1:15443,127.0.0.1:15444,$($primaryHost):$primaryPort"
    $replicationKey = 'Replication__UseReadReplicas'
    $previous[$replicationKey] = [Environment]::GetEnvironmentVariable($replicationKey, 'Process')
    [Environment]::SetEnvironmentVariable($replicationKey, 'true', 'Process')
    $primaryKey = 'ConnectionStrings__DefaultConnection'
    $previous[$primaryKey] = [Environment]::GetEnvironmentVariable($primaryKey, 'Process')
    $writerConnection = [regex]::Replace($primary, '(?i)(^|;)\s*Host=[^;]*', "`$1Host=$hosts")
    [Environment]::SetEnvironmentVariable($primaryKey, $writerConnection, 'Process')
    foreach ($key in @('ConnectionStrings__ReadReplicaUser', 'ConnectionStrings__ReadReplicaAnalytics')) {
        $previous[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
        $connection = $settings[$key]
        if (!$connection) { $connection = $primary }
        $connection = [regex]::Replace($connection, '(?i)(^|;)\s*Host=[^;]*', "`$1Host=$hosts")
        [Environment]::SetEnvironmentVariable($key, $connection, 'Process')
    }
    Write-Host 'Replica tunnels ready. Starting BE; close with Ctrl+C. The .env file is unchanged.'
    Push-Location $repoRoot
    try {
        # C# Dev Kit can inject a .NET 10 ProjectData task into this repository's .NET 8 build.
        # Disable that IDE cache task for this CLI run; a command-line property overrides inherited settings.
        & dotnet run --project API/API.csproj --launch-profile http --property:EnableProjectDataOnBuild=false
        if ($LASTEXITCODE -ne 0) { throw "BE exited with code $LASTEXITCODE." }
    } finally { Pop-Location }
} finally {
    foreach ($key in $previous.Keys) {
        [Environment]::SetEnvironmentVariable($key, $previous[$key], 'Process')
    }
    foreach ($process in $tunnels) {
        if (!$process.HasExited) {
            & taskkill.exe /PID $process.Id /T /F 2>&1 | Out-Null
        }
    }
}
