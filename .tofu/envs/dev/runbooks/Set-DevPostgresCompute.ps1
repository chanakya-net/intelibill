param(
    [Parameter(Mandatory)]
    [ValidateSet('start', 'stop', 'status')]
    [string] $Action,

    [Parameter(Mandatory)]
    [ValidatePattern(
        '^/subscriptions/[0-9a-f-]+/resourceGroups/[\w.()-]+/providers/Microsoft\.DBforPostgreSQL/flexibleServers/[a-z0-9-]+$'
    )]
    [string] $ServerResourceId
)

$ErrorActionPreference = 'Stop'
$armEndpoint = 'https://management.azure.com'
$identityToken = Invoke-RestMethod -Method Get -Uri "${env:IDENTITY_ENDPOINT}?resource=$armEndpoint/" -Headers @{
    Metadata = 'true'
    'X-IDENTITY-HEADER' = $env:IDENTITY_HEADER
} -TimeoutSec 30

$headers = @{ Authorization = "Bearer $($identityToken.access_token)" }
$serverUrl = "$armEndpoint$ServerResourceId"
$apiVersion = 'api-version=2024-08-01'
$server = Invoke-RestMethod -Method Get -Uri "${serverUrl}?$apiVersion" -Headers $headers -TimeoutSec 30
$state = $server.properties.state

if ($Action -eq 'status') {
    Write-Output "PostgreSQL compute state: $state."
    return
}

$transition = @{
    start = @{ From = 'Stopped'; To = @('Starting', 'Ready') }
    stop = @{ From = 'Ready'; To = @('Stopping', 'Stopped') }
}[$Action]

if ($state -in $transition.To) {
    Write-Output "PostgreSQL compute is already in state $state."
    return
}

if ($state -ne $transition.From) {
    throw "Cannot $Action PostgreSQL compute while the server is in state '$state'."
}

# The Azure control plane completes the transition asynchronously after accepting it.
$null = Invoke-RestMethod -Method Post -Uri "$serverUrl/${Action}?$apiVersion" -Headers $headers -TimeoutSec 30
Write-Output "Azure accepted the PostgreSQL compute $Action request."
