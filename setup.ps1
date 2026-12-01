[CmdletBinding()]
param(
    [switch]$Rebuild,
    [switch]$InstallPythonDeps,
    [switch]$WriteConfig,
    [switch]$DryRun,
    [string]$EplanVersion,
    [string]$PlatformBin,
    [string]$VariantBin,
    [string]$Config
)

$ErrorActionPreference = 'Stop'
$launcher = Get-Command python -ErrorAction SilentlyContinue
$pythonArgs = @()
if (-not $launcher) {
    $launcher = Get-Command py -ErrorAction SilentlyContinue
    if (-not $launcher) { throw 'Install Python 3.10 or newer and add it to PATH.' }
    $pythonArgs += '-3'
}
$pythonArgs += @('-B', (Join-Path $PSScriptRoot 'scripts/bootstrap_runtime.py'))
if ($Rebuild) { $pythonArgs += '--rebuild' }
if ($InstallPythonDeps) { $pythonArgs += '--install-python-deps' }
if ($WriteConfig) { $pythonArgs += '--write-config' }
if ($DryRun) { $pythonArgs += '--dry-run' }
if ($EplanVersion) { $pythonArgs += @('--eplan-version', $EplanVersion) }
if ($PlatformBin) { $pythonArgs += @('--platform-bin', $PlatformBin) }
if ($VariantBin) { $pythonArgs += @('--variant-bin', $VariantBin) }
if ($Config) { $pythonArgs += @('--config', $Config) }
& $launcher.Source @pythonArgs
exit $LASTEXITCODE
