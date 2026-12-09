# Publica una versión nueva del launcher en GitHub. Los launchers que ya están repartidos la descargan
# solos la próxima vez que se abren.
#
#   .\publicar.ps1 1.0.1 "Qué ha cambiado"
#
# Sube la versión en LarpLauncher.cs, compila, hace commit + push y crea la Release vX.Y.Z con
# LarpLauncher.exe y LEEME.txt. La versión tiene que ser mayor que la última publicada.
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Notas = ''
)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot

if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "La versión tiene que ser como 1.0.1, no $Version" }
$repo = 'SrCapuchino/larp-launcher'
$last = (gh release view --repo $repo --json tagName --jq .tagName 2>$null)
if ($last -and ([version]($last.TrimStart('v')) -ge [version]$Version)) {
    throw "La última publicada es ${last}: usa una versión mayor que esa."
}
$cs = Join-Path $PSScriptRoot 'LarpLauncher.cs'
$text = [IO.File]::ReadAllText($cs)
$text = $text -replace 'AssemblyVersion\("[\d.]+"\)', "AssemblyVersion(""$Version.0"")"
$text = $text -replace 'AssemblyFileVersion\("[\d.]+"\)', "AssemblyFileVersion(""$Version.0"")"
[IO.File]::WriteAllText($cs, $text, (New-Object Text.UTF8Encoding($false)))

cmd /c "`"$PSScriptRoot\build.cmd`""
if ($LASTEXITCODE -ne 0) { throw 'No compila: no se publica nada.' }
$exe = Join-Path $PSScriptRoot '..\dist\LarpLauncher.exe'
$built = (Get-Item $exe).VersionInfo.FileVersion
if ($built -ne "$Version.0") { throw "El .exe dice $built, no $Version.0" }

git add -A .
git commit -m "Larp Launcher v$Version" -m "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>"
git push
if (-not $Notas) { $Notas = "Larp Launcher v$Version" }
$Notas += "`n`nDescarga: LarpLauncher.exe. Si ya lo tienes, se actualiza solo al abrirlo."
gh release create "v$Version" $exe (Join-Path $PSScriptRoot '..\dist\LEEME.txt') --repo $repo --title "Larp Launcher v$Version" --notes $Notas
Write-Host "Publicada v$Version. Los launchers repartidos se actualizan al abrirse."
