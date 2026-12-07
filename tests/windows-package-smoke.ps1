# Packaging regression only: disposable local fixtures, no production SQL or credentials.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$work = Join-Path ([IO.Path]::GetTempPath()) ('ibdaa-package-test-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$process = $null
try {
    $settings = Join-Path $work 'appsettings.json'
    $images = Join-Path $work 'originals'
    $output = Join-Path $work 'releases'
    New-Item -ItemType Directory -Path $images | Out-Null
    Set-Content -LiteralPath (Join-Path $images 'fixture.txt') -Value 'Packaging fixture only'
    $config = Get-Content -LiteralPath (Join-Path $root 'src\IbdaaAtelier.Web\appsettings.json') -Raw | ConvertFrom-Json
    $config | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath $settings
    $rejected = $false
    try {
        & (Join-Path $root 'scripts\publish-windows.ps1') -Settings $settings -ProductImages $images -OutputDirectory $output
    } catch {
        if ($_.Exception.Message -notmatch 'POS terminal code') { throw }
        $rejected = $true
    }
    if (!$rejected -or (Test-Path $output)) { throw 'Incomplete configuration produced a release.' }

    # Startup-only fixture deliberately points at a closed loopback SQL port.
    # Real SQL login and transactions are covered by the separate SQL integration suite.
    $config.ConnectionStrings.AtelierDb = 'Server=127.0.0.1,1;Database=IbdaaAtelier_StartupFixture;User ID=sa;Encrypt=True;TrustServerCertificate=True;Connect Timeout=1;'
    $config.FreshAuth.NationalIdKey = 'invalid-key-fixture'
    $config.FreshAuth.PosTerminalCode = 'FIXTURE-POS'
    $config | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath $settings
    & (Join-Path $root 'scripts\publish-windows.ps1') -Settings $settings -ProductImages $images -OutputDirectory $output
    $archives = @(Get-ChildItem -LiteralPath $output -Filter 'IBDAA.zip' -File -Recurse)
    if ($archives.Count -ne 1) { throw 'Expected exactly one ZIP.' }
    $extract = Join-Path $work 'Extracted application'
    Expand-Archive -LiteralPath $archives[0].FullName -DestinationPath $extract
    $actual = Get-Content -LiteralPath (Join-Path $extract 'appsettings.json') -Raw | ConvertFrom-Json
    if ($actual.ConnectionStrings.AtelierDb -ne $config.ConnectionStrings.AtelierDb -or
        $actual.FreshAuth.NationalIdKey -cne $config.FreshAuth.NationalIdKey -or
        $actual.FreshAuth.PosTerminalCode -ne $config.FreshAuth.PosTerminalCode -or
        $actual.FreshAuth.ImageDirectory -ne 'ProductImages') {
        throw 'Private settings were not preserved.'
    }
    if ((Get-FileHash (Join-Path $images 'fixture.txt')).Hash -ne
        (Get-FileHash (Join-Path $extract 'ProductImages\fixture.txt')).Hash) {
        throw 'Image directory content changed.'
    }
    foreach ($file in @('IbdaaAtelier.Web.exe','coreclr.dll','Reports\Invoice80mm.rdlc','Reports\InvoiceA4.rdlc','Reports\DataSets\InvoiceDataSet.xsd','wwwroot\css\site.css')) {
        if (!(Test-Path -LiteralPath (Join-Path $extract $file) -PathType Leaf)) { throw "Missing extracted file: $file" }
    }
    $env:ASPNETCORE_ENVIRONMENT = 'Production'
    $env:DOTNET_ENVIRONMENT = 'Production'
    for ($attempt=1; $attempt -le 2; $attempt++) {
        $log = Join-Path $work "startup-$attempt.log"
        $err = Join-Path $work "startup-$attempt.err"
        $process = Start-Process -FilePath (Join-Path $extract 'IbdaaAtelier.Web.exe') -ArgumentList '--urls','http://127.0.0.1:0' -WorkingDirectory $extract -RedirectStandardOutput $log -RedirectStandardError $err -PassThru
        $base = $null
        for ($i=0; $i -lt 100; $i++) {
            if ($process.HasExited) { break }
            $startupOutput = Get-Content -LiteralPath $log -Raw -ErrorAction SilentlyContinue
            if (![string]::IsNullOrEmpty($startupOutput)) {
                $match = [regex]::Match($startupOutput, 'Now listening on:\s+(http://127\.0\.0\.1:\d+)')
                if ($match.Success) { $base = $match.Groups[1].Value; break }
            }
            Start-Sleep -Milliseconds 200
        }
        if (!$base) { throw "Extracted Windows application startup $attempt failed." }
        if ($startupOutput -notmatch 'National ID changes are disabled') {
            throw 'Expected warning for invalid National ID key.'
        }
        $login = Invoke-WebRequest "$base/FreshAuth/Login"
        if ($login.StatusCode -ne 200 -or $login.Content -notmatch '/FreshAuth/Login') { throw 'Current login page missing.' }
        if ((Invoke-WebRequest "$base/css/site.css").StatusCode -ne 200) { throw 'CSS missing.' }
        if ((Invoke-WebRequest "$base/Pos" -SkipHttpErrorCheck).StatusCode -ne 404) { throw 'Legacy route exposed.' }
        Stop-Process -Id $process.Id -Force
        $process.WaitForExit()
        $process = $null
    }
    Write-Host 'WINDOWS ZIP PASS: incomplete settings rejected, self-contained extraction, settings and files preserved, startup and restart verified.'
} finally {
    if ($null -ne $process -and !$process.HasExited) { Stop-Process -Id $process.Id -Force; $process.WaitForExit() }
    Remove-Item -LiteralPath $work -Recurse -Force
}
