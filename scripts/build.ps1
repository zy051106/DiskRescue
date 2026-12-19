param([switch]$Test,[switch]$Package,[string]$Cache,[switch]$Preview)
$ErrorActionPreference='Stop'
$root = Split-Path -Parent $PSScriptRoot
$dest = Join-Path $root 'build'
if ($Preview) {
    $dest=Join-Path $root 'build\preview'
    [void][IO.Directory]::CreateDirectory($dest)
    if(!(Test-Path "$dest\Tools")){Copy-Item -LiteralPath "$root\build\Tools" -Destination $dest -Recurse}
} else {
    & (Join-Path $PSScriptRoot 'download-dependencies.ps1') -Cache $Cache
}
$finder = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
$compiler = & $finder -all -prerelease -products '*' -find 'MSBuild\**\Bin\Roslyn\csc.exe' | Select-Object -First 1
if (!$compiler) {
    $base = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio'
    $compiler = Get-ChildItem -Path "$base\*\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe" -File | Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (!$compiler) { throw 'Install Visual Studio Build Tools with .NET desktop build tools.' }
$fx=Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$flags=@('/noconfig','/nostdlib+','/nologo','/platform:x64','/optimize+','/langversion:latest','/codepage:65001','/deterministic+')
$flags+=@('mscorlib','System','System.Core','System.Xml','System.Xml.Linq','System.Management','System.Drawing','System.Windows.Forms','System.IO.Compression','System.IO.Compression.FileSystem','System.Security','Microsoft.CSharp','System.Web.Extensions') | ForEach-Object { "/reference:$fx\$_.dll" }
if($Preview){$flags+='/define:TRANSFER_PREVIEW'}
$flags+="/resource:$root\controls.json,controls.json"
$flags+="/resource:$root\brand\DiskRescue.ico,DiskRescue.ico"
$flags+="/win32icon:$root\brand\DiskRescue.ico"
$main=@(Get-ChildItem -LiteralPath "$root\src" -Filter '*.cs' -File -Recurse | Sort-Object FullName | ForEach-Object FullName)
& $compiler @flags /target:winexe "/out:$dest\DiskRescue.exe" "/win32manifest:$root\src\UI\App.manifest" @main
if ($LASTEXITCODE) { throw 'Build failed' }
if (!$Test -and !$Package) { return }
. "$PSScriptRoot\test-scratch.ps1"
$tempTest=New-RescueScratch
try {
    & $compiler @flags /define:TRANSFER_TESTS /target:exe /main:Tests "/out:$tempTest\Tests.exe" @main "$root\tests\Tests.cs" "$root\tests\SmartTests.cs" "$root\tests\TransferTests.cs"
    if ($LASTEXITCODE) { throw 'Test build failed' }
    & "$tempTest\Tests.exe" $tempTest $dest
    if ($LASTEXITCODE) { throw 'Tests failed' }
    if ($Package -and $env:DISKRESCUE_CI_FIXTURE -eq '1') {
        & "$tempTest\Tests.exe" --export-test-image "$dest\disposable.dd"
        if ($LASTEXITCODE) { throw 'Fixture export failed' }
    }
    if (!$Package) { return }
    $zip=Join-Path $dest 'DiskRescue-v1.4.0-beta-win-x64.zip'
    $paths=@("$dest\DiskRescue.exe","$root\LICENSE","$root\NOTICE","$root\SECURITY.md","$root\THIRD_PARTY_NOTICES.md","$root\README.md","$root\README.zh-CN.md","$root\docs","$root\AGENTS.md","$root\llms.txt","$root\controls.json","$root\download.json")
    $stage=Join-Path $tempTest 'DiskRescue'
    [void](New-Item -ItemType Directory -Path $stage)
    Copy-Item -LiteralPath $paths -Destination $stage -Recurse
    Copy-Item -LiteralPath "$dest\Tools" -Destination $stage -Recurse
    $unexpected=Get-ChildItem $stage -Recurse -File | Where-Object {
        $_.Name -notmatch '^((controls|download)\.json|DiskRescue\.exe|LICENSE(\.txt)?|NOTICE|VERSION|qpdf\.exe|qpdf30\.dll|pdfium\.dll|[\w.-]+\.(md|txt|ijg|png))$'
    }
    if ($unexpected) { throw 'Unexpected files in package' }
    Compress-Archive -LiteralPath $stage -DestinationPath $zip -Force
    Get-FileHash -LiteralPath $zip
} finally {
    Remove-RescueScratch $tempTest
}
