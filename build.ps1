param([switch]$Test)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'Requires Windows .NET Framework 4.8 (64-bit).' }
$out = Join-Path $root 'bin'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$common = @('/nologo', '/utf8output', '/codepage:65001', '/optimize+', '/platform:x64', '/r:System.Core.dll', '/r:System.Web.Extensions.dll')
$core = @((Join-Path $root 'src\Models.cs'), (Join-Path $root 'src\PeImage.cs'), (Join-Path $root 'src\Engine.cs'), (Join-Path $root 'src\Texts.cs'), (Join-Path $root 'src\ObsRecords.cs'))
$refs = @('PresentationCore.dll','PresentationFramework.dll','WindowsBase.dll') | ForEach-Object { '/r:' + (Join-Path $framework "WPF\$_") }
& $compiler @common @refs '/r:System.Xaml.dll' '/r:System.Windows.Forms.dll' '/target:winexe' "/out:$out\PluginHarbor.exe" "/win32manifest:$root\src\app.manifest" "/resource:$root\src\MainWindow.xaml,MainWindow.xaml" @core (Join-Path $root 'src\AssemblyInfo.cs') (Join-Path $root 'src\App.cs')
if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
Copy-Item -LiteralPath (Join-Path $root 'src\App.config') -Destination (Join-Path $out 'PluginHarbor.exe.config') -Force
Write-Output "Built: $out\PluginHarbor.exe"
if ($Test) {
    & $compiler @common '/target:exe' "/out:$out\EngineTests.exe" @core (Join-Path $root 'tests\EngineTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
    & (Join-Path $out 'EngineTests.exe')
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}
