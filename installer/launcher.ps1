<#
.SYNOPSIS
Puts the launcher in a published copy of the panel.

.DESCRIPTION
A pinned group starts TaskbarGroups.Background.exe. That used to be the panel's own
program, and is now a small native one that passes the click on to the panel already
loaded, without waiting for .NET to load (issue #37). Taking over the name is what makes
it work for groups that are already pinned.

So the panel's program is renamed to TaskbarGroups.Panel.exe, which it does not mind: an
.exe of .NET carries the name of the .dll it starts inside. The launcher then takes its
place. Used by installer/build.ps1 and packaging/store/msix.ps1.
#>
param(
    # The folder the panel was published to.
    [Parameter(Mandatory)] [string]$Panel
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '..\src\TaskbarGroups.Launcher\TaskbarGroups.Launcher.csproj'
$own = Join-Path $Panel 'TaskbarGroups.Background.exe'
$out = Join-Path ([IO.Path]::GetTempPath()) "tbgf-launcher-$([guid]::NewGuid().ToString('N').Substring(0, 8))"
$path = $env:PATH

try {
    # Where the linker's own script looks for vswhere.exe, which is not on the path.
    $env:PATH += ";$(Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer')"
    dotnet publish $project -c Release -r win-x64 -o $out -nologo -v q
    if ($LASTEXITCODE) { throw "dotnet publish of Launcher failed ($LASTEXITCODE)" }

    $launcher = Join-Path $out 'TaskbarGroups.Background.exe'
    # Native code has nothing beside it. If a .dll is there, it was not compiled ahead.
    if (Test-Path (Join-Path $out 'TaskbarGroups.Background.dll')) { throw 'The launcher did not come out as native code.' }

    Move-Item $own (Join-Path $Panel 'TaskbarGroups.Panel.exe') -Force
    Copy-Item $launcher $own
}
finally {
    $env:PATH = $path
    if (Test-Path $out) { Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue }
}
