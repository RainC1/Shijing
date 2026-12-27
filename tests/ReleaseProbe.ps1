param([Parameter(Mandatory=$true)][string]$Exe,[Parameter(Mandatory=$true)][string]$Sample,
    [switch]$ExpectContent,[string]$ReaderSample,[string]$SmartSample)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$exeFile=(Resolve-Path -LiteralPath $Exe).Path
$image=(Resolve-Path -LiteralPath $Sample).Path
$folder=Join-Path $env:WINDIR 'Web\Wallpaper\ThemeC'
$current=Get-ChildItem -LiteralPath $folder -Filter '*.jpg' | Sort-Object Name
if($current.Count -lt 4){throw 'This test needs the four Windows ThemeC wallpapers.'}
$oldHash=(Get-FileHash -LiteralPath $image).Hash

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
    $line=(Get-PSCallStack | Select-Object -Skip 2 -First 1).ScriptLineNumber
    $process.Refresh()
    throw ("Viewer control unavailable: $name at line $line, window "+$process.MainWindowTitle)
}
function Invoke-ViewerControl([string]$name) {
    $button=Find-ViewerControl $name
    $pattern=$button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $pattern.Invoke()
    Start-Sleep -Milliseconds 140
}
function Open-ViewerShelfMenu([string]$firstCommand) {
    # A shelf can rebuild when WPF regains activation. Wait for the same
    # visible anchor in two samples before invoking its asynchronous peer.
    $watch=[Diagnostics.Stopwatch]::StartNew()
    do {
        $first=Find-ViewerControl 'ShelfOptions0'
        $id=$first.GetRuntimeId() -join '.'
        Start-Sleep -Milliseconds 90
        $next=Find-ViewerControl 'ShelfOptions0'
        if(!$next.Current.IsOffscreen -and $id -eq ($next.GetRuntimeId() -join '.')){
            $next.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            $null=Find-ViewerControl $firstCommand
            return
        }
    } while($watch.ElapsedMilliseconds -lt 5000)
    throw 'The shelf did not finish laying out its first menu button.'
}
function Set-ViewerCollection([string]$name) {
    Invoke-ViewerControl 'Settings'
    Invoke-ViewerControl 'LibraryTab'
    $item=Find-ViewerControl $name
    $pattern=$item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
    $pattern.Select()
    Start-Sleep -Milliseconds 120
    if(!$pattern.Current.IsSelected){throw ('Collection setting did not stick: '+$name)}
    Invoke-ViewerControl 'Done'
}
function Wait-ViewerMatches([int]$count) {
    $query=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'GalleryImage')
    $watch=[Diagnostics.Stopwatch]::StartNew()
    do {
        $all=$window.FindAll([System.Windows.Automation.TreeScope]::Descendants,$query)
        if($all.Count -eq $count) {
            $labels=@()
            foreach($item in $all){$labels+=$item.Current.Name}
            Write-Output ('PASS result tiles '+($labels -join ' / '))
            return
        }
        Start-Sleep -Milliseconds 90
    } while($watch.ElapsedMilliseconds -lt 12000)
    throw ('Photo count mismatch: '+$all.Count+' expected '+$count)
}

# Album links are saved on every successful folder visit. Launch only
# private copies, even when the input executable is an installed viewer.
$qa=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\obj\qa'))
$work=(New-Item -ItemType Directory -Path (Join-Path $qa ('viewer-probe-'+[Guid]::NewGuid().ToString('N')))).FullName
$testExe=Join-Path $work ([IO.Path]::GetFileName($exeFile))
$locations=Join-Path $work 'Shijing.locations.sqlite3'
$thumbnails=Join-Path $work 'Shijing.thumbnails.sqlite3'
$settings=Join-Path $work 'Shijing.settings'
$sampleAlbum=(New-Item -ItemType Directory -Path (Join-Path $work 'Sample album')).FullName
$originalImage=$image
$image=Join-Path $sampleAlbum ([IO.Path]::GetFileName($image))
$copies=@{$testExe=$exeFile;$image=$originalImage}
if($ExpectContent){
    $model=(New-Item -ItemType Directory -Path (Join-Path $work 'Shijing.Model')).FullName
    $sourceModel=Join-Path (Split-Path -Parent $exeFile) 'Shijing.Model'
    foreach($name in @('text.onnx','image.onnx','vocab.txt')){
        $copies[(Join-Path $model $name)]=(Join-Path $sourceModel $name)
    }
}
foreach($file in $copies.Keys){Copy-Item -LiteralPath $copies[$file] -Destination $file}
$process=Start-Process -FilePath $testExe -ArgumentList ('"'+$image+'"') -WindowStyle Hidden -PassThru
try {
    Wait-ViewerCaption ([IO.Path]::GetFileName($image))
    $window=[System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    if($window.Current.ProcessId -ne $process.Id){throw 'Unexpected window'}
    if([System.Diagnostics.FileVersionInfo]::GetVersionInfo($testExe).FileVersion -ne '1.2.0.0'){throw 'Unexpected release version'}
    $pinName=(Find-ViewerControl 'StayOnTop').Current.Name
    Invoke-ViewerControl 'StayOnTop'
    if((Find-ViewerControl 'StayOnTop').Current.Name -eq $pinName){throw 'Pin state did not change'}
    Invoke-ViewerControl 'StayOnTop'
    if((Find-ViewerControl 'StayOnTop').Current.Name -ne $pinName){throw 'Pin did not reset'}
    Write-Output 'PASS window pin toggles in release viewer'
    $magnifier=(Find-ViewerControl 'Lens').Current.Name
    Invoke-ViewerControl 'Lens'
    if((Find-ViewerControl 'Lens').Current.Name -eq $magnifier){throw 'Lens did not activate'}
    Invoke-ViewerControl 'Lens'
    Write-Output 'PASS magnifier on real file'
    $backing=(Find-ViewerControl 'AlphaButton').Current.Name
    Invoke-ViewerControl 'AlphaButton'
    if((Find-ViewerControl 'AlphaButton').Current.Name -eq $backing){throw 'Alpha backing unchanged'}
    Invoke-ViewerControl 'Settings'
    Invoke-ViewerControl 'SystemTab'
    $null=Find-ViewerControl 'DefaultSettings'
    $null=Find-ViewerControl 'DefaultStatus'
    Invoke-ViewerControl 'FeelTab'
    Invoke-ViewerControl 'Defaults'
    Invoke-ViewerControl 'Done'
    if((Find-ViewerControl 'AlphaButton').Current.Name -ne $backing){throw 'Alpha backing reset failed'}
    Write-Output 'PASS transparency and Windows options accessible, no registration requested'
    Invoke-ViewerControl 'Folder'
    $field=Find-ViewerControl 'FolderPath'
    $inputPattern=$field.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $inputPattern.SetValue('"'+$folder+'"')
    Invoke-ViewerControl 'SubmitFolder'
    Wait-ViewerCaption $current[0].Name
    Invoke-ViewerControl 'Compare'
    Wait-ViewerCaption $current[3].Name
    $compare=Find-ViewerControl 'Compare'
    $returnText=$compare.Current.Name
    $linked=(Find-ViewerControl 'Sync').Current.Name
    Invoke-ViewerControl 'Sync'
    $independent=(Find-ViewerControl 'Sync').Current.Name
    if($independent -eq $linked){throw 'Comparison link did not toggle'}
    Write-Output ('PASS '+$linked+' -> '+$independent)
    Invoke-ViewerControl 'Original'
    $percent=(Find-ViewerControl 'Percent').Current.Name
    Write-Output ('PASS enabled original-size command '+$percent)
    Invoke-ViewerControl 'Compare'
    if((Find-ViewerControl 'Compare').Current.Name -eq $returnText){throw 'Did not return to single view'}
    Wait-ViewerCaption $current[3].Name
    $hint=(Find-ViewerControl 'Hint').Current.Name
    Write-Output ('PASS wheel preference '+$hint)
    Invoke-ViewerControl 'QuickButton'
    foreach($item in @('CopyImage','CopyFile','CopyPath','CopyName','CopyWords','ReadWords','MenuRead','MenuLens','MenuMat','MenuTop','FindSimilar','ImageInfo','ShowFolder')) {
        $action=Find-ViewerControl $item
        Write-Output ('PASS menu '+$action.Current.Name)
    }
    Invoke-ViewerControl 'ImageInfo'
    $pathField=(Find-ViewerControl 'DetailPath').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    if ($pathField.Current.Value -ne $current[3].FullName) {throw 'Info panel pointed at wrong photo'}
    Invoke-ViewerControl 'CloseInfo'
    Invoke-ViewerControl 'QuickButton'
    Invoke-ViewerControl 'FindSimilar'
    Wait-ViewerMatches 3
    Invoke-ViewerControl 'ComparePicks'
    $null=Find-ViewerControl 'Sync'
    Write-Output 'PASS reference pair'
    Invoke-ViewerControl 'Gallery'
    Wait-ViewerMatches 3
    Invoke-ViewerControl 'Gallery'
    Wait-ViewerCaption $current[3].Name
    Invoke-ViewerControl 'Gallery'
    Invoke-ViewerControl 'OpenShelf0'
    Wait-ViewerMatches 4
    Invoke-ViewerControl 'GalleryPeek'
    $preview=(Find-ViewerControl 'PeekName').Current.Name
    Invoke-ViewerControl 'PeekNext'
    if((Find-ViewerControl 'PeekName').Current.Name -eq $preview){throw 'Preview next unchanged'}
    Invoke-ViewerControl 'PeekPrev'
    if((Find-ViewerControl 'PeekName').Current.Name -ne $preview){throw 'Preview did not return to first image'}
    Invoke-ViewerControl 'PeekClose'
    Wait-ViewerMatches 4
    Write-Output 'PASS quick preview navigates then restores gallery'
    Invoke-ViewerControl 'FindDuplicates'
    $null=Find-ViewerControl 'MainMatches'
    Wait-ViewerMatches 0
    Invoke-ViewerControl 'Gallery'
    Wait-ViewerMatches 4
    if($ExpectContent) {
        Invoke-ViewerControl 'FindContent'
        $box=(Find-ViewerControl 'ContentQuery').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        $box.SetValue([string][char]0x6C34)
        Invoke-ViewerControl 'SearchGo'
        Wait-ViewerMatches 4
        $filter=Find-ViewerControl 'MainMatches'
        if (!$filter.Current.Name.Contains('4')){throw 'Unexpected water result count'}
        Write-Output ('PASS content results '+$filter.Current.Name)
        Invoke-ViewerControl 'ModeExample'
        Invoke-ViewerControl 'UseCurrentImage'
        Wait-ViewerMatches 3
        Invoke-ViewerControl 'ComparePicks'
        $null=Find-ViewerControl 'Sync'
        Invoke-ViewerControl 'Gallery'
        Wait-ViewerMatches 3
        Write-Output 'PASS semantic reference comparison and return'
        Invoke-ViewerControl 'Gallery'
    }
    $search=(Find-ViewerControl 'GallerySearch').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $search.SetValue('img29')
    Start-Sleep -Milliseconds 500
    $tile=Find-ViewerControl 'GalleryImage'
    if (!$tile.Current.Name.Contains('img29.jpg')){throw ('Gallery filter selected wrong photo '+$tile.Current.Name)}
    Invoke-ViewerControl 'GalleryImage'
    Wait-ViewerCaption 'img29.jpg'
} finally {
    $process.Refresh()
    if(!$process.HasExited) {
        if(!$process.CloseMainWindow() -or !$process.WaitForExit(5000)){throw 'Test window did not close normally'}
    }
}
if((Get-FileHash -LiteralPath $image).Hash -ne $oldHash){throw 'Input file changed'}
Write-Output 'PASS release process closed, original unchanged.'
if(!(Test-Path -LiteralPath $locations)){throw 'Locations were not persisted on close'}
foreach($phase in 1,2,3,4){
    $process=Start-Process -FilePath $testExe -WindowStyle Hidden -PassThru
    try{
        $homeName=[string][char]0x62FE+[char]0x666F
        Wait-ViewerCaption $homeName
        $window=[System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        if($window.Current.ProcessId -ne $process.Id){throw 'Unexpected home window'}
        if($process.MainWindowTitle -ne $homeName){throw 'An image was shown automatically'}
        foreach($name in @('HomeResume','HomePinLast','HomeLocation0','OpenShelf0')){
            $query=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$name)
            if($window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$query)){throw ('Private link on home: '+$name)}
        }
        Write-Output 'PASS clean home without album links, titles or book previews'
        Invoke-ViewerControl 'WelcomeAlbums'
        $first=(Find-ViewerControl 'OpenShelf0').Current.Name
        if($phase -eq 1){
            if(!$first.Contains('ThemeC')){throw ('Wrong most-recent album '+$first)}
            Invoke-ViewerControl 'ToggleSidebar'
            if((Find-ViewerControl 'GalleryAlbums').Current.BoundingRectangle.Width -ge 80){throw 'Sidebar did not collapse'}
            Write-Output 'PASS real sidebar collapse'
            Invoke-ViewerControl 'MosaicCover'
            Invoke-ViewerControl 'Settings'
            Invoke-ViewerControl 'AppearanceTab'
            $chosen=(Find-ViewerControl 'FaceRound').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
            $chosen.Select()
            Start-Sleep -Milliseconds 220
            if(!$chosen.Current.IsSelected){throw 'Round face not selected'}
            Invoke-ViewerControl 'Done'
            Open-ViewerShelfMenu 'AlbumPin'
            Invoke-ViewerControl 'AlbumPin'
            Invoke-ViewerControl 'OpenShelf0'
            Wait-ViewerMatches 4
            Invoke-ViewerControl 'GalleryAlbums'
            Invoke-ViewerControl 'ResumeShelf0'
            Wait-ViewerCaption 'img29.jpg'
            Write-Output 'PASS open album cover and continue previous photo after restarting'
            Invoke-ViewerControl 'GoHome'
            $null=Find-ViewerControl 'WelcomeBooks'
            $process.Refresh()
            if($process.MainWindowTitle -ne $homeName){throw 'Header home command left a photo open'}
            Invoke-ViewerControl 'Folder'
            $field=(Find-ViewerControl 'FolderPath').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
            $field.SetValue('"'+$image+'"')
            Invoke-ViewerControl 'SubmitFolder'
            Wait-ViewerCaption ([IO.Path]::GetFileName($image))
        }elseif($phase -eq 2){
            if(!$first.Contains('ThemeC')){throw 'New unrelated visit displaced pin'}
            if((Find-ViewerControl 'GalleryAlbums').Current.BoundingRectangle.Width -ge 80){throw 'Lost sidebar preference after restart'}
            Invoke-ViewerControl 'ToggleSidebar'
            if((Find-ViewerControl 'GalleryAlbums').Current.BoundingRectangle.Width -lt 100){throw 'Sidebar did not expand'}
            Write-Output 'PASS collapsed preference across restarts and expand sidebar'
            Invoke-ViewerControl 'Settings'
            Invoke-ViewerControl 'AppearanceTab'
            foreach($id in 'FaceRound','UseMosaicCover'){
                $choice=(Find-ViewerControl $id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
                if(!$choice.Current.IsSelected){throw ('Lost appearance preference '+$id)}
            }
            Invoke-ViewerControl 'Done'
            Invoke-ViewerControl 'LargeCover'
            Write-Output 'PASS layout and font preserved across viewer processes'
            Invoke-ViewerControl 'AllMaterials'
            Wait-ViewerMatches 5
            Invoke-ViewerControl 'GalleryAlbums'
            Open-ViewerShelfMenu 'AlbumUnlink'
            Invoke-ViewerControl 'AlbumUnlink'
            Invoke-ViewerControl 'KeepLink'
            if(!(Find-ViewerControl 'OpenShelf0').Current.Name.Contains('ThemeC')){throw 'Cancel removed a link'}
            Write-Output 'PASS cancel keeps the pinned album available'
            Open-ViewerShelfMenu 'AlbumUnlink'
            Invoke-ViewerControl 'AlbumUnlink'
            Invoke-ViewerControl 'RemoveLink'
            Invoke-ViewerControl 'AllMaterials'
            Wait-ViewerMatches 1
            Write-Output 'PASS pin, aggregate albums, cancel then remove only the selected link'
        }elseif($phase -eq 3){
            if(!$first.Contains('Sample album')){throw 'Removed directory reappeared after restart'}
            Invoke-ViewerControl 'ShelfAdd'
            $field=(Find-ViewerControl 'FolderPath').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
            $field.SetValue('"'+$folder+'"')
            Invoke-ViewerControl 'SubmitFolder'
            $null=Find-ViewerControl 'OpenShelf1'
            Invoke-ViewerControl 'AllMaterials'
            Wait-ViewerMatches 5
            Invoke-ViewerControl 'GalleryAlbums'
            Set-ViewerCollection 'ManualCollect'
            Write-Output 'PASS removed album stays absent across restart and can be added again'
        }else{
            if(!$first.Contains('ThemeC')){throw 'Explicit album addition was not persisted'}
            Invoke-ViewerControl 'Settings'
            Invoke-ViewerControl 'LibraryTab'
            $chosen=(Find-ViewerControl 'ManualCollect').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
            if(!$chosen.Current.IsSelected){throw 'Manual collection setting was not persisted'}
            Invoke-ViewerControl 'Done'
            Invoke-ViewerControl 'ResumeShelf0'
            Wait-ViewerCaption $current[0].Name
            Write-Output 'PASS manual collection preference persisted and original files intact'
        }
    }finally{
        $process.Refresh()
        if(!$process.HasExited -and (!$process.CloseMainWindow() -or !$process.WaitForExit(5000))){
            throw 'Album test did not close normally'
        }
    }
}
if((Get-FileHash -LiteralPath $image).Hash -ne $oldHash){throw 'Source photo changed'}
if(!(Test-Path -LiteralPath $thumbnails) -or (Get-Item -LiteralPath $thumbnails).Length -le 16384){throw 'No saved previews'}
if(!(Test-Path -LiteralPath $settings)){throw 'Missing sidebar settings'}
if((Get-ChildItem -LiteralPath $work -File).Count -ne 4){throw 'Unexpected viewer file'}
Write-Output 'PASS portable preview database and persisted sidebar preference'
$groupsFile=Join-Path $work 'Shijing.library.sqlite3'
foreach($phase in 1,2){
    $process=Start-Process -FilePath $testExe -WindowStyle Hidden -PassThru
    try{
        Wait-ViewerCaption $homeName
        $window=[System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        if($window.Current.ProcessId -ne $process.Id){throw 'Unexpected classification window'}
        Invoke-ViewerControl 'WelcomeAlbums'
        if($phase -eq 1){
            Invoke-ViewerControl 'OpenShelf0'
            Wait-ViewerMatches 4
            Invoke-ViewerControl 'GalleryExtra'
            $source=(Find-ViewerControl 'SmartPath').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
            if(!$source.Current.IsReadOnly -or $source.Current.Value -ne $folder){throw 'Wrong album scope in analyzer'}
            $follow=(Find-ViewerControl 'FollowAlbum').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
            if($follow.Current.ToggleState -ne [System.Windows.Automation.ToggleState]::Off){throw 'Unsolicited index update'}
            Invoke-ViewerControl 'DismissSmart'
            if(Test-Path -LiteralPath (Join-Path $work 'Shijing.search.sqlite3')){throw 'Index created without approval'}
            Write-Output 'PASS bound album with locked scope and automatic analysis off by default'
            Invoke-ViewerControl 'AllMaterials'
            Wait-ViewerMatches 5
            Invoke-ViewerControl 'PickMode'
            Invoke-ViewerControl 'PickAll'
            Invoke-ViewerControl 'OrganizePicks'
            foreach($key in @('EditAlbum','EditTag','EditFavorite')){
                Invoke-ViewerControl $key
                $value=(Find-ViewerControl 'GroupName').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
                $value.SetValue('Sample-'+$key)
                Invoke-ViewerControl 'NewGroup'
            }
            Invoke-ViewerControl 'SaveGroups'
            Wait-ViewerMatches 5
            if(!(Test-Path -LiteralPath $groupsFile)){throw 'Collection file was not saved'}
            Write-Output 'PASS album, tag and favorite folder created together across two sources'
        }else{
            foreach($section in @('CustomAlbums','MyTags','FavoriteFolders')){
                Invoke-ViewerControl $section
                if(!(Find-ViewerControl 'OpenGroup0').Current.Name.Contains('Sample-Edit')){throw "Missing $section after restart"}
                Invoke-ViewerControl 'OpenGroup0'
                Wait-ViewerMatches 5
                Invoke-ViewerControl 'Gallery'
                $null=Find-ViewerControl 'OpenGroup0'
            }
            Invoke-ViewerControl 'GroupOptions0'
            Invoke-ViewerControl 'GroupDelete'
            Invoke-ViewerControl 'SaveGroups'
            Invoke-ViewerControl 'AllFavorites'
            Wait-ViewerMatches 5
            $search=(Find-ViewerControl 'GallerySearch').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
            $search.SetValue('#Sample-EditTag img29')
            Wait-ViewerMatches 1
            if(!(Find-ViewerControl 'GalleryImage').Current.Name.Contains('img29.jpg')){throw 'Combined tag and filename mismatch'}
            Write-Output 'PASS reopening and deleting a favorite folder leaves hearts and exact tag search intact'
        }
    }finally{
        $process.Refresh()
        if(!$process.HasExited -and (!$process.CloseMainWindow() -or !$process.WaitForExit(5000))){throw 'Collection test did not close normally'}
    }
}
if(!([IO.Path]::GetFullPath($work).StartsWith($qa+'\viewer-probe-',[StringComparison]::OrdinalIgnoreCase))){throw 'Bad viewer test path'}
foreach($file in $copies.Keys){
    if(!([IO.Path]::GetFullPath($file).StartsWith($work+'\',[StringComparison]::OrdinalIgnoreCase))){throw 'Unexpected viewer copy location'}
    if((Get-FileHash -LiteralPath $file).Hash -ne (Get-FileHash -LiteralPath $copies[$file]).Hash){throw 'Changed portable file'}
}
foreach($file in $copies.Keys){[IO.File]::Delete($file)}
[IO.Directory]::Delete($sampleAlbum)
[IO.File]::Delete($locations)
[IO.File]::Delete($thumbnails)
[IO.File]::Delete($groupsFile)
[IO.File]::Delete($settings)
if($ExpectContent){[IO.Directory]::Delete($model)}
[IO.Directory]::Delete($work)
Write-Output 'PASS isolated library and clean viewer shutdown'

if($ReaderSample){
    # Exercise a clean extracted copy only. Never write reading history into
    # the user's installed viewer while verifying it.
    $comic=(Resolve-Path -LiteralPath $ReaderSample).Path
    $comicHash=(Get-FileHash -LiteralPath $comic).Hash
    $privateDir=Join-Path $PSScriptRoot ('..\obj\qa\probe-'+[Guid]::NewGuid().ToString('N'))
    $work=(New-Item -ItemType Directory -Path $privateDir).FullName
    $readerExe=Join-Path $work ([IO.Path]::GetFileName($exeFile))
    Copy-Item -LiteralPath $exeFile -Destination $readerExe
    function Wait-ReadingPage([string]$expected){
        $target=Find-ViewerControl 'ReaderNumber'
        $pattern=$target.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        $watch=[Diagnostics.Stopwatch]::StartNew()
        do {
            if($pattern.Current.Value -eq $expected){Write-Output ('PASS reader page '+$expected);return}
            Start-Sleep -Milliseconds 60
        }while($watch.ElapsedMilliseconds -lt 4500)
        throw ('Reader page '+$pattern.Current.Value+' should be '+$expected)
    }
    foreach($phase in 1,2){
        if($phase -eq 1){
            $process=Start-Process -FilePath $readerExe -ArgumentList ('"'+$comic+'"') -WindowStyle Hidden -PassThru
        }else{
            $process=Start-Process -FilePath $readerExe -WindowStyle Hidden -PassThru
        }
        try{
            if($phase -eq 1){Wait-ViewerCaption ([IO.Path]::GetFileName($comic))}
            else{Wait-ViewerCaption ([string][char]0x62FE+[char]0x666F)}
            $window=[System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
            if($window.Current.ProcessId -ne $process.Id){throw 'Unexpected reader window'}
            if($phase -eq 1){
                Wait-ReadingPage '1'
                Invoke-ViewerControl 'ReaderNext'
                Wait-ReadingPage '2'
                Invoke-ViewerControl 'ReaderMark'
                Invoke-ViewerControl 'ReaderDir'
                Invoke-ViewerControl 'ReaderPrev'
                Wait-ReadingPage '4'
            }else{
                Invoke-ViewerControl 'WelcomeBooks'
                Invoke-ViewerControl 'OpenShelf0'
                Wait-ViewerCaption ([IO.Path]::GetFileName($comic))
                Wait-ReadingPage '4'
                Invoke-ViewerControl 'ReaderContents'
                Invoke-ViewerControl 'ReaderMarks'
                Invoke-ViewerControl 'ReadingPage2'
                Wait-ReadingPage '2'
                Invoke-ViewerControl 'ReaderSingle'
                Invoke-ViewerControl 'ReaderPrev'
                Wait-ReadingPage '3'
                Invoke-ViewerControl 'ReaderContinuous'
                Invoke-ViewerControl 'ReaderWidth'
                Invoke-ViewerControl 'ReaderOptions'
                Invoke-ViewerControl 'ReadGap8'
                Invoke-ViewerControl 'Reader'
                $null=Find-ViewerControl 'OpenShelf0'
                Open-ViewerShelfMenu 'BookUnlink'
                Invoke-ViewerControl 'BookUnlink'
                Invoke-ViewerControl 'RemoveLink'
                $null=Find-ViewerControl 'ShelfEmptyAction'
                Invoke-ViewerControl 'ShelfAdd'
                $field=(Find-ViewerControl 'FolderPath').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
                $field.SetValue('"'+$comic+'"')
                Invoke-ViewerControl 'SubmitFolder'
                Invoke-ViewerControl 'OpenShelf0'
                Wait-ViewerCaption ([IO.Path]::GetFileName($comic))
                Invoke-ViewerControl 'ReaderContents'
                Invoke-ViewerControl 'ReaderMarks'
                Invoke-ViewerControl 'ReadingPage2'
                Wait-ReadingPage '2'
                Invoke-ViewerControl 'GoHome'
                $null=Find-ViewerControl 'ChooseFile'
                Write-Output 'PASS bookshelf resume, removed and re-added comic retains bookmark and source'
            }
        }finally{
            $process.Refresh()
            if(!$process.HasExited -and (!$process.CloseMainWindow() -or !$process.WaitForExit(5000))){
                throw 'Reader did not close normally'
            }
        }
    }
    if((Get-FileHash -LiteralPath $comic).Hash -ne $comicHash){throw 'Comic changed'}
    $state=Join-Path $work 'Shijing.reading.sqlite3'
    if(!(Test-Path -LiteralPath $state)){throw 'History not saved'}
    $locations=Join-Path $work 'Shijing.locations.sqlite3'
    if(!(Test-Path -LiteralPath $locations)){throw 'Comic location was not saved'}
    if((Get-ChildItem -LiteralPath $work -File).Count -ne 3){throw 'Unexpected file next to reader'}
    if(!([IO.Path]::GetFullPath($work).StartsWith($qa+'\probe-',[StringComparison]::OrdinalIgnoreCase))){throw 'Bad reader test path'}
    [IO.File]::Delete($locations)
    [IO.File]::Delete($state)
    [IO.File]::Delete($readerExe)
    [IO.Directory]::Delete($work)
    Write-Output 'PASS source archive unchanged, no book files extracted'
}
if($SmartSample){
    # Always test index writes using a separate application directory. Do
    # not add test files or photos to a real installation's search index.
    $sampleShot=(Resolve-Path -LiteralPath $SmartSample).Path
    $originalHash=(Get-FileHash -LiteralPath $sampleShot).Hash
    $qa=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\obj\qa'))
    $work=(New-Item -ItemType Directory -Path (Join-Path $qa ('index-probe-'+[Guid]::NewGuid().ToString('N')))).FullName
    $portable=Join-Path $work ([IO.Path]::GetFileName($exeFile))
    $state=Join-Path $work 'Shijing.search.sqlite3'
    $pics=(New-Item -ItemType Directory -Path (Join-Path $work 'Sample album')).FullName
    $shot=Join-Path $pics 'order.png'
    $sources=@{$shot=$sampleShot;$portable=$exeFile}
    if($ExpectContent){
        $model=(New-Item -ItemType Directory -Path (Join-Path $work 'Shijing.Model')).FullName
        $sourceModel=Join-Path (Split-Path -Parent $exeFile) 'Shijing.Model'
        foreach($name in @('text.onnx','image.onnx','vocab.txt')){
            $sources[(Join-Path $model $name)]=(Join-Path $sourceModel $name)
        }
        foreach($wallpaper in $current){$sources[(Join-Path $pics $wallpaper.Name)]=$wallpaper.FullName}
    }
    foreach($file in $sources.Keys){Copy-Item -LiteralPath $sources[$file] -Destination $file}
    foreach($phase in 1,2){
        $process=Start-Process -FilePath $portable -WindowStyle Hidden -PassThru
        try{
            Wait-ViewerCaption ([string][char]0x62FE+[char]0x666F)
            $window=[System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
            if($window.Current.ProcessId -ne $process.Id){throw 'Unexpected search window'}
            Invoke-ViewerControl 'WelcomeSmart'
            if($phase -eq 1){
                if(Test-Path -LiteralPath $state){throw 'A fresh search should not create any index'}
                Invoke-ViewerControl 'ManageSources'
                $field=(Find-ViewerControl 'SmartPath').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
                $field.SetValue('"'+$pics+'"')
                if($ExpectContent){
                    $check=(Find-ViewerControl 'IndexWords').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
                    if($check.Current.ToggleState -ne [System.Windows.Automation.ToggleState]::Off){throw 'Saved text must be opt-in in Full'}
                    $check.Toggle()
                }
                Invoke-ViewerControl 'BuildIndex'
                $null=Find-ViewerControl 'Configure0'
                if(!(Test-Path -LiteralPath $state)){throw 'No index after adding a folder'}
                Invoke-ViewerControl 'DismissSmart'
            }else{
                Invoke-ViewerControl 'SmartScope'
                Invoke-ViewerControl 'ScopeEvery'
            }
            if($ExpectContent){
                Invoke-ViewerControl 'QueryWater'
                Wait-ViewerMatches 4
                Invoke-ViewerControl 'ModeWords'
            }
            $box=(Find-ViewerControl 'ContentQuery').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
            $box.SetValue([string][char]0x4ED8+[char]0x6B3E)
            Invoke-ViewerControl 'SearchGo'
            Wait-ViewerMatches 1
            if(!(Find-ViewerControl 'GalleryImage').Current.Name.Contains('order.png')){throw 'Wrong OCR result'}
            Write-Output ('PASS local OCR from saved folder, process '+$phase)
            if($phase -eq 2){
                Invoke-ViewerControl 'ManageSources'
                Invoke-ViewerControl 'RemoveSource0'
                Invoke-ViewerControl 'RemoveSource0'
                $null=Find-ViewerControl 'BuildIndex'
                Invoke-ViewerControl 'DismissSmart'
                $null=Find-ViewerControl 'AddSmartFolder'
                Write-Output 'PASS removed source, empty search returned'
            }
        }finally{
            $process.Refresh()
            if(!$process.HasExited -and (!$process.CloseMainWindow() -or !$process.WaitForExit(7000))){
                throw 'Search process did not close'
            }
        }
    }
    if((Get-FileHash -LiteralPath $sampleShot).Hash -ne $originalHash){throw 'Input screenshot changed'}
    if((Get-ChildItem -LiteralPath $work -File).Count -ne 2){throw 'Unexpected saved state after smart search'}
    if(!([IO.Path]::GetFullPath($work).StartsWith($qa+'\index-probe-',[StringComparison]::OrdinalIgnoreCase))){throw 'Bad test path'}
    foreach($file in $sources.Keys){
        if(!([IO.Path]::GetFullPath($file).StartsWith($work+'\',[StringComparison]::OrdinalIgnoreCase))){throw 'Unexpected sample location'}
        if((Get-FileHash -LiteralPath $file).Hash -ne (Get-FileHash -LiteralPath $sources[$file]).Hash){throw 'Smart test modified a file'}
    }
    foreach($file in $sources.Keys){[IO.File]::Delete($file)}
    [IO.File]::Delete($state)
    [IO.Directory]::Delete($pics)
    if($ExpectContent){[IO.Directory]::Delete($model)}
    [IO.Directory]::Delete($work)
    Write-Output 'PASS cross-process index, image integrity and isolated storage'
}
