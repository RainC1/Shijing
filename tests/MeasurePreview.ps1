param([string]$Exe=(Join-Path $PSScriptRoot '..\发布\拾景.exe'))
$ErrorActionPreference='Stop'
# Use desktop Windows PowerShell to load WPF and the two Framework builds.
Add-Type -AssemblyName PresentationCore,PresentationFramework,WindowsBase,System.IO.Compression.FileSystem
$project=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$oldZip=[IO.Compression.ZipFile]::OpenRead((Join-Path $project '拾景-v0.9-Lite-Windows-x64.zip'))
try{
    $exeStream=$oldZip.GetEntry('拾景.exe').Open()
    $data=[IO.MemoryStream]::new()
    try{
        $exeStream.CopyTo($data)
        $data.Position=0
        if((Get-FileHash -InputStream $data -Algorithm SHA256).Hash -ne '8BA4A22D94F48A82116AA2E5CA4CC16E0A49696BBC80AFD6A3321576FA9A5749'){throw 'Unexpected v0.9 input'}
        $old=[Reflection.Assembly]::Load($data.ToArray())
    }finally{$exeStream.Dispose();$data.Dispose()}
}finally{$oldZip.Dispose()}
$current=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Exe).Path))
if($current.GetName().Version.ToString() -ne '1.0.0.0'){throw 'Expected v1.0'}
$flags=[Reflection.BindingFlags]'NonPublic,Static'
$before=[int]$old.GetType('Shijing.Viewer').GetField('PreviewSize',$flags).GetRawConstantValue()
$after=[int]$current.GetType('Shijing.Viewer').GetMethod('DisplayEdge',$flags).Invoke($null,[object[]]@([double]1198,[double]602,[double]1))
$decoders=@($old.GetType('Shijing.ImageDecoder').GetMethod('Load',$flags),$current.GetType('Shijing.ImageDecoder').GetMethod('Load',$flags))
$bounds=@($before,$after)
$totals=@([long]0,[long]0)
$folder=Join-Path $env:WINDIR 'Web\Wallpaper\ThemeC'
$images=Get-ChildItem -LiteralPath $folder -File -Filter '*.jpg'|Sort-Object Name
if($images.Count -lt 4){throw 'Missing test wallpapers'}
foreach($inputFile in $images){
    $widths=@()
    for($i=0;$i -lt 2;$i++){
        $loaded=$decoders[$i].Invoke($null,[object[]]@([string]$inputFile.FullName,[int]$bounds[$i]))
        $widths+=($loaded.Bitmap.PixelWidth.ToString()+'x'+$loaded.Bitmap.PixelHeight)
        $totals[$i]+=$loaded.Bytes
        if($i -eq 0){$width=$loaded.Width;$height=$loaded.Height}
        if($loaded.Width -ne $width -or $loaded.Height -ne $height){throw 'Native dimensions changed'}
        $required=[Math]::Min([double]1,[Math]::Min(1176.0/$width,580.0/$height))
        if($loaded.Bitmap.PixelWidth -lt $width*$required-1 -or $loaded.Bitmap.PixelHeight -lt $height*$required-1){throw 'Preview is undersized'}
    }
    Write-Output ("PASS {0} native {1}x{2} v0.9 {3} v1.0 {4}" -f $inputFile.Name,$width,$height,$widths[0],$widths[1])
}
Write-Output "Preview buffers for $($images.Count) test wallpapers, 1200x790 window, 100% Windows display scaling."
Write-Output ("v0.9 {0} bytes, v1.0 {1} bytes, reduction {2:N1}%" -f $totals[0],$totals[1],((1-$totals[1]/$totals[0])*100))
Write-Output "This measures the decoder's cached pixel byte estimate, not process memory or end-to-end timing."
