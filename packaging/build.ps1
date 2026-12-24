#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$Dotnet = 'dotnet',
    [string]$Iscc = 'ISCC.exe',
    [string]$ChineseLanguage,
    [string]$NuGetConfig,
    [switch]$NoRestore
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'prototypes/Argus/NightPrint.csproj'
$version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version
$out = Join-Path $root 'artifacts'
$stage = Join-Path $out ('stage-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
if (!$NoRestore) {
    $restore = @('restore',$project,'-r','win-x64','-p:SelfContained=true','-m:1')
    if ($NuGetConfig) { $restore += @('--configfile',$NuGetConfig) }
    & $Dotnet @restore
    if ($LASTEXITCODE) { throw 'NuGet restore failed.' }
}
& $Dotnet publish $project -c Release -r win-x64 --self-contained true --no-restore -m:1 -p:UseSharedCompilation=false -p:DebugType=None -p:DebugSymbols=false '-p:SatelliteResourceLanguages=zh-Hans%3Ben' -o $stage
if ($LASTEXITCODE) { throw 'Publish failed.' }

$required = @('NightPrint.exe','NightPrint.ico','PrintPileWorker.exe','PrintPileWorker.runtimeconfig.json','coreclr.dll','hostfxr.dll','PresentationFramework.dll','pdfium.dll','e_sqlite3.dll','Tesseract.dll','x64/tesseract50.dll','x64/leptonica-1.82.0.dll','tessdata/chi_sim.traineddata','tessdata/eng.traineddata','tessdata/pdf.ttf','LICENSE','NOTICE')
foreach ($name in $required) {
    if (!(Test-Path -LiteralPath (Join-Path $stage $name) -PathType Leaf)) { throw "Missing $name" }
}
$unexpected = Get-ChildItem -LiteralPath $stage -Recurse | Where-Object {
    $_.Name -in 'data','config','logs','tmp','printout' -or $_.Extension -in '.log','.pdb','.db','.printpile','.pdf' -or
    ($_.Extension -eq '.json' -and $_.Name -notmatch '\.(deps|runtimeconfig)\.json$')
}
if ($unexpected) { throw "Unexpected runtime data: $($unexpected.Name -join ', ')" }
$licenses = Join-Path $stage 'licenses'
New-Item -Path $licenses -ItemType Directory | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'NIGHTPRINT-NOTICE.txt') -Destination $stage
$assets = Get-Content -LiteralPath (Join-Path $root 'prototypes/Argus/obj/project.assets.json') -Raw | ConvertFrom-Json -AsHashtable
$packages = $assets.packageFolders.Keys | Select-Object -First 1
$framework = (Get-Content -LiteralPath (Join-Path $stage 'PrintPileWorker.runtimeconfig.json') -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks[0].version
$paths = @("microsoft.netcore.app.runtime.win-x64/$framework","microsoft.windowsdesktop.app.runtime.win-x64/$framework")
$paths += $assets.libraries.Values | Where-Object { $_.type -eq 'package' } | ForEach-Object { $_.path }
foreach ($relative in ($paths | Sort-Object -Unique)) {
    $package = Join-Path $packages $relative
    if (!(Test-Path -LiteralPath $package)) { continue }
    foreach ($file in (Get-ChildItem -LiteralPath $package -File | Where-Object Name -Match '^(license|third.party.notices|thirdpartynotices|notice)(\.|$)')) {
        Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $licenses (($relative -replace '/','-') + '-' + $file.Name))
    }
}
if (!$ChineseLanguage) {
    $ChineseLanguage = Join-Path $out 'ChineseSimplified.isl'
    Invoke-WebRequest 'https://raw.githubusercontent.com/kira-96/Inno-Setup-Chinese-Simplified-Translation/1ff90acc4ed4aee82b1cda43253243deee3daed4/ChineseSimplified.isl' -OutFile $ChineseLanguage
}
if ((Get-FileHash -LiteralPath $ChineseLanguage).Hash -ne 'BF0751FA176569C6FAA2F6E17ED2734617BEF325D5CC06EAE030FDD0258EE778') {
    throw 'Unexpected Inno Setup translation. Verify the file against the pinned source.'
}
& $Iscc /Q "/DVersion=$version" "/DOutDir=$out" "/DPayload=$stage" "/DZhFile=$ChineseLanguage" (Join-Path $PSScriptRoot 'NightPrint.iss')
if ($LASTEXITCODE) { throw 'Inno Setup compile failed.' }
$filename = "NightPrint-$version-win-x64-Setup.exe"
$hash = Get-FileHash -LiteralPath (Join-Path $out $filename) -Algorithm SHA256
"$($hash.Hash.ToLowerInvariant())  $filename" | Set-Content -LiteralPath (Join-Path $out 'SHA256SUMS.txt') -Encoding ascii
Write-Output "Payload: $stage"
Write-Output "Installer: $($hash.Path)"
Write-Output "SHA256: $($hash.Hash)"
