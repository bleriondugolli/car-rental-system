[CmdletBinding()]
param(
    [string]$InstanceName = 'MSSQLSERVER',
    [int]$TcpPort = 1433
)

$ErrorActionPreference = 'Stop'

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from PowerShell opened with Run as administrator.'
}

$instanceNamesKey = 'HKLM:\SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL'
$instanceNames = Get-ItemProperty -Path $instanceNamesKey
$instanceProperty = $instanceNames.PSObject.Properties |
    Where-Object { $_.Name -eq $InstanceName } |
    Select-Object -First 1
if ($null -eq $instanceProperty) {
    throw "SQL Server instance '$InstanceName' was not found. Installed instances: $((($instanceNames.PSObject.Properties | Where-Object Name -notmatch '^PS') | ForEach-Object Name) -join ', ')"
}

$instanceId = [string]$instanceProperty.Value
$serviceName = if ($InstanceName -eq 'MSSQLSERVER') { 'MSSQLSERVER' } else { "MSSQL`$$InstanceName" }
$tcpKey = "HKLM:\SOFTWARE\Microsoft\Microsoft SQL Server\$instanceId\MSSQLServer\SuperSocketNetLib\Tcp"
$ipAllKey = Join-Path $tcpKey 'IPAll'
if (-not (Test-Path $tcpKey) -or -not (Test-Path $ipAllKey)) {
    throw "TCP/IP settings were not found for instance '$InstanceName' ($instanceId)."
}

$service = Get-Service -Name $serviceName -ErrorAction Stop
$tcpSettings = Get-ItemProperty -Path $tcpKey
$ipAllSettings = Get-ItemProperty -Path $ipAllKey
$needsRestart = ([int]$tcpSettings.Enabled -ne 1) -or
    ([int]$tcpSettings.ListenOnAllIPs -ne 1) -or
    ([string]$ipAllSettings.TcpPort -ne [string]$TcpPort) -or
    (-not [string]::IsNullOrEmpty([string]$ipAllSettings.TcpDynamicPorts))

Set-ItemProperty -Path $tcpKey -Name Enabled -Value 1
Set-ItemProperty -Path $tcpKey -Name ListenOnAllIPs -Value 1
Set-ItemProperty -Path $ipAllKey -Name TcpPort -Value ([string]$TcpPort)
Set-ItemProperty -Path $ipAllKey -Name TcpDynamicPorts -Value ''

if ($needsRestart -or $service.Status -ne 'Running') {
    Restart-Service -Name $serviceName -Force
    (Get-Service -Name $serviceName).WaitForStatus('Running', [TimeSpan]::FromSeconds(90))
}

$sqlcmd = Get-Command sqlcmd -ErrorAction SilentlyContinue
if ($null -eq $sqlcmd) {
    throw 'TCP/IP is enabled, but sqlcmd is not installed. Install SQL Server command-line utilities, then run this script again to create and verify the database.'
}

$schemaFile = Join-Path $PSScriptRoot 'database-sqlserver.sql'
if (-not (Test-Path $schemaFile)) {
    throw "Schema file not found: $schemaFile"
}

Write-Host "Initializing rent_a_car on localhost,$TcpPort using Windows Authentication..."
& $sqlcmd.Source -S "localhost,$TcpPort" -E -C -b -i $schemaFile
if ($LASTEXITCODE -ne 0) {
    throw "SQL Server rejected the schema setup (sqlcmd exit code $LASTEXITCODE). The Windows account running this script needs permission to create the database."
}

& $sqlcmd.Source -S "localhost,$TcpPort" -E -C -b -d rent_a_car -Q "SET NOCOUNT ON; SELECT DB_NAME() AS database_name; SELECT name AS table_name FROM sys.tables ORDER BY name;"
if ($LASTEXITCODE -ne 0) {
    throw "The database was initialized, but the verification query failed (sqlcmd exit code $LASTEXITCODE)."
}

Write-Host 'SQL Server TCP/IP and the rent_a_car schema are ready.'
