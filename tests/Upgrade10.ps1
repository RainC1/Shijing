param([string]$Exe=(Join-Path $PSScriptRoot '..\发布\拾景.exe'))
$ErrorActionPreference='Stop'
$project=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$exeFile=(Resolve-Path -LiteralPath $Exe).Path
$version=(Get-Item -LiteralPath $exeFile).VersionInfo.FileVersion
if($version -notin '1.0.0.0','1.1.0.0','1.2.0.0'){throw 'Expected v1.0 to v1.2'}
$hasAppearance=$version -ne '1.0.0.0'
$hasWords=$version -eq '1.2.0.0'
$previous=if($hasWords){'1.1'}elseif($hasAppearance){'1.0'}else{'0.9'}
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.IO.Compression.FileSystem
function Wait-ViewerCaption([string]$part) {
    $watch=[Diagnostics.Stopwatch]::StartNew()
    do {
        $process.Refresh()
        if($process.HasExited){throw 'Viewer exited unexpectedly'}
        if($process.MainWindowTitle.Contains($part)){Write-Output ('PASS '+$process.MainWindowTitle);return}
        Start-Sleep -Milliseconds 50
    } while($watch.ElapsedMilliseconds -lt 7000)
    throw ('Window title mismatch: '+$process.MainWindowTitle+' expected '+$part)
}
function Find-ViewerControl([string]$name) {
    $query=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$name)
    $watch=[Diagnostics.Stopwatch]::StartNew()
    do {
        $control=$window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$query)
        if($control -and $control.Current.IsEnabled){return $control}
        Start-Sleep -Milliseconds 60
    } while($watch.ElapsedMilliseconds -lt 5000)
    throw ('Viewer control unavailable: '+$name)
}
function Invoke-ViewerControl([string]$name) {
    $button=Find-ViewerControl $name
    $pattern=$button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $pattern.Invoke()
    Start-Sleep -Milliseconds 140
}

function Check-BookProgress([string]$page){
    $entry=(Find-ViewerControl 'ReaderNumber').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $watch=[Diagnostics.Stopwatch]::StartNew()
    do{
        if($entry.Current.Value -eq $page){Write-Output ('PASS book restored page '+$page);return}
        Start-Sleep -Milliseconds 90
    }while($watch.ElapsedMilliseconds -lt 4800)
    throw ('Unexpected book page '+$entry.Current.Value)
}
$root=(New-Item -Path (Join-Path $project 'obj\qa') -ItemType Directory -Force).FullName
if([IO.Path]::GetFullPath($root) -ne [IO.Path]::GetFullPath((Join-Path $project 'obj\qa'))){throw 'Unexpected test root'}
$dir=(New-Item -ItemType Directory -Path (Join-Path $root ('upgrade-'+[Guid]::NewGuid().ToString('N')))).FullName
$old=Join-Path $dir 'previous.exe'
$new=Join-Path $dir 'updated.exe'
$book=(Resolve-Path -LiteralPath (Join-Path $project '月光邮局.cbz')).Path
$photo=Join-Path $env:WINDIR 'Web\Wallpaper\ThemeC\img30.jpg'
$hash=(Get-FileHash -LiteralPath $book).Hash
$zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath (Join-Path $project ('拾景-v'+$previous+'-Lite-Windows-x64.zip'))).Path)
try{[IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('拾景.exe'),$old)}finally{$zip.Dispose()}
Copy-Item -LiteralPath $exeFile -Destination $new
$expected=if($hasWords){'403C5E63038BB54FE3AE174E7617B7E292FBE331D703D634DB9EEA31F1DF68B3'}elseif($hasAppearance){'833811244E47DF43BDE9B1B9217E72E78611687C49026459C8B4A957FB5EED4A'}else{'8BA4A22D94F48A82116AA2E5CA4CC16E0A49696BBC80AFD6A3321576FA9A5749'}
if((Get-FileHash -LiteralPath $old).Hash -ne $expected){throw 'Unexpected legacy exe'}
if((Get-Item -LiteralPath $new).VersionInfo.FileVersion -ne $version){throw 'Wrong target release'}
foreach($phase in 1,2,3){
    if($phase -eq 1){$process=Start-Process -FilePath $old -ArgumentList ('"'+$photo+'"') -WindowStyle Hidden -PassThru}
    else{$process=Start-Process -FilePath $new -WindowStyle Hidden -PassThru}
    try{
        if($phase -eq 1){Wait-ViewerCaption 'img30.jpg'}else{Wait-ViewerCaption '拾景'}
        $window=[System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        if($window.Current.ProcessId -ne $process.Id){throw 'Wrong probe window'}
        if($phase -eq 1){
            Invoke-ViewerControl 'Settings'
            $browse=(Find-ViewerControl 'WheelBrowse').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
            $browse.Select()
            Start-Sleep -Milliseconds 100
            if(!$browse.Current.IsSelected){throw 'Could not set legacy wheel behavior'}
            if($hasAppearance){
                foreach($id in 'Step40','Power8'){
                    $item=(Find-ViewerControl $id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
                    $item.Select();Start-Sleep -Milliseconds 90
                }
            }
            if($hasWords){
                Invoke-ViewerControl 'AppearanceTab'
                foreach($id in 'FaceRound','UseMosaicCover'){
                    $item=(Find-ViewerControl $id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
                    $item.Select();Start-Sleep -Milliseconds 130
                }
            }
            Invoke-ViewerControl 'Done'
            Invoke-ViewerControl 'MarkButton'
            if(!(Find-ViewerControl 'MarkButton').Current.Name.Contains('取消收藏')){throw 'Failed to mark legacy photo'}
            Invoke-ViewerControl 'QuickButton'
            Invoke-ViewerControl 'MenuOrganize'
            Invoke-ViewerControl 'EditTag'
            $entry=(Find-ViewerControl 'GroupName').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
            $entry.SetValue('旧版标签')
            Invoke-ViewerControl 'NewGroup'
            Invoke-ViewerControl 'SaveGroups'
            Invoke-ViewerControl 'Gallery'
            if($hasWords){
                Invoke-ViewerControl 'ShelfOptions0'
                Invoke-ViewerControl 'AlbumPin'
            }else{Invoke-ViewerControl 'PinShelf0'}
            Invoke-ViewerControl 'GoHome'
            Invoke-ViewerControl 'Folder'
            $field=(Find-ViewerControl 'FolderPath').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
            $field.SetValue('"'+$book+'"')
            Invoke-ViewerControl 'SubmitFolder'
            Wait-ViewerCaption '月光邮局.cbz'
            Invoke-ViewerControl 'ReaderNext'
            Check-BookProgress '2'
            Invoke-ViewerControl 'ReaderMark'
            Write-Output ("PASS original v"+$previous+" created a pinned album, comic and bookmark in temporary database")
        }else{
            if($process.MainWindowTitle -ne '拾景'){throw 'Startup leaked a photo'}
            $null=Find-ViewerControl 'WelcomeBooks'
            if((Find-ViewerControl 'StayOnTop').Current.Name -ne '窗口置顶'){throw 'Pin setting leaked between processes'}
            Invoke-ViewerControl 'Settings'
            Invoke-ViewerControl 'FeelTab'
            $feel=@('WheelBrowse',$(if($phase -eq 2){'Mat0'}else{'Mat1'}))
            if($hasAppearance){$feel+=@('Step40','Power8')}else{$feel+=@('Step20','Power2')}
            foreach($pref in $feel){
                $toggle=(Find-ViewerControl $pref).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
                if(!$toggle.Current.IsSelected){throw ('Mixed version setting not restored '+$pref)}
            }
            if($hasAppearance){
                Invoke-ViewerControl 'AppearanceTab'
                $expect=if($phase -eq 2 -and $hasWords){@('FaceRound','UseMosaicCover')}elseif($phase -eq 2){@('FaceSans','UseLargeCover')}else{@('FaceSerif','UseMosaicCover')}
                foreach($id in $expect){
                    $item=(Find-ViewerControl $id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
                    if(!$item.Current.IsSelected){throw ("Wrong appearance on restart "+$id)}
                }
                if($phase -eq 2){
                    foreach($id in 'FaceSerif','UseMosaicCover'){
                        $item=(Find-ViewerControl $id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
                        $item.Select();Start-Sleep -Milliseconds 150
                    }
                }
                Write-Output 'PASS v1.1 appearance on migration and restart'
            }
            Invoke-ViewerControl 'Done'
            Write-Output 'PASS original wheel setting, zoom, lens and window pin behavior'
            if($phase -eq 2){Invoke-ViewerControl 'StayOnTop'}
            Invoke-ViewerControl 'Gallery'
            if(!(Find-ViewerControl 'OpenShelf0').Current.Name.Contains('ThemeC')){throw 'Missing album'}
            if($hasAppearance){
                Invoke-ViewerControl 'ShelfOptions0'
                if(!(Find-ViewerControl 'AlbumPin').Current.Name.Contains('取消置顶')){throw 'Missing imported pin'}
                if(!(Find-ViewerControl 'AlbumTree').Current.Name.Contains('包含子文件夹')){throw 'Legacy album scope changed'}
                Invoke-ViewerControl 'OpenThisAlbum'
                $null=Find-ViewerControl 'GalleryAlbums'
                Invoke-ViewerControl 'GalleryAlbums'
            }else{
                if(!(Find-ViewerControl 'PinShelf0').Current.Name.Contains('取消置顶')){throw 'Missing imported pin'}
                if(!(Find-ViewerControl 'ChildrenShelf0').Current.Name.Contains('包含子文件夹')){throw 'Legacy album scope changed'}
            }
            Invoke-ViewerControl 'ResumeShelf0'
            Wait-ViewerCaption 'img30.jpg'
            if(!(Find-ViewerControl 'MarkButton').Current.Name.Contains('取消收藏')){throw 'Failed to load legacy favorite'}
            if($phase -eq 2){Invoke-ViewerControl 'AlphaButton'}
            Invoke-ViewerControl 'QuickButton'
            if($hasWords){
                $null=Find-ViewerControl 'ReadWords'
                $null=Find-ViewerControl 'CopyWords'
                Write-Output 'PASS new OCR panel and legacy direct copy remain available together'
            }
            Invoke-ViewerControl 'MenuOrganize'
            Invoke-ViewerControl 'EditTag'
            $legacy=(Find-ViewerControl 'GroupChoice0').Current.Name
            if(!$legacy.Contains('旧版标签') -or !$legacy.Contains('已加入')){throw 'Old tag membership not preserved'}
            Write-Output 'PASS existing tag survives both launches'
            Invoke-ViewerControl 'EditFavorite'
            if($phase -eq 2){
                $name=(Find-ViewerControl 'GroupName').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
                $name.SetValue('旧版精选')
                Invoke-ViewerControl 'NewGroup'
                Invoke-ViewerControl 'SaveGroups'
                Write-Output 'PASS legacy favorite can be grouped'
            }else{
                if(!(Find-ViewerControl 'GroupChoice0').Current.Name.Contains('已加入')){throw 'Classification not restored'}
                Invoke-ViewerControl 'CancelGroups'
                Write-Output 'PASS legacy favorite retains new membership after restart'
            }
            Invoke-ViewerControl 'GoHome'
            Invoke-ViewerControl 'WelcomeBooks'
            Invoke-ViewerControl 'OpenShelf0'
            Wait-ViewerCaption '月光邮局.cbz'
            Check-BookProgress '2'
            Invoke-ViewerControl 'ReaderContents'
            Invoke-ViewerControl 'ReaderMarks'
            $null=Find-ViewerControl 'ReadingPage2'
            Write-Output ('PASS preserved image, pin, reading page and bookmark in new process '+($phase-1))
        }
    }finally{
        $process.Refresh()
        if(!$process.HasExited -and (!$process.CloseMainWindow() -or !$process.WaitForExit(7000))){throw 'Test process still active'}
    }
}
if($hash -ne (Get-FileHash -LiteralPath $book).Hash){throw 'Comic changed'}
if(![IO.Path]::GetFullPath($dir).StartsWith($root+'\upgrade-',[StringComparison]::OrdinalIgnoreCase)){throw 'Unexpected target'}
$testFiles=Get-ChildItem -LiteralPath $dir -Force
if($testFiles.Count -ne 7 -or ($testFiles|Where-Object {$_.Name -notin @('previous.exe','updated.exe','Shijing.settings','Shijing.locations.sqlite3','Shijing.reading.sqlite3','Shijing.thumbnails.sqlite3','Shijing.library.sqlite3') -or $_.PSIsContainer -or ($_.Attributes -band [IO.FileAttributes]::ReparsePoint)})){throw 'Unexpected test files'}
foreach($temp in $testFiles){[IO.File]::Delete($temp.FullName)}
[IO.Directory]::Delete($dir)
Write-Output 'PASS original comic unchanged and temporary copies removed'
