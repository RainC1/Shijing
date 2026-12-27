param([switch]$SkipWindow)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
try {
    $qa=Join-Path $PWD 'obj\qa'
    & .\build.ps1 -OutputDirectory $qa -TestBuild
    foreach ($test in @('CatalogTests','DecoderTests','GifTests','ComparisonTests','LibraryTests','SearchTests','SemanticTests','ReaderTests','SmartTests','FolderTests')) {
        & (Join-Path $qa ($test+'.exe'))
        if ($LASTEXITCODE) { throw "$test failed" }
    }
    if (!$SkipWindow) {
        $log=Join-Path $qa 'qa.txt'
        $proc=Start-Process -FilePath (Join-Path $qa 'Smoke.exe') -ArgumentList ('"'+$log+'"') -PassThru -WindowStyle Hidden
        if (!$proc.WaitForExit(330000)) { throw 'The WPF test window did not finish in time.' }
        $result=Get-Content -Encoding UTF8 -LiteralPath $log
        $result
        if ($proc.ExitCode -ne 0 -or $result[-1] -ne 'OK') { throw 'WPF test failed' }
    }
} finally { Pop-Location }
