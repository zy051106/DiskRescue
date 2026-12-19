param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath $Folder).Path
$exe=Get-Item -LiteralPath (Join-Path $root 'DiskRescue.exe')
$v=$exe.VersionInfo
if ($v.ProductName -cne 'DiskRescue' -or $v.ProductVersion -cne '1.3.16-beta' -or $v.FileVersion -cne '1.3.16.0') { throw 'Wrong release metadata' }
if ((Get-AuthenticodeSignature $exe.FullName).Status -ne 'NotSigned') { throw 'Expected unsigned input' }
$tools=Join-Path $root Tools
$expected=Get-Content -LiteralPath "$PSScriptRoot/vendor.sha256"
if (@(Get-ChildItem $tools -Force -Recurse -File).Count -ne $expected.Count) { throw 'Unexpected vendor inventory' }
foreach($line in $expected){
    if ($line -cnotmatch '^([A-F0-9]{64})  (.+)$') { throw 'Malformed vendor manifest' }
    $file=Join-Path $tools $Matches[2]
    if ((Get-FileHash -LiteralPath $file).Hash -ne $Matches[1]) { throw "Vendor mismatch: $file" }
}
foreach($name in 'LICENSE','NOTICE','THIRD_PARTY_NOTICES.md','docs/code-signing.md'){
    if (!(Get-Item -LiteralPath (Join-Path $root $name)).Length) { throw "Missing $name" }
}
$credits=Get-Content -Raw -LiteralPath (Join-Path $root THIRD_PARTY_NOTICES.md)
if (!$credits.Contains('Independent JPEG Group') -or !$credits.Contains('FreeType Team')) { throw 'Missing credits' }
$inputDir=New-Item -ItemType Directory -Path (Join-Path (Split-Path $root) 'signing-input')
$copy=Copy-Item -LiteralPath $exe.FullName -Destination $inputDir.FullName -PassThru
$digest=(Get-FileHash $copy.FullName).Hash
if ($digest -ne (Get-FileHash $exe.FullName).Hash) { throw 'Signing input changed' }
Write-Host "DRY RUN ONLY: DiskRescue.exe SHA-256 $digest. No signature requested."
