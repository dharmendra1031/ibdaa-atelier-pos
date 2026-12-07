# Build a fresh Windows package using the existing private installation settings.
# Keep the configuration and generated ZIP outside the Git checkout.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Settings,
    [Parameter(Mandatory)][string]$ProductImages,
    [string]$OutputDirectory = 'C:\IBDAA-Releases'
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$settingsPath = (Resolve-Path -LiteralPath $Settings).Path
$imagesPath = (Resolve-Path -LiteralPath $ProductImages).Path
if (!(Test-Path -LiteralPath $settingsPath -PathType Leaf)) { throw 'Existing appsettings.json required.' }
if (!(Test-Path -LiteralPath $imagesPath -PathType Container)) { throw 'Existing ProductImages directory required.' }
$config = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
$names = @($config.ConnectionStrings.PSObject.Properties.Name)
if ($names.Count -ne 1 -or $names[0] -ne 'AtelierDb' -or [string]::IsNullOrWhiteSpace($config.ConnectionStrings.AtelierDb)) {
    throw 'Exactly one configured connection string, AtelierDb, is required.'
}
# Use the framework connection-string parser available in Windows PowerShell and pwsh.
# Explicit accessor methods avoid PowerShell's dictionary-property adapter.
try {
    $connection = [System.Data.Common.DbConnectionStringBuilder]::new()
    $connection.set_ConnectionString([string]$config.ConnectionStrings.AtelierDb)
} catch {
    throw 'Invalid AtelierDb SQL connection string.'
}
function Read-ConnectionValue([string[]]$Aliases) {
    $value = ''
    foreach ($key in $connection.Keys) {
        if ($key -in $Aliases) { $value = [string]$connection.get_Item($key) }
    }
    return $value
}
$server = Read-ConnectionValue @('Server','Data Source','Address','Addr','Network Address')
$database = Read-ConnectionValue @('Database','Initial Catalog')
$user = Read-ConnectionValue @('User ID','UID','User')
$integrated = (Read-ConnectionValue @('Integrated Security','Trusted_Connection')) -in @('true','yes','sspi')
if ([string]::IsNullOrWhiteSpace($server) -or
    [string]::IsNullOrWhiteSpace($database) -or
    $database.Trim() -in @('master','model','msdb','tempdb') -or
    (!$integrated -and [string]::IsNullOrWhiteSpace($user))) {
    throw 'Configure the existing application database and SQL or Windows authentication.'
}
if (!$integrated -and $user.Trim() -eq 'sa') {
    Write-Warning 'Existing sa login retained. A restricted application account is recommended for production.'
}
if ([string]::IsNullOrWhiteSpace($config.FreshAuth.NationalIdKey)) {
    Write-Warning 'National ID entry and country transitions involving Oman are disabled until the original key is restored.'
} elseif ($config.FreshAuth.NationalIdKey -cnotmatch '^[0-9a-fA-F]{64}$') {
    Write-Warning 'National ID writes disabled: configured key is invalid. Restore the original key when available.'
}
if ($config.FreshAuth.PosTerminalCode -notmatch '^[A-Za-z0-9_-]{1,20}$') {
    throw 'The existing POS terminal code is required.'
}
if ($null -ne $config.FreshAuth.PSObject.Properties['Enabled'] -or
    $null -ne $config.FreshAuth.PSObject.Properties['FreshOnly']) {
    throw 'Remove retired mode switches from the private settings before packaging.'
}
if (!(Get-ChildItem -LiteralPath $imagesPath -File -Recurse | Select-Object -First 1)) {
    throw 'ProductImages is empty. Supply the existing original image directory.'
}
$destination = [IO.Path]::GetFullPath($OutputDirectory)
if ($destination.Equals($root,[StringComparison]::OrdinalIgnoreCase) -or
    $destination.StartsWith($root.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)) {
    throw 'Release output must be outside the Git checkout.'
}
$commit = (& git -C $root rev-parse --short HEAD)
if ($LASTEXITCODE -ne 0) { throw 'Cannot identify Git commit.' }
$release = Join-Path $destination ('IBDAA-' + $commit + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8))
$publish = Join-Path $release 'Publish'
New-Item -ItemType Directory -Path $publish -Force | Out-Null
& dotnet publish (Join-Path $root 'src\IbdaaAtelier.Web\IbdaaAtelier.Web.csproj') -c Release -r win-x64 --self-contained true -o $publish
if ($LASTEXITCODE -ne 0) { throw 'Publish failed. No ZIP created.' }
# Preserve existing secrets, set the portable image location, and never modify source settings.
$config.FreshAuth.ImageDirectory = 'ProductImages'
$config | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath (Join-Path $publish 'appsettings.json') -Encoding UTF8
Copy-Item -LiteralPath $imagesPath -Destination (Join-Path $publish 'ProductImages') -Recurse
foreach ($relative in @('IbdaaAtelier.Web.exe','appsettings.json','Reports\InvoiceA4.rdlc','Reports\Invoice80mm.rdlc','Reports\DataSets\InvoiceDataSet.xsd','wwwroot\css\site.css')) {
    if (!(Test-Path -LiteralPath (Join-Path $publish $relative) -PathType Leaf)) {
        throw "Missing publish file: $relative"
    }
}
$settingsFiles = @(Get-ChildItem -LiteralPath $publish -Filter 'appsettings*.json' -File)
if ($settingsFiles.Count -ne 1 -or $settingsFiles[0].Name -ne 'appsettings.json') { throw 'Unexpected extra configuration files.' }
$zip = Join-Path $release 'IBDAA.zip'
# ZipFile includes hidden files, unlike Compress-Archive.
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($publish,$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
Write-Host "Package: $zip"
Write-Host 'Contains private settings. Transfer and store securely; do not upload to GitHub.'
Write-Host 'Packaging checks passed. Actual database login and billing must still be verified on the target environment.'
) {
    Write-Warning 'National ID writes disabled: configured key is invalid. Restore the original key when available.'
}
if ($config.FreshAuth.PosTerminalCode -notmatch '^[A-Za-z0-9_-]{1,20}$') {
    throw 'The existing POS terminal code is required.'
}
if ($null -ne $config.FreshAuth.PSObject.Properties['Enabled'] -or
    $null -ne $config.FreshAuth.PSObject.Properties['FreshOnly']) {
    throw 'Remove retired mode switches from the private settings before packaging.'
}
if (!(Get-ChildItem -LiteralPath $imagesPath -File -Recurse | Select-Object -First 1)) {
    throw 'ProductImages is empty. Supply the existing original image directory.'
}
$destination = [IO.Path]::GetFullPath($OutputDirectory)
if ($destination.Equals($root,[StringComparison]::OrdinalIgnoreCase) -or
    $destination.StartsWith($root.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)) {
    throw 'Release output must be outside the Git checkout.'
}
$commit = (& git -C $root rev-parse --short HEAD)
if ($LASTEXITCODE -ne 0) { throw 'Cannot identify Git commit.' }
$release = Join-Path $destination ('IBDAA-' + $commit + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8))
$publish = Join-Path $release 'Publish'
New-Item -ItemType Directory -Path $publish -Force | Out-Null
& dotnet publish (Join-Path $root 'src\IbdaaAtelier.Web\IbdaaAtelier.Web.csproj') -c Release -r win-x64 --self-contained true -o $publish
if ($LASTEXITCODE -ne 0) { throw 'Publish failed. No ZIP created.' }
# Preserve existing secrets, set the portable image location, and never modify source settings.
$config.FreshAuth.ImageDirectory = 'ProductImages'
$config | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath (Join-Path $publish 'appsettings.json') -Encoding UTF8
Copy-Item -LiteralPath $imagesPath -Destination (Join-Path $publish 'ProductImages') -Recurse
foreach ($relative in @('IbdaaAtelier.Web.exe','appsettings.json','Reports\InvoiceA4.rdlc','Reports\Invoice80mm.rdlc','Reports\DataSets\InvoiceDataSet.xsd','wwwroot\css\site.css')) {
    if (!(Test-Path -LiteralPath (Join-Path $publish $relative) -PathType Leaf)) {
        throw "Missing publish file: $relative"
    }
}
$settingsFiles = @(Get-ChildItem -LiteralPath $publish -Filter 'appsettings*.json' -File)
if ($settingsFiles.Count -ne 1 -or $settingsFiles[0].Name -ne 'appsettings.json') { throw 'Unexpected extra configuration files.' }
$zip = Join-Path $release 'IBDAA.zip'
# ZipFile includes hidden files, unlike Compress-Archive.
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($publish,$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
Write-Host "Package: $zip"
Write-Host 'Contains private settings. Transfer and store securely; do not upload to GitHub.'
Write-Host 'Packaging checks passed. Actual database login and billing must still be verified on the target environment.'
