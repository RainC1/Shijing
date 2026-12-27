param([string]$OutputDirectory="发布", [switch]$TestBuild)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc=Join-Path $fx 'csc.exe'
if (!(Test-Path -LiteralPath $csc)) { throw 'The desktop .NET Framework compiler is required on this Windows machine.' }
$refs=@('System.dll','System.Core.dll','System.Xml.dll','System.Drawing.dll','System.Xaml.dll','System.Windows.Forms.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll','WPF\WindowsBase.dll') | ForEach-Object { '/reference:'+(Join-Path $fx $_) }
$meta=Join-Path $env:WINDIR 'System32\WinMetadata'
$refs+="/reference:$fx\System.IO.Compression.dll"
$runtime=Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL\System.Runtime\v4.0_4.0.0.0__b03f5f7f11d50a3a\System.Runtime.dll'
$refs+=@("/reference:$runtime","/reference:$fx\System.Runtime.WindowsRuntime.dll","/reference:$meta\Windows.AI.winmd","/reference:$meta\Windows.Foundation.winmd")
$refs+=@('Media','Graphics','Storage','Globalization') | ForEach-Object { "/reference:$meta\Windows.$_.winmd" }
$out=New-Item -ItemType Directory -Force -Path $OutputDirectory
$build=New-Item -ItemType Directory -Force -Path 'obj'
$ico=Join-Path $build.FullName 'app.ico'
& $csc /nologo /optimize+ /target:exe /out:obj\IconGen.exe /r:System.Drawing.dll tools\IconGen.cs
if ($LASTEXITCODE) { throw 'Cannot build icon generator' }
& .\obj\IconGen.exe $ico
if ($LASTEXITCODE) { throw 'Cannot generate icons' }
$files=@(Get-ChildItem -LiteralPath 'src' -Filter '*.cs' | ForEach-Object { $_.FullName })
$flags=@('/nologo','/target:winexe','/optimize+','/platform:x64','/warn:4','/codepage:65001','/langversion:5','/win32icon:obj\app.ico','/win32manifest:src\app.manifest','/resource:src\Main.xaml,Main.xaml','/resource:obj\app.ico,Logo.ico')
if ($TestBuild) {
    $readerFiles=@('src\ReaderBook.cs','src\ReaderLayout.cs','src\ReadingHistory.cs','tests\ReaderFixtures.cs')
    $smartFiles=@('src\LocalOcr.cs','src\SqliteRows.cs','src\IndexedFolder.cs','src\SearchIndex.cs','src\SmartSearch.cs','tests\SmartFixtures.cs')
    foreach ($test in @('CatalogTests','DecoderTests','GifTests','ComparisonTests','LibraryTests','SearchTests','SemanticTests','ReaderTests','SmartTests','FolderTests')) {
        $target=Join-Path $out ($test+'.exe')
        $extra=if ($test -eq 'ReaderTests') { $readerFiles } elseif ($test -eq 'SmartTests') { $smartFiles } elseif ($test -eq 'FolderTests') { $readerFiles+@('src\SqliteRows.cs','src\FolderHistory.cs') } else { @() }
        if ($test -eq 'LibraryTests') { $extra=@('src\SqliteRows.cs','src\PhotoCollections.cs','tests\CollectionTests.cs') }
        & $csc /nologo /target:exe /platform:x64 /codepage:65001 /langversion:5 /optimize+ @refs "/out:$target" src\ImageDecoder.cs src\PhotoCatalog.cs src\GifPlayback.cs src\CompareGeometry.cs src\GalleryLayout.cs src\PhotoMarks.cs src\VisualFeatures.cs src\VersionIndex.cs src\PhotoSearch.cs src\ChineseTokenizer.cs src\WindowsClip.cs src\ContentSearch.cs @extra "tests\$test.cs"
        if ($LASTEXITCODE) { throw "$test failed to compile" }
    }
    $files+=@(Get-ChildItem -LiteralPath 'tests' -Filter '*Smoke.cs' | ForEach-Object { $_.FullName })
    $files+=@('tests\ReaderFixtures.cs','tests\ReaderSample.cs','tests\SmartFixtures.cs','tests\OcrFixtures.cs')
    $flags+='/define:SELFTEST'
    $exe=Join-Path $out 'Smoke.exe'
} else {
    $exe=Join-Path $out (([string][char]0x62FE)+[char]0x666F+'.exe')
}
# WPF resolves pack://application font URIs from <assembly>.g.resources.
# Keep the complete, unmodified OFL face private to the application.
$asset=Join-Path $PSScriptRoot 'assets\LXGW975Yuan'
$font=Join-Path $asset 'LXGW975YuanSC-400W.ttf'
$license=Join-Path $asset 'OFL.txt'
if((Get-FileHash -Algorithm SHA256 -LiteralPath $font).Hash -ne 'D14F5A453A221525F0DB4887412712CBC03A84D0DC44CE2D22D51D1C136ED9A1' -or
   (Get-FileHash -Algorithm SHA256 -LiteralPath $license).Hash -ne 'E9C4C62582807C250061E07EDE99F4C0C7E1A7D536E621EC68D049F1F7EE0D81'){
    throw 'Unexpected font or license. Verify assets/LXGW975Yuan before packaging.'
}
$name=[IO.Path]::GetFileNameWithoutExtension($exe)+'.g.resources'
$res=Join-Path $build.FullName $name
$writer=[Resources.ResourceWriter]::new($res)
try {
    $writer.AddResource('fonts/lxgw975yuansc-400w.ttf',[IO.File]::OpenRead($font),$true)
    $writer.AddResource('fonts/ofl.txt',[IO.File]::OpenRead($license),$true)
} finally { $writer.Dispose() }
$flags+="/resource:$res,$name"
Copy-Item -LiteralPath $license -Destination (Join-Path $out 'OFL.txt') -Force
& $csc @flags @refs "/out:$exe" @files
if ($LASTEXITCODE) { throw 'Build failed' }
if (!$TestBuild) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'docs\使用说明.txt') -Destination (Join-Path $out '使用说明.txt') -Force
}
Write-Output $exe
