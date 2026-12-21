[CmdletBinding()]
param([Parameter(ValueFromRemainingArguments)][string[]]$Options = @())

$ErrorActionPreference = 'Stop'
foreach ($option in $Options) {
    if ($option -notin '--help', '--testOnly', '--skipOfflineTests', '--skipTest', '--skipZip', '--publicOnly') {
        throw "Opzione sconosciuta: $option. Usa --help."
    }
}
if ($Options -contains '--help') {
    Write-Output @'
.\build_release.ps1 [--testOnly | --skipOfflineTests | --skipTest] [--skipZip] [--publicOnly]
  Compila e collauda VerbaFabula, poi prepara release\verba_fabula\ e release\verba_fabula.zip.
  --testOnly          Esegue soltanto compilazione e test offline.
  --skipOfflineTests  Salta la build della soluzione e i test offline, mantenendo il collaudo di installazione.
  --skipTest          Salta i test offline e il collaudo di installazione.
  --skipZip           Prepara soltanto la cartella giocabile.
  --publicOnly        Distribuisce solo le ambientazioni ufficiali del progetto.
  --help              Mostra questa guida.
  Senza VERBAFABULA_RELEASE_VERSION il pacchetto è DEV, anche sul commit di un tag.
  Imposta VERBAFABULA_RELEASE_VERSION a X.Y.Z per un pacchetto con versione.
'@
    return
}
if (@($Options | Where-Object { $_ -in '--testOnly', '--skipOfflineTests', '--skipTest' } | Sort-Object -Unique).Count -gt 1) {
    throw 'Scegli una sola opzione tra --testOnly, --skipOfflineTests e --skipTest.'
}

$projectRoot = [IO.Path]::GetFullPath($PSScriptRoot)
$releaseVersion = $env:VERBAFABULA_RELEASE_VERSION
$versionArguments = @()
if ($null -ne $releaseVersion) {
    if ($releaseVersion -cnotmatch '\A(?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4})){2}\z' -or
        ($releaseVersion.Split('.') | Where-Object { [int]$_ -gt 65534 })) {
        throw 'VERBAFABULA_RELEASE_VERSION deve essere X.Y.Z con componenti da 0 a 65534.'
    }
    $releaseCommit = git -C $projectRoot rev-parse --verify HEAD
    if ($LASTEXITCODE -ne 0 -or $releaseCommit -cnotmatch '\A(?:[0-9a-f]{40}|[0-9a-f]{64})\z') {
        throw 'Impossibile determinare il commit del pacchetto con versione.'
    }
    $versionArguments = @("-p:VerbaFabulaReleaseVersion=$releaseVersion", "-p:VerbaFabulaReleaseCommit=$releaseCommit")
}
$outputRoot = Join-Path $projectRoot 'release'
$desktop = Join-Path $projectRoot 'src\VerbaFabula.Desktop\VerbaFabula.Desktop.csproj'
$project = [xml][IO.File]::ReadAllText($desktop)
$officialSettings = @($project.SelectNodes('/Project/ItemGroup/OfficialSetting') | ForEach-Object { $_.Include })
if (!$officialSettings.Count -or ($officialSettings -cnotmatch '^[a-z0-9]+(?:[-_][a-z0-9]+)*$') -or
    ($officialSettings | Sort-Object -Unique).Count -ne $officialSettings.Count) {
    throw 'Elenco delle ambientazioni ufficiali non valido.'
}
$languages = Get-Content -LiteralPath (Join-Path $projectRoot 'localization\languages.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if (!$languages.Count -or ($languages -cnotmatch '^[a-z]{3}(?:-[a-z0-9]{1,8})*$') -or
    ($languages | Sort-Object -Unique).Count -ne $languages.Count) {
    throw 'Elenco delle lingue distribuite non valido.'
}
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

function Get-OfficialMaterials {
    Assert-PlainPath (Join-Path $projectRoot 'prompts')
    Assert-PlainPath (Join-Path $projectRoot 'prompts\traduttore.md')
    'prompts\traduttore.md'
    Assert-PlainPath (Join-Path $projectRoot 'ambientazioni')
    foreach ($id in $officialSettings) { Assert-PlainPath (Join-Path $projectRoot "ambientazioni\$id") }
    foreach ($language in $languages) {
        Assert-PlainPath (Join-Path $projectRoot "prompts\$language")
        foreach ($file in 'comuni.md', 'wiki.md', 'game-master.md', 'creazione-personaggio.md',
            'ideazione.md', 'autore.md', 'consulente.md', 'curatore.md', 'pg-creator.md', 'terms.json') {
            Assert-PlainPath (Join-Path $projectRoot "prompts\$language\$file")
            "prompts\$language\$file"
        }
        foreach ($id in $officialSettings) {
            $variant = "ambientazioni\$id\$language"
            Assert-PlainPath (Join-Path $projectRoot $variant)
            foreach ($file in 'ambientazione.json', 'personaggio.md') {
                Assert-PlainPath (Join-Path $projectRoot "$variant\$file")
                "$variant\$file"
            }
            $wiki = Join-Path $projectRoot "$variant\wiki"
            Assert-PlainPath $wiki
            foreach ($page in Get-ChildItem -LiteralPath $wiki -Recurse -Force) {
                Assert-PlainPath $page.FullName
                if (!$page.PSIsContainer -and $page.Extension -eq '.md') {
                    $page.FullName.Substring($projectRoot.Length + 1)
                }
            }
        }
    }
}

function Assert-GameContent([string]$Folder) {
    $manuals = @('manual.md', 'manual.it.md')
    $rootFiles = @('VerbaFabula.exe', 'DirectWriteForwarder.dll', 'ijwhost.dll', 'vcruntime140_cor3.dll',
        'gioco.settings.json', 'agenti.settings.json', 'LICENSE', 'Unicode-LICENSE.txt') + $manuals
    $allowed = $rootFiles + @('ambientazioni', 'prompts', 'immagini')
    foreach ($entry in Get-ChildItem -LiteralPath $Folder -Force) {
        if ($entry.Name -notin $allowed) { throw "Elemento inatteso nella radice del pacchetto: $($entry.Name)" }
    }
    $required = $rootFiles + $officialMaterials + @(
        'immagini\ita\pg-creator.png', 'immagini\ita\impostazioni-ia.png',
        'immagini\eng\pg-creator.png', 'immagini\eng\impostazioni-ia.png')
    foreach ($name in $required) {
        $file = Join-Path $Folder $name
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "File mancante nel pacchetto: $name" }
    }
    foreach ($name in $manuals) {
        $manual = [IO.File]::ReadAllText((Join-Path $Folder $name))
        foreach ($link in [regex]::Matches($manual, '\[[^\]]*\]\(<?([^\s)>]+)')) {
            $target = $link.Groups[1].Value.Split([char[]]'#?')[0]
            if (-not $target -or $target -match '^https?://|^mailto:') { continue }
            $resource = Join-Path $Folder ([Uri]::UnescapeDataString($target))
            Assert-Child $Folder $resource
            if (-not (Test-Path -LiteralPath $resource)) { throw "Collegamento del manuale non valido in ${name}: $target" }
        }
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
        $allowedFiles = [Collections.Generic.HashSet[string]]::new([string[]]$required, [StringComparer]::Ordinal)
        foreach ($file in Get-ChildItem -LiteralPath $Folder -Force -File -Recurse) {
            $relative = $file.FullName.Substring($Folder.Length + 1)
            if (!$allowedFiles.Contains($relative)) { throw "File inatteso nel pacchetto pubblico: $relative" }
        }
    }
}

function Assert-Child([string]$ParentPath, [string]$ChildPath) {
    $prefix = [IO.Path]::GetFullPath($ParentPath).TrimEnd('\') + '\'
    if (-not [IO.Path]::GetFullPath($ChildPath).StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Percorso esterno alla cartella di lavoro: $ChildPath"
    }
}

function Move-ReleaseDirectory([string]$Source, [string]$Destination) {
    # Windows può trattenere per poco i file della verifica appena terminata.
    for ($attempt = 0; ; $attempt++) {
        try {
            [IO.Directory]::Move($Source, $Destination)
            return
        } catch [IO.IOException], [UnauthorizedAccessException] {
            $cause = $_.Exception.GetBaseException()
            if ($attempt -ge 20 -or ($cause.HResult -band 0xffff) -notin 5, 32, 33) { throw }
            Start-Sleep -Milliseconds 100
        }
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
        } elseif ($name -ne $inventoryName -and -not $PreviousFiles.Contains($name)) {
            # Never merge a personal edition into a public installation or overwrite it.
            if ($Options -contains '--publicOnly' -and
                ($dest.StartsWith("$stage\ambientazioni\", [StringComparison]::OrdinalIgnoreCase) -or
                 $dest.StartsWith("$stage\prompts\", [StringComparison]::OrdinalIgnoreCase))) {
                throw "Materiale locale nella release precedente: $name. Spostalo fuori dalla cartella di distribuzione prima di riprovare."
            }
            if (Test-Path -LiteralPath $dest) { continue }
            [IO.Directory]::CreateDirectory($Target) | Out-Null
            [IO.File]::Copy($entry.FullName, $dest)
        }
    }
}

$officialMaterials = @(Get-OfficialMaterials)
if ($Options -notcontains '--skipTest' -and $Options -notcontains '--skipOfflineTests') {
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
    # Il progetto Desktop lascia su disco il componente misto di WPF e le sue dipendenze.
    Invoke-Dotnet (@('publish', $desktop, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
        '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
        "-p:StageAllSettings=$allSettings", '--nologo', '-o', $stage) + $versionArguments)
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
    if ($releaseVersion) {
        $exeVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $checkFolder 'VerbaFabula.exe'))
        if ($exeVersion.FileVersion -cne "$releaseVersion.0" -or
            $exeVersion.ProductVersion -cne "$releaseVersion+$releaseCommit") {
            throw "Metadati versione non corrispondenti al pacchetto $releaseVersion."
        }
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
    if (Test-Path -LiteralPath $outputRoot) { Move-ReleaseDirectory $outputRoot $backup }
    try {
        Move-ReleaseDirectory $stagedRelease $outputRoot
        if (Test-Path -LiteralPath $inventory) {
            [IO.File]::Replace($newInventory, $inventory, (Join-Path $work 'inventario-precedente.json'))
        } else {
            [IO.File]::Move($newInventory, $inventory)
        }
    }
    catch {
        if (-not (Test-Path -LiteralPath $stagedRelease)) { Move-ReleaseDirectory $outputRoot $stagedRelease }
        if (Test-Path -LiteralPath $backup) { Move-ReleaseDirectory $backup $outputRoot }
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
