param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$ReplicaName,

    [switch]$Confirm,

    [ValidateRange(5, 300)]
    [int]$WaitSeconds = 60
)

$ErrorActionPreference = 'Stop'

if (!$Confirm) {
    throw 'Promotion is destructive. Fence or stop the old primary first, then rerun with -Confirm.'
}

$connectionString = $env:APCS_PROMOTION_CONNECTION_STRING
if ([string]::IsNullOrWhiteSpace($connectionString)) {
    throw 'Set APCS_PROMOTION_CONNECTION_STRING to a direct standby connection before running this script.'
}

$psql = Get-Command psql.exe -ErrorAction SilentlyContinue
if (!$psql) { $psql = Get-Command psql -ErrorAction SilentlyContinue }
if (!$psql) { throw 'psql was not found. Install the PostgreSQL client and retry.' }
$psqlPath = $psql.Source

function Invoke-PostgresQuery([string]$Sql) {
    $arguments = @(
        '--no-psqlrc',
        '--no-password',
        '--dbname', $connectionString,
        '--tuples-only',
        '--no-align',
        '--field-separator', "`t",
        '--quiet',
        '--command', $Sql
    )
    $output = & $psqlPath @arguments 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "psql failed while promoting $ReplicaName. $($output -join ' ')"
    }
    return ($output | Out-String).Trim()
}

function Get-RecoveryState {
    $row = Invoke-PostgresQuery "SELECT pg_is_in_recovery()::text || E'\t' || coalesce(pg_last_wal_replay_lsn()::text, '');"
    $fields = $row -split "`t", 2
    [pscustomobject]@{
        InRecovery = $fields[0].Trim() -eq 't'
        ReplayLsn = if ($fields.Count -gt 1) { $fields[1].Trim() } else { '' }
    }
}

$before = Get-RecoveryState
if (!$before.InRecovery) {
    throw "$ReplicaName is already read-write; refusing to run pg_promote against a primary."
}

$result = Invoke-PostgresQuery 'SELECT pg_promote(wait => false)::text;'
if ($result.Trim() -ne 't') {
    throw "PostgreSQL did not accept promotion for $ReplicaName. Result: $result"
}

$deadline = [DateTime]::UtcNow.AddSeconds($WaitSeconds)
do {
    Start-Sleep -Seconds 2
    $state = Get-RecoveryState
    if (!$state.InRecovery) {
        Write-Host "$ReplicaName is promoted and accepts read-write sessions."
        Write-Host 'Update/fence the old primary according to the deployment procedure, then restart clients if they hold old pools.'
        exit 0
    }
} while ([DateTime]::UtcNow -lt $deadline)

throw "$ReplicaName did not leave recovery within $WaitSeconds seconds. Check PostgreSQL logs before retrying."
