$ErrorActionPreference = 'Stop'
$target = Join-Path $PSScriptRoot "../target/install-$([guid]::NewGuid())/Win64"
New-Item -ItemType Directory -Path "$target/ue4ss/Mods/shared/UEHelpers", "$target/maps" -Force | Out-Null
foreach($file in 'LightUpTheTown-Win64-Shipping.exe','ue4ss/UE4SS.dll','ue4ss/Mods/shared/UEHelpers/UEHelpers.lua','maps/example.luttmap','dwmapi.dll','ue4ss/Mods/mods.txt'){
    Set-Content -LiteralPath "$target/$file" -Value 'original'
}
$asm = [Reflection.Assembly]::LoadFrom((Resolve-Path "$PSScriptRoot/../dist/Editor/LuttStudio.dll").Path)
$apply = $asm.GetType("Studio.LoaderInstall").GetMethod('Apply', [Reflection.BindingFlags]'Static,NonPublic')
if ($asm.GetManifestResourceNames().Where({$_ -like 'LuttMaps.*'}).Count -ne 6) {throw 'Expected six embedded files'}
function Invoke-InstallCheck { $apply.Invoke($null, [object[]]@([string]$target)) }
if ((Invoke-InstallCheck) -notlike 'Installed*') {throw 'Fresh install failed'}
$scripts = "$target/ue4ss/Mods/LuttMaps/Scripts"
if (!(Test-Path "$scripts/session.lua") -or !(Test-Path "$scripts/runtime.lua")) {throw 'Session files missing'}
Set-Content -LiteralPath "$scripts/main.lua" -Value 'old'
if ((Invoke-InstallCheck) -notlike 'Updated*') {throw 'Upgrade failed'}
if ((Get-Content "$target/LuttMaps-Backups/*/ue4ss/Mods/LuttMaps/Scripts/main.lua") -ne 'old') {throw 'Missing backup'}
if ((Invoke-InstallCheck) -notlike '*up to date*') {throw 'Duplicate update'}
foreach ($file in 'ue4ss/UE4SS.dll','maps/example.luttmap','dwmapi.dll','ue4ss/Mods/mods.txt') {
    if ((Get-Content -LiteralPath "$target/$file") -ne 'original') {throw "Changed $file"}
}
Set-Content -LiteralPath "$target/ue4ss/Mods/mods.txt" -Value 'LuttMaps : 0'
try {Invoke-InstallCheck; throw 'Did not respect disabled mod'} catch {if ($_ -notmatch 'explicitly disabled') {throw}}
'PASS embedded installer, backup, repeat install, preservation and disabled mod guard'
