[CmdletBinding()]
param([Parameter(ValueFromRemainingArguments)][string[]]$Options = @())

$ErrorActionPreference = 'Stop'
foreach ($option in $Options) {
    if ($option -notin '--help', '--testOnly', '--skipTest', '--skipZip', '--publicOnly') {
        throw "Opzione sconosciuta: $option. Usa --help."
    }
}
if ($Options -contains '--help') {
    Write-Output @'
.\build_release.ps1 [--testOnly | --skipTest] [--skipZip] [--publicOnly]
  Compila e collauda VerbaFabula, poi prepara release\VerbaFabula.exe e VerbaFabula-win-x64.zip.
  --testOnly    Esegue soltanto compilazione e test offline.
  --skipTest    Salta i test offline e il collaudo di installazione.
  --skipZip     Prepara soltanto la cartella giocabile.
  --publicOnly  Distribuisce solo le ambientazioni ufficiali del progetto.
  --help        Mostra questa guida.
'@
    return
}
if (($Options -contains '--testOnly') -and ($Options -contains '--skipTest')) {
    throw '--testOnly e --skipTest sono incompatibili.'
}

$projectRoot = [IO.Path]::GetFullPath($PSScriptRoot)
$outputRoot = Join-Path $projectRoot 'release'
$desktop = Join-Path $projectRoot 'src\VerbaFabula.Desktop\VerbaFabula.Desktop.csproj'
$archiveName = 'VerbaFabula-win-x64.zip'
$inventoryName = '.verbafabula-build.json'
$installed = $false
$archiveHash = $null

function Invoke-Dotnet([string[]]$Arguments) {
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($Arguments[0]) non riuscito (codice $LASTEXITCODE)." }
}

function Invoke-Package([string]$Folder, [string[]]$Arguments) {
    $exe = Join-Path $Folder 'VerbaFabula.exe'
    # Piping the WinExe makes Windows PowerShell wait and preserves stderr and the exit code.
    & $exe @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Verifica pacchetto $($Arguments[0]) fallita (codice $LASTEXITCODE)." }
}

function Assert-PlainPath([string]$Path) {
    if ((Get-Item -LiteralPath $Path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Il percorso contiene un collegamento: $Path"
    }
}

function Assert-GameContent([string]$Folder) {
    $required = @('gioco.settings.json', 'prompts\comuni.md', 'prompts\wiki.md', 'prompts\game-master.md',
        'prompts\creazione-personaggio.md', 'prompts\ideazione.md', 'prompts\autore.md', 'prompts\consulente.md', 'prompts\curatore.md',
        'ambientazioni\fantasy\ambientazione.json', 'ambientazioni\fantasy\personaggio.md',
        'VerbaFabula.Agents.dll', 'agenti.settings.json', 'MANUALE.md', 'LICENSE')
    $wiki = Join-Path $projectRoot 'ambientazioni\fantasy\wiki'
    Assert-PlainPath $wiki
    foreach ($page in Get-ChildItem -LiteralPath $wiki -Recurse -File -Filter '*.md') {
        Assert-PlainPath $page.FullName
        $required += $page.FullName.Substring($projectRoot.Length + 1)
    }
    foreach ($name in $required) {
        $file = Join-Path $Folder $name
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "File mancante nel pacchetto: $name" }
    }
    $manual = [IO.File]::ReadAllText((Join-Path $Folder 'MANUALE.md'))
    foreach ($link in [regex]::Matches($manual, '\[[^\]]*\]\(<?([^\s)>]+)')) {
        $target = $link.Groups[1].Value.Split('#', '?')[0]
        if (-not $target -or $target -match '^https?://|^mailto:') { continue }
        $resource = Join-Path $Folder ([Uri]::UnescapeDataString($target))
        Assert-Child $Folder $resource
        if (-not (Test-Path -LiteralPath $resource)) { throw "Collegamento del manuale non valido: $target" }
    }
    $forbidden = @(Get-ChildItem -LiteralPath $Folder -Force -File -Recurse | Where-Object {
        $relative = $_.FullName.Substring($Folder.Length + 1).Replace('/', '\')
        $relative -in @('README.md', 'codex.settings.json', 'VerbaFabula.Codex.dll') -or
        $_.Name -in @('agenti.settings.local.json', 'codex.settings.local.json', 'agenti.json') -or
        $_.Name -like '*.bak' -or $_.Name -like '*.tmp'
    })
    if ($forbidden.Count -gt 0) {
        $names = $forbidden | ForEach-Object { $_.FullName.Substring($Folder.Length + 1) }
        throw "File locali o di recupero nel pacchetto: $($names -join ', ')"
    }
    if ($Options -contains '--publicOnly') {
        $worlds = @(Get-ChildItem -LiteralPath (Join-Path $Folder 'ambientazioni') -Directory)
        if ($worlds.Count -ne 1 -or $worlds[0].Name -ne 'fantasy') { throw 'Catalogo pubblico non valido.' }
    }
}

function Assert-Child([string]$ParentPath, [string]$ChildPath) {
    $prefix = [IO.Path]::GetFullPath($ParentPath).TrimEnd('\') + '\'
    if (-not [IO.Path]::GetFullPath($ChildPath).StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Percorso esterno alla cartella di lavoro: $ChildPath"
    }
}

function Copy-UnmanagedFiles([string]$Source, [string]$Target, $PreviousFiles, [string]$Relative) {
    foreach ($entry in Get-ChildItem -LiteralPath $Source -Force) {
        Assert-PlainPath $entry.FullName
        $name = if ($Relative) { Join-Path $Relative $entry.Name } else { $entry.Name }
        $dest = Join-Path $Target $entry.Name
        if ($entry.PSIsContainer) {
            # Create directories on demand, so obsolete generated setting folders disappear.
            Copy-UnmanagedFiles $entry.FullName $dest $PreviousFiles $name
        } elseif ($name -ne $inventoryName -and -not $PreviousFiles.Contains($name) -and -not (Test-Path -LiteralPath $dest)) {
            [IO.Directory]::CreateDirectory($Target) | Out-Null
            [IO.File]::Copy($entry.FullName, $dest)
        }
    }
}

if ($Options -notcontains '--skipTest') {
    Invoke-Dotnet @('build', (Join-Path $projectRoot 'VerbaFabula.slnx'), '-c', 'Release', '--nologo')
    Invoke-Dotnet @('run', '--project', (Join-Path $projectRoot 'tests\VerbaFabula.Checks'), '-c', 'Release', '--no-build')
}
if ($Options -contains '--testOnly') { return }

$work = Join-Path $projectRoot ('.verbafabula-release-' + [guid]::NewGuid().ToString('N'))
$stage = Join-Path $work 'pacchetto'
$backup = Join-Path $work 'precedente'
$lockDir = Join-Path $projectRoot 'src\VerbaFabula.Desktop\obj'
[IO.Directory]::CreateDirectory($lockDir) | Out-Null
$buildLock = [IO.File]::Open((Join-Path $lockDir 'verbafabula-release.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
try {
    Assert-Child $projectRoot $outputRoot
    Assert-Child $projectRoot $work
    Assert-Child $work $backup
    Assert-Child $work $stage
    if (Test-Path -LiteralPath $outputRoot) { Assert-PlainPath $outputRoot }
    [IO.Directory]::CreateDirectory($stage) | Out-Null
    $allSettings = $Options -notcontains '--publicOnly'
    Invoke-Dotnet @('publish', $desktop, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
        "-p:StageAllSettings=$allSettings", '--nologo', '-o', $stage)
    if ($allSettings) { Invoke-Package $stage @('--stage-settings', (Join-Path $projectRoot 'ambientazioni')) }
    Assert-GameContent $stage

    $archive = Join-Path $work $archiveName
    $checkFolder = $stage
    if ($Options -notcontains '--skipZip') {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::CreateFromDirectory($stage, $archive)
        $archiveHash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
        if ($Options -notcontains '--skipTest') {
            $checkFolder = Join-Path $work 'installazione'
            [IO.Compression.ZipFile]::ExtractToDirectory($archive, $checkFolder)
        }
    }
    if ($Options -notcontains '--skipTest') {
        Assert-GameContent $checkFolder
        Invoke-Package $checkFolder @('--verify-install')
    }
    if (Test-Path -LiteralPath $archive) { [IO.File]::Move($archive, (Join-Path $stage $archiveName)) }

    $generated = @(Get-ChildItem -LiteralPath $stage -Force -File -Recurse | ForEach-Object {
        $_.FullName.Substring($stage.Length + 1)
    })
    if (Test-Path -LiteralPath $outputRoot) {
        $previousFiles = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        $oldInventory = Join-Path $outputRoot $inventoryName
        if (Test-Path -LiteralPath $oldInventory) {
            Assert-PlainPath $oldInventory
            [void]$previousFiles.Add([IO.Path]::GetFileName($oldInventory))
            foreach ($name in (Get-Content -LiteralPath $oldInventory -Encoding UTF8 -Raw | ConvertFrom-Json)) {
                [void]$previousFiles.Add($name)
            }
        }
        Copy-UnmanagedFiles $outputRoot $stage $previousFiles ''
    }
    [IO.File]::WriteAllText((Join-Path $stage $inventoryName), (ConvertTo-Json -InputObject $generated))
    if (Test-Path -LiteralPath $outputRoot) { [IO.Directory]::Move($outputRoot, $backup) }
    try { [IO.Directory]::Move($stage, $outputRoot) }
    catch {
        if (Test-Path -LiteralPath $backup) { [IO.Directory]::Move($backup, $outputRoot) }
        throw
    }
    $installed = $true
} finally {
    try {
        # A failed rollback leaves the previous package available for recovery.
        if ((Test-Path -LiteralPath $work) -and ($installed -or -not (Test-Path -LiteralPath $backup))) {
            Assert-Child $projectRoot $work
            Assert-PlainPath $work
            Remove-Item -LiteralPath $work -Recurse -Force
        }
    } finally { $buildLock.Dispose() }
}

Write-Output (Join-Path $outputRoot 'VerbaFabula.exe')
if ($archiveHash) {
    Write-Output (Join-Path $outputRoot $archiveName)
    Write-Output "SHA256 $archiveHash"
}
