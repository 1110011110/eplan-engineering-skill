[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$PlatformBin,
    [Parameter(Mandatory = $true)][string]$OutputDir,
    [string]$CompilerPath
)

$ErrorActionPreference = 'Stop'
$PlatformBin = (Resolve-Path -LiteralPath $PlatformBin).Path
$OutputDir = [System.IO.Path]::GetFullPath($OutputDir)
$null = [System.IO.Directory]::CreateDirectory($OutputDir)
if (-not $CompilerPath) {
    $CompilerPath = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $CompilerPath -PathType Leaf)) {
    throw "C# compiler was not found: $CompilerPath"
}

function Invoke-KitCompiler([string[]]$Arguments) {
    if ([IO.Path]::GetExtension($CompilerPath) -eq '.dll') {
        & dotnet $CompilerPath @Arguments
    } else {
        & $CompilerPath @Arguments
    }
    if ($LASTEXITCODE -ne 0) { throw "C# compiler exited with code $LASTEXITCODE" }
}

$flags = @('/nologo', '/noconfig', '/platform:x64', '/codepage:65001', '/optimize+', '/debug-', '/langversion:5')
# Legacy framework csc supports C# 5 and has no deterministic/pathmap switches.
# The release build can use Roslyn for deterministic binaries; both omit symbols.
$helpLines = if ([IO.Path]::GetExtension($CompilerPath) -eq '.dll') {
    & dotnet $CompilerPath /? 2>&1
} else {
    & $CompilerPath /? 2>&1
}
if ($helpLines -match '[-/]deterministic\b') {
    $flags += @('/deterministic', "/pathmap:$PSScriptRoot=/_/eplan-api-kit")
}

$references = foreach ($name in @('Baseu', 'DataModelu', 'Systemu', 'HEServicesu', 'MasterDatau', 'AFu')) {
    $dll = Join-Path $PlatformBin "Eplan.EplApi.$name.dll"
    if (-not (Test-Path -LiteralPath $dll -PathType Leaf)) { throw "EPLAN API assembly was not found: $dll" }
    "/reference:$dll"
}
$framework = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$frameworkRefs = foreach ($name in @('mscorlib', 'System', 'System.Core', 'System.Web.Extensions', 'System.Xml')) {
    "/reference:$(Join-Path $framework "$name.dll")"
}
$flags += @('/nostdlib+') + $frameworkRefs
$launcher = Join-Path $OutputDir 'EplanApiLauncher.exe'
$runtime = Join-Path $OutputDir 'EplanApiRuntime.dll'
$launcherArgs = $flags + @('/target:exe', "/out:$launcher", (Join-Path $PSScriptRoot 'EplanApiLauncher.cs'))
$sources = Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File |
    Where-Object Name -ne 'EplanApiLauncher.cs' | Sort-Object Name | ForEach-Object FullName
$runtimeArgs = $flags + $references + @('/target:library', "/out:$runtime") + $sources
Invoke-KitCompiler $launcherArgs
Invoke-KitCompiler $runtimeArgs
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'EplanApiLauncher.exe.config') -Destination $OutputDir -Force
Write-Output 'EPLAN API kit compiled successfully.'
