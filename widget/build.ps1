# Builds the Game Bar widget and registers it for the current user.
# Requires Visual Studio (Build Tools) with the UWP workload and Windows Developer Mode.
$ErrorActionPreference = 'Stop'
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$msbuild = & $vswhere -products * -requires Microsoft.VisualStudio.Workload.UniversalBuildTools, Microsoft.VisualStudio.Workload.Universal -requiresAny -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (-not $msbuild) { throw 'MSBuild with the UWP tools was not found.' }

$project = Join-Path $PSScriptRoot 'PcMonitor.Widget'
& $msbuild "$project\PcMonitor.Widget.csproj" /restore /p:Configuration=Release /p:Platform=x64 /nologo /v:minimal
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

# Register an unpacked copy of the final package: it contains the compiled native code.
$package = Get-ChildItem "$project\AppPackages" -Recurse -Filter 'PcMonitor.Widget_*.msix' | Sort-Object LastWriteTime | Select-Object -Last 1
$layout = Join-Path $project 'layout'
Get-AppxPackage PcMonitor.Widget | Remove-AppxPackage
if (Test-Path $layout) { Remove-Item $layout -Recurse -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory($package.FullName, $layout)
Add-AppxPackage -Register "$layout\AppxManifest.xml"
Get-AppxPackage PcMonitor.Widget | Select-Object PackageFamilyName, InstallLocation, Status
