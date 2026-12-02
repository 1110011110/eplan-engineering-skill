[CmdletBinding()]
param(
    [string[]]$Clients = @('all'),
    [string]$TargetDir,
    [switch]$RunSetup,
    [switch]$DryRun,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$source = [IO.Path]::GetFullPath($PSScriptRoot)
$skillName = 'eplan-engineering'
$configRelative = 'config/eplan-skill.config.json'
$clientNames = @('codex', 'claude', 'gemini')
$selected = @($Clients -split ',' | ForEach-Object { $_.Trim().ToLowerInvariant() } | Select-Object -Unique)
if (-not $selected -or @($selected | Where-Object { $_ -notin ($clientNames + 'all') }).Count) {
    throw 'Choose codex, claude, gemini, or all for -Clients.'
}
if ('all' -in $selected) { $selected = $clientNames }

function Get-AbsolutePath([string]$Path) {
    $expanded = [Environment]::ExpandEnvironmentVariables($Path)
    $full = [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($expanded))
    if ($full.Length -gt [IO.Path]::GetPathRoot($full).Length) {
        return $full.TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar)
    }
    return $full
}

function Test-SameOrChild([string]$Path, [string]$Parent) {
    $separator = [IO.Path]::DirectorySeparatorChar
    $prefix = $Parent.TrimEnd($separator, [IO.Path]::AltDirectorySeparatorChar) + $separator
    return $Path.Equals($Parent, [StringComparison]::OrdinalIgnoreCase) -or
        $Path.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)
}

function Assert-PlainTarget([string]$Path) {
    if (Test-SameOrChild $source $Path) { throw "Target overlaps the source checkout: $Path" }
    if (Test-SameOrChild $Path $source) { throw "Target overlaps the source checkout: $Path" }
    for ($part = $Path; $part; $part = [IO.Path]::GetDirectoryName($part)) {
        if (Test-Path -LiteralPath $part) {
            $item = Get-Item -LiteralPath $part -Force
            if (-not $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                throw "Target or parent is a file or reparse point: $part"
            }
        }
    }
}

function Get-ClientPath([string]$Client) {
    switch ($Client) {
        'codex' {
            $base = if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $HOME ('.' + 'codex') }
            return Join-Path $base "skills/$skillName"
        }
        'claude' {
            $base = if ($env:CLAUDE_CONFIG_DIR) { $env:CLAUDE_CONFIG_DIR } else { Join-Path $HOME ('.' + 'claude') }
            return Join-Path $base "skills/$skillName"
        }
        'gemini' { return Join-Path $HOME ('.' + "gemini/config/skills/$skillName") }
    }
}

$excludedNames = @('.git', '__pycache__', '.pytest_cache', '.venv', 'output', 'release',
    'local-bin', 'bin', 'obj', 'eplan-skill.config.json', 'project-standard-overrides.json',
    'project-spec.json', 'eplan-working-copy.json', 'state.json', 'pending.json', 'merge.lock',
    'intake-report.json', 'parts-plan.json')
$excludedExtensions = @('.pyc', '.pyo', '.tmp', '.log', '.xlsx', '.xls', '.zip', '.7z', '.rar',
    '.alk', '.adb', '.elk', '.edb', '.zw1', '.zw6', '.zw9', '.fn1', '.ema', '.emp', '.f18', '.sdb', '.pdb')
$prebuiltNames = @('EplanEngineering.DataPortalBridge.dll', 'EplanApiLauncher.exe',
    'EplanApiRuntime.dll', 'NativeLauncher.exe', 'ProductionMergeWorker.dll',
    'MergeOperations.dll', 'BackupActionOperations.dll')

$publicFrame = Get-AbsolutePath (Join-Path $source 'templates/frames/STANDARD_IEC_A4_LANDSCAPE.fn1')

function Copy-DeliveryEntry([IO.FileSystemInfo]$Item, [string]$Destination) {
    if ($Item.Attributes -band [IO.FileAttributes]::ReparsePoint) { return }
    if ($Item.Name -in $excludedNames -or
        ($Item.Extension -in $excludedExtensions -and $Item.FullName -ne $publicFrame) -or
        $Item.Name -like '*.local.*' -or $Item.Name -like '.env*' -or $Item.Name -like '.qa-*') { return }
    if ($Item.PSIsContainer) {
        [void][IO.Directory]::CreateDirectory($Destination)
        foreach ($child in Get-ChildItem -LiteralPath $Item.FullName -Force) {
            Copy-DeliveryEntry $child (Join-Path $Destination $child.Name)
        }
        return
    }
    if ($Item.Extension -in @('.dll', '.exe') -and
        ($Item.Name -notin $prebuiltNames -or
         (Split-Path -Parent $Item.FullName) -ne (Get-AbsolutePath (Join-Path $source 'runtime/prebuilt/eplan2027')))) { return }
    [IO.File]::Copy($Item.FullName, $Destination)
}

function Test-InstalledSkill([string]$Directory) {
    $metadata = Join-Path $Directory 'SKILL.md'
    return (Test-Path -LiteralPath $metadata -PathType Leaf) -and
        ((Get-Content -LiteralPath $metadata -Raw -Encoding UTF8) -match '(?m)^name:[ \t]*eplan-engineering[ \t]*\r?$')
}

function Get-PythonCommand {
    $python = Get-Command python -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($python) { return @{ Path = $python.Source; Flags = @('-B') } }
    $python = Get-Command py -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($python) { return @{ Path = $python.Source; Flags = @('-3', '-B') } }
    throw 'Install Python 3.10 or newer, then run the installer with -RunSetup.'
}

$targets = @()
foreach ($client in $selected) {
    $requestedPath = if ($TargetDir) { $TargetDir } else { Get-ClientPath $client }
    $destination = Get-AbsolutePath $requestedPath
    Assert-PlainTarget $destination
    $same = @($targets | Where-Object { $_.target -eq $destination })
    if ($same.Count) {
        $same[0].clients += $client
        continue
    }
    foreach ($other in $targets) {
        if ((Test-SameOrChild $other.target $destination) -or (Test-SameOrChild $destination $other.target)) {
            throw "Skill targets overlap: $destination and $($other.target)"
        }
    }
    $exists = Test-Path -LiteralPath $destination -PathType Container
    $action = if (-not $exists) { 'install' } elseif (-not $Force) { 'skip-existing' } else { 'replace' }
    if ($action -eq 'replace' -and -not (Test-InstalledSkill $destination) -and
        (Get-ChildItem -LiteralPath $destination -Force | Select-Object -First 1)) {
        throw "Refusing to replace a nonempty directory that is not an EPLAN skill: $destination"
    }
    $targets += [ordered]@{
        clients = @($client); target = $destination; action = $action
        configPath = Join-Path $destination $configRelative
        configStatus = $null; setupStatus = $null; backupPath = $null; error = $null
    }
}

if ($RunSetup -and -not $DryRun -and @($targets | Where-Object { $_.action -ne 'skip-existing' }).Count) {
    $python = Get-PythonCommand
    $pythonFlags = $python.Flags
}
$failed = $false
foreach ($entry in $targets) {
    if ($DryRun) { continue }
    try {
        if ($entry.action -ne 'skip-existing') {
            $parent = [IO.Path]::GetDirectoryName($entry.target)
            $label = $skillName + '-install-' + [Guid]::NewGuid().ToString('N')
            $transaction = Join-Path $parent $label
            $staged = Join-Path $transaction $skillName
            $previous = Join-Path $transaction 'previous'
            [void][IO.Directory]::CreateDirectory($staged)
            try {
                $publicEntries = @('SKILL.md', 'README.md', 'README_EN.md', 'LICENSE', 'CHANGELOG.md',
                    'CONTRIBUTING.md', 'SECURITY.md', 'requirements.txt', '.gitignore', '.gitattributes',
                    '.github', 'setup.ps1', 'install-skill.ps1', 'agents', 'catalog', 'references',
                    'rules', 'runtime', 'scripts', 'templates', 'tests', 'examples')
                foreach ($name in $publicEntries) {
                    $path = Join-Path $source $name
                    if (Test-Path -LiteralPath $path) {
                        Copy-DeliveryEntry (Get-Item -LiteralPath $path -Force) (Join-Path $staged $name)
                    }
                }
                [void][IO.Directory]::CreateDirectory((Join-Path $staged 'config'))
                $example = 'config/eplan-skill.config.example.json'
                Copy-DeliveryEntry (Get-Item -LiteralPath (Join-Path $source $example)) (Join-Path $staged $example)
                if (-not (Test-InstalledSkill $staged)) { throw 'Source is missing valid SKILL.md metadata.' }
                if (Test-Path -LiteralPath $entry.configPath -PathType Leaf) {
                    $localFile = Get-Item -LiteralPath $entry.configPath -Force
                    $localDir = Get-Item -LiteralPath $localFile.DirectoryName -Force
                    if (($localFile.Attributes -bor $localDir.Attributes) -band [IO.FileAttributes]::ReparsePoint) {
                        throw 'The existing local configuration or its parent is a reparse point.'
                    }
                    [IO.File]::Copy($localFile.FullName, (Join-Path $staged $configRelative))
                }

                Assert-PlainTarget $entry.target
                if ($entry.action -eq 'replace') { [IO.Directory]::Move($entry.target, $previous) }
                try {
                    [IO.Directory]::Move($staged, $entry.target)
                } catch {
                    if (Test-Path -LiteralPath $previous) { [IO.Directory]::Move($previous, $entry.target) }
                    throw
                }
                if (Test-Path -LiteralPath $previous) { $entry.backupPath = $previous }
            } finally {
                if (-not (Test-Path -LiteralPath $previous)) {
                    $resolved = (Resolve-Path -LiteralPath $transaction).ProviderPath
                    if ($resolved -eq $transaction -and [IO.Path]::GetDirectoryName($resolved) -eq $parent) {
                        Assert-PlainTarget $resolved
                        Remove-Item -LiteralPath $resolved -Recurse -Force
                    }
                } else {
                    $entry.backupPath = $previous
                }
            }
        }
        if (Test-Path -LiteralPath $entry.configPath -PathType Leaf) { $entry.configStatus = 'preserved' }
        if ($RunSetup -and $entry.action -ne 'skip-existing') {
            if (-not $entry.configStatus) {
                $init = Join-Path $entry.target 'scripts/init_local_config.py'
                $receipt = & $python.Path @pythonFlags $init --auto --output $entry.configPath
                if ($LASTEXITCODE -ne 0) { throw "Local configuration failed with exit code $LASTEXITCODE." }
                $config = ($receipt -join [Environment]::NewLine | ConvertFrom-Json).config
                $entry.configStatus = 'generated'
            } else {
                $config = Get-Content -LiteralPath $entry.configPath -Raw -Encoding UTF8 | ConvertFrom-Json
            }
            if (-not $config.eplanPlatformBin -or -not $config.eplanVariantBin) {
                $entry.setupStatus = 'skipped-no-matching-eplan'
                continue
            }
            $bootstrap = Join-Path $entry.target 'scripts/bootstrap_runtime.py'
            $receipt = & $python.Path @pythonFlags $bootstrap --config $entry.configPath --install-python-deps
            if ($LASTEXITCODE -ne 0) { throw "Runtime setup failed: $($receipt -join ' ')" }
            $entry.setupStatus = 'ready'
        }
    } catch {
        $entry.error = $_.Exception.Message
        $failed = $true
    }
}

[ordered]@{ source = $source; dryRun = [bool]$DryRun; runSetup = [bool]$RunSetup
    force = [bool]$Force; installations = $targets; passed = -not $failed } | ConvertTo-Json -Depth 6
if ($failed) { exit 1 }
