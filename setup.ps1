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

function Test-WindowsAppsPythonStub([string]$ExecutablePath) {
    return $ExecutablePath -match '(?i)[\\/]Microsoft[\\/]WindowsApps[\\/]python[^\\/]*\.exe$'
}

function Test-PythonVersionOk([string]$ExecutablePath, [string[]]$PrefixArgs) {
    $prevPref = $ErrorActionPreference
    $prevNative = $PSNativeCommandUseErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $PSNativeCommandUseErrorActionPreference = $false
        $probeArgs = @($PrefixArgs) + @('-c', 'import sys; raise SystemExit(0 if sys.version_info >= (3, 10) else 1)')
        & $ExecutablePath @probeArgs *> $null
        return ($LASTEXITCODE -eq 0)
    } catch {
        return $false
    } finally {
        $ErrorActionPreference = $prevPref
        $PSNativeCommandUseErrorActionPreference = $prevNative
    }
}

function Get-PythonCommand {
    $specs = @(
        @{ Name = 'python'; Prefix = @() }
        @{ Name = 'python3'; Prefix = @() }
        @{ Name = 'py'; Prefix = @('-3') }
    )
    foreach ($spec in $specs) {
        $candidates = @(Get-Command $spec.Name -All -CommandType Application -ErrorAction SilentlyContinue)
        foreach ($cmd in $candidates) {
            $exe = $cmd.Source
            if (-not $exe -or (Test-WindowsAppsPythonStub $exe)) { continue }
            if (Test-PythonVersionOk $exe $spec.Prefix) {
                return @{ Path = $exe; Prefix = $spec.Prefix }
            }
        }
    }
    throw 'Install Python 3.10 or newer (not the Microsoft Store WindowsApps stub) and add it to PATH.'
}

$python = Get-PythonCommand
$pythonArgs = @($python.Prefix) + @('-B', (Join-Path $PSScriptRoot 'scripts/bootstrap_runtime.py'))
if ($Rebuild) { $pythonArgs += '--rebuild' }
if ($InstallPythonDeps) { $pythonArgs += '--install-python-deps' }
if ($WriteConfig) { $pythonArgs += '--write-config' }
if ($DryRun) { $pythonArgs += '--dry-run' }
if ($EplanVersion) { $pythonArgs += @('--eplan-version', $EplanVersion) }
if ($PlatformBin) { $pythonArgs += @('--platform-bin', $PlatformBin) }
if ($VariantBin) { $pythonArgs += @('--variant-bin', $VariantBin) }
if ($Config) { $pythonArgs += @('--config', $Config) }
$prevPref = $ErrorActionPreference
$prevNative = $PSNativeCommandUseErrorActionPreference
try {
    $ErrorActionPreference = 'Continue'
    $PSNativeCommandUseErrorActionPreference = $false
    & $python.Path @pythonArgs
    $exitCode = $LASTEXITCODE
} finally {
    $ErrorActionPreference = $prevPref
    $PSNativeCommandUseErrorActionPreference = $prevNative
}
exit $exitCode
