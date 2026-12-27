param([switch]$WithModel,[switch]$Force,[string]$SourceDirectory,[switch]$WithOcr,[switch]$AllInOne)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$project=Split-Path -Parent $PSScriptRoot
$production=if($SourceDirectory){(Resolve-Path -LiteralPath $SourceDirectory).Path}else{Join-Path $project '发布'}
$exe=Get-Item -LiteralPath (Join-Path $production '拾景.exe')
$version=([Version]$exe.VersionInfo.FileVersion).ToString(2)
$manual=Join-Path $production '使用说明.txt'
if(!([IO.File]::ReadAllText($manual).StartsWith("拾景 $version"))){throw 'Manual and viewer version do not match.'}

function New-ViewerArchive([string]$suffix,[string[]]$files){
    $destination=Join-Path $project ("拾景-v"+$version+$suffix+"-Windows-x64.zip")
    $mode=if($Force){[IO.FileMode]::Create}else{[IO.FileMode]::CreateNew}
    $stream=[IO.File]::Open($destination,$mode,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try {
        $archive=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create,$true,[Text.Encoding]::UTF8)
        try{
            foreach($file in $files){
                $source=Join-Path $production $file
                $name=$file.Replace('\','/')
                $null=[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$source,$name,[IO.Compression.CompressionLevel]::Optimal)
            }
        } finally {$archive.Dispose()}
    } finally {$stream.Dispose()}

    $verify=[IO.Compression.ZipFile]::OpenRead($destination)
    try {
        if($verify.Entries.Count -ne $files.Count){throw 'Unexpected archive entry'}
        foreach($file in $files) {
            $name=$file.Replace('\','/')
            $entry=$verify.GetEntry($name)
            if(!$entry){throw ("Missing archive member "+$name)}
            $content=$entry.Open()
            try{
                $actual=(Get-FileHash -InputStream $content -Algorithm SHA256).Hash
                $original=(Get-FileHash -LiteralPath (Join-Path $production $file) -Algorithm SHA256).Hash
                if($actual -ne $original){throw ("Archive content mismatch "+$name)}
                Write-Output ("PASS ZIP "+$entry.FullName+" "+$entry.Length)
            }finally{$content.Dispose()}
        }
    }finally{$verify.Dispose()}
    Write-Output ("Verified "+$destination+" bytes="+(Get-Item -LiteralPath $destination).Length)
}
# Explicit allow list. Never copy personal preferences, marks, photos or caches.
$basic=@('拾景.exe','使用说明.txt','OFL.txt')
if(!$AllInOne){New-ViewerArchive '-Lite' $basic}
if($WithModel -or $AllInOne){
    $model=@('image.onnx','text.onnx','vocab.txt','LICENSE-2.0.txt','MIT-LICENSE.txt','NOTICE.txt') |
        ForEach-Object {Join-Path 'Shijing.Model' $_}
    if(!$AllInOne){New-ViewerArchive '' ($basic+$model)}
}
if($WithOcr -or $AllInOne){
    $ocr=@()
    foreach($flavor in 'Mobile','Server'){
        $folder=Join-Path 'Shijing.OCR' $flavor.ToLowerInvariant()
        $assets=@('detect.onnx','read.onnx','keys.txt','LICENSE-2.0.txt','NOTICE.txt','识别样图.png') |
            ForEach-Object {Join-Path $folder $_}
        if($AllInOne){$ocr+=$assets}
        else{New-ViewerArchive ('-OCR-'+$flavor) $assets}
    }
}
if($AllInOne){
    New-ViewerArchive '-全模型便携版' ($basic+$model+$ocr)
}
