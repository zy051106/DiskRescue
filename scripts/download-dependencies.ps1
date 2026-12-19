param([string]$Cache)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (!$Cache) { $Cache = Join-Path $root '.cache' }
[void][IO.Directory]::CreateDirectory($Cache)
$tools = Join-Path $root 'build\Tools'
[void][IO.Directory]::CreateDirectory($tools)
function Get-Verified([string]$url,[string]$sha,[string[]]$members) {
    $archive = Join-Path $Cache ($url.Split('/')[-1])
    if (!(Test-Path -LiteralPath $archive)) {
        Invoke-WebRequest -Uri $url -OutFile $archive -UseBasicParsing
    }
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $sha) {
        throw "Unexpected archive hash: $archive. Check the download and release provenance."
    }
    & tar.exe -xf $archive -C $tools @members
    if ($LASTEXITCODE) { throw "Extraction failed: $archive" }
}
Get-Verified 'https://github.com/qpdf/qpdf/releases/download/v12.4.3/qpdf-12.4.3-msvc64.zip' 'ca71e0cf021ba87613d791ac4c5ce735c10b6e21aee3ed1dae40a87f48cb7e30' @('qpdf-12.4.3-msvc64/bin/qpdf.exe','qpdf-12.4.3-msvc64/bin/qpdf30.dll')
Get-Verified 'https://github.com/bblanchon/pdfium-binaries/releases/download/chromium/8206/pdfium-win-x64.tgz' '6b24b1d1247e2471ef90042546ec8500bffc3d6948b03c367bc148e87dd45489' @('bin/pdfium.dll','LICENSE','licenses','VERSION')
# Upstream ships a short license statement; also provide the full Apache text.
$qdoc='qpdf-12.4.3-msvc64/share/doc/qpdf/manual-html/_sources/license.rst.txt'
& tar.exe -xf (Join-Path $Cache 'qpdf-12.4.3-msvc64.zip') -C $tools $qdoc
if ($LASTEXITCODE) { throw 'Missing upstream qpdf license statement' }
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $tools 'qpdf-12.4.3-msvc64\LICENSE.txt')
& (Join-Path $tools 'qpdf-12.4.3-msvc64\bin\qpdf.exe') --version
if ($LASTEXITCODE) { throw 'Install Microsoft Visual C++ v14 x64 Redistributable.' }
