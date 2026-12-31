param([switch]$Installer)
$ErrorActionPreference = 'Stop'
Push-Location "$PSScriptRoot/.."
try {
    $out = 'artifacts/win-x64'
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    dotnet publish src/EasyDeX.App -c Release -r win-x64 --self-contained true -p:DebugType=None -o $out
    if ($LASTEXITCODE) { throw 'Publish failed' }
    Copy-Item README.md, THIRD-PARTY-NOTICES.md -Destination $out
    Compress-Archive "$out/*" artifacts/EasyDeX-Portable-win-x64.zip -Force
    if ($Installer) {
        $compiler = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
        if (!(Test-Path $compiler)) { $compiler = 'ISCC.exe' }
        & $compiler installer/EasyDeX.iss
        if ($LASTEXITCODE) { throw 'Installer compilation failed' }
    }
} finally { Pop-Location }
