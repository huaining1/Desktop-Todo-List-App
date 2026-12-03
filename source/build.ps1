$ErrorActionPreference = "Stop"

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpfDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$appRoot = Split-Path -Parent $root
$outExe = Join-Path $appRoot "桌面便签.exe"
$tmpBuild = Join-Path $env:TEMP ("desktop_sticky_build_" + [Guid]::NewGuid().ToString("N"))

New-Item -ItemType Directory -Force -Path $tmpBuild | Out-Null

try {
    Write-Host "[1/3] Generating icon..."
    & $csc /nologo /utf8output /target:exe /out:"$tmpBuild\GenIcon.exe" `
        /reference:System.Drawing.dll `
        "$root\tools\GenIcon.cs"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    & "$tmpBuild\GenIcon.exe" "$tmpBuild\sticky.ico"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host "[2/3] Running unit tests..."
    & $csc /nologo /utf8output /target:exe /out:"$tmpBuild\TodoParserTests.exe" `
        /reference:"$wpfDir\PresentationCore.dll" `
        /reference:"$wpfDir\PresentationFramework.dll" `
        /reference:"$wpfDir\WindowsBase.dll" `
        /reference:System.Drawing.dll `
        /reference:System.Windows.Forms.dll `
        /reference:System.Xaml.dll `
        /reference:System.Web.Extensions.dll `
        "$root\src\Models.cs" `
        "$root\src\TodoParser.cs" `
        "$root\src\StorageService.cs" `
        "$root\src\EdgeDockController.cs" `
        "$root\tests\TodoParserTests.cs"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    & "$tmpBuild\TodoParserTests.exe"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host "[3/3] Building 桌面便签.exe..."
    & $csc /nologo /utf8output /target:winexe /out:"$outExe" `
        /win32icon:"$tmpBuild\sticky.ico" `
        /reference:"$wpfDir\PresentationCore.dll" `
        /reference:"$wpfDir\PresentationFramework.dll" `
        /reference:"$wpfDir\WindowsBase.dll" `
        /reference:System.Drawing.dll `
        /reference:System.Windows.Forms.dll `
        /reference:System.Xaml.dll `
        /reference:System.Web.Extensions.dll `
        "$root\src\AssemblyInfo.cs" `
        "$root\src\Models.cs" `
        "$root\src\TodoParser.cs" `
        "$root\src\StorageService.cs" `
        "$root\src\EdgeDockController.cs" `
        "$root\src\MainWindow.cs" `
        "$root\src\App.cs"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host "Build succeeded: $outExe"
}
finally {
    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue $tmpBuild
}
