param(
    [string]$Configuration = 'Release',
    [switch]$SkipTests,
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$solution = Join-Path $root 'Jellyfin.Plugin.Jellybris.sln'
$projectDir = Join-Path $root 'Jellyfin.Plugin.Jellybris'
$pluginXmlPath = Join-Path $projectDir 'plugin.xml'
$outputDir = Join-Path $projectDir "bin\$Configuration\net10.0"
$distDir = Join-Path $root 'dist'

[xml]$pluginXml = Get-Content $pluginXmlPath -Raw -Encoding UTF8
$plugin = $pluginXml.Plugin
$name = $plugin.Name
$guid = $plugin.Guid
$version = $plugin.Version
$targetAbi = $plugin.TargetAbi
$description = $plugin.Description
$owner = $plugin.Owner
$category = $plugin.Category

if (-not $SkipTests) {
    & dotnet test $solution --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet test failed with exit code $LASTEXITCODE"
    }
}

if (-not $SkipBuild) {
    & dotnet build $solution -c $Configuration --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed with exit code $LASTEXITCODE"
    }
}

if (-not (Test-Path (Join-Path $outputDir 'Jellyfin.Plugin.Jellybris.dll'))) {
    throw "Release output not found in $outputDir"
}

$stageDir = Join-Path ([System.IO.Path]::GetTempPath()) ("jellybris-plugin-package-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

try {
    Copy-Item -Path (Join-Path $outputDir '*') -Destination $stageDir -Recurse -Force
    Copy-Item -Path (Join-Path $root 'LICENSE') -Destination (Join-Path $stageDir 'LICENSE') -Force

    # Do not ship debug symbols in the installable package.
    Get-ChildItem -Path $stageDir -Filter '*.pdb' -Recurse -File -ErrorAction SilentlyContinue | Remove-Item -Force

    New-Item -ItemType Directory -Path $distDir -Force | Out-Null
    $zipName = "Jellyfin.Plugin.Jellybris-$version.zip"
    $zipPath = Join-Path $distDir $zipName
    if (Test-Path $zipPath) {
        Remove-Item $zipPath -Force
    }

    Compress-Archive -Path (Join-Path $stageDir '*') -DestinationPath $zipPath -CompressionLevel Optimal
} finally {
    if (Test-Path $stageDir) {
        Remove-Item $stageDir -Recurse -Force
    }
}

$sha256 = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$sha256Path = "$zipPath.sha256"
$zipFileName = Split-Path $zipPath -Leaf
[System.IO.File]::WriteAllText(
    $sha256Path,
    "$sha256  $zipFileName`n",
    (New-Object System.Text.UTF8Encoding($false))
)

$md5 = (Get-FileHash -Path $zipPath -Algorithm MD5).Hash.ToLowerInvariant()
$timestamp = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')
$manifestItem = [ordered]@{
    guid        = $guid
    name        = $name
    description = $description
    overview    = 'Sincroniza entre dispositivos las anotaciones, el progreso de lectura en 3 niveles con listado completo para Continuar Leyendo, los favoritos por usuario, los blobs de cliente (ajustes del lector, logros y valoraciones), las sesiones de lectura y las estadisticas de Jellybris mediante Jellyfin. Incluye panel de administracion redisenado y conserva la configuracion al actualizar.'
    owner       = $owner
    category    = $category
    versions    = @(
        [ordered]@{
            version    = $version
            changelog  = "Release $version del plugin Jellybris: panel de administracion redisenado en el dashboard (interfaz adaptable clara/oscura, tarjetas de estado, interruptores de modulos con descripciones, validacion en vivo, timeout con presets, diagnostico SQLite con desglose de almacenamiento, backup/restore con confirmacion y selector de archivos, avisos y estado de cambios sin guardar), conservacion de modulos y configuracion al actualizar el plugin mediante snapshot independiente de la version, informacion de logros y valoraciones, y todas las funciones de sincronizacion de anotaciones, progreso, favoritos, blobs, sesiones y estadisticas."
            targetAbi  = $targetAbi
            sourceUrl  = "https://github.com/Amaru221/Jellyfin.Plugin.Jellybris/releases/download/v$version/$zipFileName"
            checksum   = $md5
            timestamp  = $timestamp
        }
    )
}
# PowerShell 5.1 unwraps a single-element array with ConvertTo-Json, so wrap
# the object manually to keep manifest.json as a JSON array for Jellyfin.
$manifestJson = "[`n" + ($manifestItem | ConvertTo-Json -Depth 8) + "`n]`n"
[System.IO.File]::WriteAllText(
    (Join-Path $root 'manifest.json'),
    $manifestJson,
    (New-Object System.Text.UTF8Encoding($false))
)

Write-Host "Packaged: $zipPath"
Write-Host "SHA-256: $sha256"
Write-Host "MD5:     $md5"
Write-Host "Updated: $(Join-Path $root 'manifest.json')"
