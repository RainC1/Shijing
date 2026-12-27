param(
    [string]$Exe=(Join-Path $PSScriptRoot '..\发布\拾景.exe'),
    [string]$ModelRoot=(Join-Path $PSScriptRoot '..\发布\Shijing.OCR')
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$program=(Resolve-Path -LiteralPath $Exe).Path
$source=(Resolve-Path -LiteralPath $ModelRoot).Path
$lab=Join-Path ([IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\obj\qa'))) ('ocr-release-'+[guid]::NewGuid().ToString('N'))
$packFiles='detect.onnx','read.onnx','keys.txt','识别样图.png','LICENSE-2.0.txt','NOTICE.txt'

function Find-WordControl([string]$name,[switch]$AllowDisabled) {
    $query=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$name)
    $timer=[Diagnostics.Stopwatch]::StartNew()
    do {
        if($viewer.HasExited){throw 'Test process stopped unexpectedly'}
        $element=$window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$query)
        if($element -and ($AllowDisabled -or $element.Current.IsEnabled)){return $element}
        Start-Sleep -Milliseconds 80
    } while($timer.Elapsed.TotalSeconds -lt 30)
    throw ("Cannot find active control $name for $configuration")
}

function Invoke-WordControl([string]$name) {
    $element=Find-WordControl $name
    $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 160
}

function Assert-WordResult([string]$mode) {
    $radio=Find-WordControl $mode
    if(!$radio.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected){
        throw ("Wrong selected profile, expected $mode")
    }
    $field=Find-WordControl 'WordEditor'
    $result=$field.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -replace '\s',''
    if(!$result.Contains('753684') -or !$result.Contains('北门右侧自提柜')){
        throw ("Wrong demo recognition for $configuration / $mode")
    }
    Write-Output "PASS $configuration $mode sample contains correct code and address"
}

function Test-WordProfile([string]$configuration,[string[]]$packs,[switch]$Restart) {
    $dir=Join-Path $lab $configuration
    $path=Join-Path $dir '拾景.exe'
    if(!$Restart){
        $null=New-Item -ItemType Directory -Path $dir -Force
        Copy-Item -LiteralPath $program -Destination $path
        foreach($kind in $packs){
            $dest=Join-Path $dir ('Shijing.OCR\'+$kind)
            $null=New-Item -ItemType Directory -Path $dest -Force
            foreach($name in $packFiles){
                Copy-Item -LiteralPath (Join-Path $source ($kind+'\'+$name)) -Destination $dest
            }
        }
    }
    $viewer=Start-Process -FilePath $path -WindowStyle Hidden -WorkingDirectory $dir -PassThru
    try{
        $timer=[Diagnostics.Stopwatch]::StartNew()
        do {
            Start-Sleep -Milliseconds 100
            $viewer.Refresh()
            if($viewer.HasExited){throw 'No home window'}
        } while($viewer.MainWindowHandle -eq 0 -and $timer.Elapsed.TotalSeconds -lt 15)
        $window=[System.Windows.Automation.AutomationElement]::FromHandle($viewer.MainWindowHandle)
        if($window.Current.ProcessId -ne $viewer.Id){throw 'Unexpected process'}
        Invoke-WordControl 'Settings'
        Invoke-WordControl 'LibraryTab'
        Invoke-WordControl 'WordTry'
        foreach($kind in 'mobile','server'){
            $button=if($kind -eq 'mobile'){'WordMobile'}else{'WordAccurate'}
            $radio=Find-WordControl $button -AllowDisabled
            if($radio.Current.IsEnabled -ne ($packs -contains $kind)){throw ("Unexpected enabled profile $button")}
        }
        $null=Find-WordControl 'WordQuick'
        Write-Output "PASS $configuration correct profile availability"
        if($Restart -or $packs -notcontains 'mobile'){Assert-WordResult 'WordAccurate'}else{Assert-WordResult 'WordMobile'}
        if($Restart){
            Write-Output 'PASS preferred high accuracy mode restored on restart'
        }elseif($packs.Count -gt 1){
            $radio=Find-WordControl 'WordAccurate'
            $radio.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            Start-Sleep -Milliseconds 150
            Assert-WordResult 'WordAccurate'
            Invoke-WordControl 'WordDefault'
        }
        Invoke-WordControl 'WordClose'
    }finally{
        if(!$viewer.HasExited -and (!$viewer.CloseMainWindow() -or !$viewer.WaitForExit(10000))){
            throw 'Test process did not close normally'
        }
    }
    if((Get-ChildItem -LiteralPath $dir -File -Filter '*.sqlite3').Count -gt 0){throw 'Sample unexpectedly created a catalog or index'}
    Write-Output "PASS $configuration no database created by demo"
}

try {
    Test-WordProfile 'Mobile' @('mobile')
    Test-WordProfile 'Server' @('server')
    Test-WordProfile 'Both' @('mobile','server')
    Test-WordProfile 'Both' @('mobile','server') -Restart
}finally{
    # Delete only the copies made for this run, never the source package.
    foreach($configuration in 'Mobile','Server','Both'){
        $dir=Join-Path $lab $configuration
        if(![IO.Directory]::Exists($dir)){continue}
        foreach($kind in 'mobile','server'){
            $folder=Join-Path $dir ('Shijing.OCR\'+$kind)
            if(![IO.Directory]::Exists($folder)){continue}
            foreach($name in $packFiles){[IO.File]::Delete((Join-Path $folder $name))}
            if(![IO.Directory]::GetFileSystemEntries($folder).Length){[IO.Directory]::Delete($folder)}
        }
        foreach($name in '拾景.exe','Shijing.settings'){[IO.File]::Delete((Join-Path $dir $name))}
        foreach($item in (Join-Path $dir 'Shijing.OCR'),$dir){
            if([IO.Directory]::Exists($item) -and ![IO.Directory]::GetFileSystemEntries($item).Length){[IO.Directory]::Delete($item)}
        }
    }
    if([IO.Directory]::Exists($lab) -and ![IO.Directory]::GetFileSystemEntries($lab).Length){[IO.Directory]::Delete($lab)}
}
