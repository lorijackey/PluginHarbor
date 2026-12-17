# Run from the repository root in Windows PowerShell 5.1 or PowerShell 7.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$repo = $PSScriptRoot
$outDir = Join-Path $repo 'dist'
$version = '0.2.0-beta.1'
$base = "PluginHarbor-$version"
$sourceFiles = @(
  '.gitattributes', '.gitignore', '.github/ISSUE_TEMPLATE/bug_report.md',
  'README.md','README.zh-CN.md','CHANGELOG.md','CONTRIBUTING.md','SECURITY.md',
  'LICENSE','QUICKSTART.txt','PluginHarbor.csproj','build.ps1','package.ps1',
  'docs/preview-en.png','docs/preview-zh-CN.png',
  'src/App.config','src/App.cs','src/app.manifest','src/AssemblyInfo.cs','src/Engine.cs',
  'src/MainWindow.xaml','src/Models.cs','src/ObsRecords.cs','src/PeImage.cs','src/Texts.cs',
  'tests/EngineTests.cs'
)
$binaryFiles = @('bin/PluginHarbor.exe','bin/PluginHarbor.exe.config','LICENSE','QUICKSTART.txt')
function New-ProjectArchive([string]$Name, [string[]]$Entries, [bool]$Flatten) {
  $target = Join-Path $outDir "$Name.zip"
  $tempFile = Join-Path $outDir ([Guid]::NewGuid().ToString('N') + '.tmp')
  $archive = [IO.Compression.ZipFile]::Open($tempFile, [IO.Compression.ZipArchiveMode]::Create)
  try {
    foreach ($item in $Entries) {
      $file = Get-Item -LiteralPath (Join-Path $repo $item) -Force
      if ($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Unexpected file: $item" }
      $entry = if ($Flatten) { $file.Name } else { $item }
      [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$file.FullName,"$Name/$entry",[IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
  } finally { $archive.Dispose() }
  Move-Item -LiteralPath $tempFile -Destination $target -Force
  Get-Item -LiteralPath $target
}
& (Join-Path $repo 'build.ps1')
$exe = Get-Item -LiteralPath (Join-Path $repo 'bin/PluginHarbor.exe')
if ($exe.VersionInfo.ProductVersion -ne $version) { throw 'Update the release version in src/AssemblyInfo.cs and package.ps1 together.' }
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$win = New-ProjectArchive "$base-win-x64" $binaryFiles $true
$source = New-ProjectArchive "$base-source" $sourceFiles $false
$lines = foreach ($item in @($win,$source)) {
  $hash = Get-FileHash -Algorithm SHA256 -LiteralPath $item.FullName
  $hash.Hash.ToLowerInvariant() + '  ' + $item.Name
}
[IO.File]::WriteAllLines((Join-Path $outDir 'SHA256SUMS.txt'),[string[]]$lines,[Text.Encoding]::ASCII)
$lines
