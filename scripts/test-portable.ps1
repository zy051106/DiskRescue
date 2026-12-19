param([Parameter(Mandatory)][string]$Folder,[string]$Image)
$ErrorActionPreference='Stop'
. "$PSScriptRoot\test-scratch.ps1"
$scratchImage=$null
$exe=Get-Item -LiteralPath (Join-Path $Folder 'DiskRescue.exe')
$scratch=New-Item -Type Directory (Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString('N')))
$test=Join-Path $scratch.FullName 'PortableForms.exe'
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /codepage:65001 "/out:$test" "$PSScriptRoot\..\tests\PortableForms.cs"
    if ($LASTEXITCODE) { throw 'Control test compilation failed' }
    if ($Image) {
        $scratchImage=New-RescueScratch
        & $test $exe.FullName (Resolve-Path $Image).Path $scratchImage
    } else { & $test $exe.FullName }
    if ($LASTEXITCODE) { throw 'Portable control tests failed' }
} finally {
    if($scratchImage){Remove-RescueScratch $scratchImage}
    [IO.File]::Delete($test)
    [IO.Directory]::Delete($scratch.FullName,$false)
}
