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
  Compila e collauda VerbaFabula, poi prepara release\verba_fabula\ e release\verba_fabula.zip.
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
$packageName = 'verba_fabula'
$archiveName = "$packageName.zip"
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
    $rootFiles = @('VerbaFabula.exe', 'gioco.settings.json', 'agenti.settings.json', 'MANUALE.md', 'LICENSE')
    $allowed = $rootFiles + @('ambientazioni', 'prompts')
    foreach ($entry in Get-ChildItem -LiteralPath $Folder -Force) {
        if ($entry.Name -notin $allowed) { throw "Elemento inatteso nella radice del pacchetto: $($entry.Name)" }
    }
    $required = $rootFiles + @('prompts\comuni.md', 'prompts\wiki.md', 'prompts\game-master.md',
        'prompts\creazione-personaggio.md', 'prompts\ideazione.md', 'prompts\autore.md', 'prompts\consulente.md', 'prompts\curatore.md',
        'ambientazioni\fantasy\ambientazione.json', 'ambientazioni\fantasy\personaggio.md')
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
        $target = $link.Groups[1].Value.Split([char[]]'#?')[0]
        if (-not $target -or $target -match '^https?://|^mailto:') { continue }
        $resource = Join-Path $Folder ([Uri]::UnescapeDataString($target))
        Assert-Child $Folder $resource
        if (-not (Test-Path -LiteralPath $resource)) { throw "Collegamento del manuale non valido: $target" }
    }
    $forbidden = @(Get-ChildItem -LiteralPath $Folder -Force -File -Recurse | Where-Object {
        $relative = $_.FullName.Substring($Folder.Length + 1).Replace('/', '\')
        $relative -eq 'README.md' -or
        $_.Name -in @('agenti.settings.local.json', 'agenti.json') -or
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
    Push-Location -LiteralPath $projectRoot
    try {
        Invoke-Dotnet @('test', '--project', 'tests\VerbaFabula.Checks', '-c', 'Release', '--no-build',
            '--filter', 'TestCategory!=Live', '--minimum-expected-tests', '29', '--report-trx', '--results-directory', 'TestResults')
    }
    finally { Pop-Location }
}
if ($Options -contains '--testOnly') { return }

$work = Join-Path $projectRoot ('.verbafabula-release-' + [guid]::NewGuid().ToString('N'))
$stagedRelease = Join-Path $work 'release'
$stage = Join-Path $stagedRelease $packageName
$backup = Join-Path $work 'precedente'
$lockDir = Join-Path $projectRoot 'src\VerbaFabula.Desktop\obj'
$inventory = Join-Path $lockDir $inventoryName
[IO.Directory]::CreateDirectory($lockDir) | Out-Null
$buildLock = [IO.File]::Open((Join-Path $lockDir 'verbafabula-release.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
try {
    Assert-Child $projectRoot $outputRoot
    Assert-Child $projectRoot $work
    Assert-Child $work $backup
    Assert-Child $work $stagedRelease
    Assert-Child $stagedRelease $stage
    if (Test-Path -LiteralPath $outputRoot) { Assert-PlainPath $outputRoot }
    [IO.Directory]::CreateDirectory($stage) | Out-Null
    $allSettings = $Options -notcontains '--publicOnly'
    # WPF richiede DirectWriteForwarder.dll su disco anche nella distribuzione a file singolo.
    Invoke-Dotnet @('publish', $desktop, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
        '-p:PublishSingleFile=true', '-p:IncludeAllContentForSelfExtract=true',
        "-p:StageAllSettings=$allSettings", '--nologo', '-o', $stage)
    if ($allSettings) { Invoke-Package $stage @('--stage-settings', (Join-Path $projectRoot 'ambientazioni')) }
    Assert-GameContent $stage

    $archive = Join-Path $stagedRelease $archiveName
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
    $generated = @(Get-ChildItem -LiteralPath $stagedRelease -Force -File -Recurse | ForEach-Object {
        $_.FullName.Substring($stagedRelease.Length + 1)
    })
    $newInventory = Join-Path $work $inventoryName
    [IO.File]::WriteAllText($newInventory, (ConvertTo-Json -InputObject $generated))
    if (Test-Path -LiteralPath $outputRoot) {
        $previousFiles = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        [void]$previousFiles.Add($archiveName)
        $oldInventory = $inventory
        $destination = $stagedRelease
        # Nella vecchia release piatta i file locali erano accanto all'eseguibile.
        $legacyInventory = Join-Path $outputRoot $inventoryName
        if (Test-Path -LiteralPath $legacyInventory) {
            $oldInventory = $legacyInventory
            $destination = $stage
        }
        if (Test-Path -LiteralPath $oldInventory) {
            Assert-PlainPath $oldInventory
            foreach ($name in (Get-Content -LiteralPath $oldInventory -Encoding UTF8 -Raw | ConvertFrom-Json)) {
                [void]$previousFiles.Add($name)
            }
        }
        Copy-UnmanagedFiles $outputRoot $destination $previousFiles ''
    }
    if (Test-Path -LiteralPath $outputRoot) { [IO.Directory]::Move($outputRoot, $backup) }
    try {
        [IO.Directory]::Move($stagedRelease, $outputRoot)
        if (Test-Path -LiteralPath $inventory) {
            [IO.File]::Replace($newInventory, $inventory, (Join-Path $work 'inventario-precedente.json'))
        } else {
            [IO.File]::Move($newInventory, $inventory)
        }
    }
    catch {
        if (-not (Test-Path -LiteralPath $stagedRelease)) { [IO.Directory]::Move($outputRoot, $stagedRelease) }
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

Write-Output (Join-Path $outputRoot "$packageName\VerbaFabula.exe")
if ($archiveHash) {
    Write-Output (Join-Path $outputRoot $archiveName)
    Write-Output "SHA256 $archiveHash"
}
