# Compile BL4 Trainer et prépare les fichiers à publier dans .\release :
#   BL4Trainer-Setup-<version>.exe     installateur (Inno Setup 6)
#   BL4Trainer-<version>-portable.exe  un seul fichier, sans installation
#   bl4save-<version>-win-x64.zip      ligne de commande (runtime .NET 8 requis)
# L'appli est autonome : l'utilisateur n'a pas besoin d'installer .NET.
# Prérequis : SDK .NET 8, et Inno Setup 6 pour l'installateur (sinon il est sauté).
#
#   .\build.ps1                  version de Directory.Build.props
#   .\build.ps1 -Version 2.1.0   autre numéro de version
#   .\build.ps1 -Logo            régénère aussi le logo (docs\, Assets\, installer\)
param(
    [string]$Version,
    [switch]$Logo
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

if (-not $Version) { $Version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version }
$release = Join-Path $PSScriptRoot 'release'
if (Test-Path $release) { Remove-Item $release -Recurse -Force }

function Publish([string]$Project, [string]$Out, [string[]]$Extra) {
    dotnet publish $Project -c Release -r win-x64 -nologo "-p:Version=$Version" -p:DebugType=None -o $Out @Extra
    if ($LASTEXITCODE -ne 0) { throw "Échec de la compilation de $Project" }
}

if ($Logo) {
    dotnet run --project tools/LogoExport -c Release -- $PSScriptRoot
    if ($LASTEXITCODE -ne 0) { throw 'Échec de la génération du logo' }
}

# 1. Appli pour l'installateur : exe autonome, bibliothèques natives de WPF à côté (démarrage plus rapide).
Publish src/BL4Trainer.App "$release\app" @('--self-contained', 'true', '-p:PublishSingleFile=true')

# 2. Version portable : tout dans un seul exe compressé.
Publish src/BL4Trainer.App "$release\portable" @('--self-contained', 'true', '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true')
Move-Item "$release\portable\BL4Trainer.exe" "$release\BL4Trainer-$Version-portable.exe"
Remove-Item "$release\portable" -Recurse -Force

# 3. Ligne de commande (petite : utilise le runtime .NET 8 installé).
Publish src/BL4Trainer.Cli "$release\cli" @('--self-contained', 'false', '-p:PublishSingleFile=true')
Compress-Archive "$release\cli\*" "$release\bl4save-$Version-win-x64.zip"
Remove-Item "$release\cli" -Recurse -Force

# 4. Installateur.
$iscc = @(
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source,
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if ($iscc) {
    & $iscc /Q "/DAppVersion=$Version" installer\BL4Trainer.iss
    if ($LASTEXITCODE -ne 0) { throw "Échec de la création de l'installateur" }
} else {
    Write-Warning "Inno Setup 6 introuvable : installateur non créé (winget install JRSoftware.InnoSetup)."
}

Write-Host ''
Get-ChildItem $release -File | ForEach-Object { '{0,-38} {1,7:N1} Mo' -f $_.Name, ($_.Length / 1MB) } | Write-Host
