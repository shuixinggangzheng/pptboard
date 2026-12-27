param(
    [string]$Version = "1.0.0",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
Push-Location $root
try {
    $artifacts = Join-Path $root "artifacts"
    $publishDir = Join-Path $artifacts "PPTBoard"
    $setupStage = Join-Path $root "build\setup_sfx"
    $zipPath = Join-Path $artifacts "PPTBoard-$Version-win-x64.zip"
    $setupExe = Join-Path $artifacts "PPTBoard-$Version-setup.exe"

    if (-not $SkipTests) {
        Write-Host "==> Running dotnet test..."
        dotnet test PPTBoard.slnx -c Release
        if ($LASTEXITCODE -ne 0) { throw "dotnet test failed ($LASTEXITCODE)" }
    }

    Write-Host "==> Cleaning publish & stage dirs..."
    if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }
    if (Test-Path $setupStage) { Remove-Item -Recurse -Force $setupStage }
    New-Item -ItemType Directory -Path $publishDir -Force | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $setupStage "app") -Force | Out-Null

    Write-Host "==> Publishing PPTBoard.App (self-contained win-x64)..."
    dotnet publish src\PPTBoard.App\PPTBoard.App.csproj `
        -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=false `
        -p:Version=$Version `
        -o $publishDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

    # Remove debug symbols from distribution
    Get-ChildItem -Path $publishDir -Filter "*.pdb" -Recurse | Remove-Item -Force -ErrorAction SilentlyContinue

    Write-Host "==> Copying MSVC x64 CRT DLLs for onnxruntime.dll..."
    $crtDir = Get-ChildItem "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Redist\MSVC" -Directory -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending |
        ForEach-Object { Join-Path $_.FullName "x64\Microsoft.VC143.CRT" } |
        Where-Object { Test-Path $_ } |
        Select-Object -First 1
    if (-not $crtDir) { throw "MSVC x64 CRT redistributable directory not found" }
    foreach ($dll in @("vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll", "msvcp140_1.dll")) {
        $srcDll = Join-Path $crtDir $dll
        if (-not (Test-Path $srcDll)) { throw "Required CRT DLL missing: $srcDll" }
        Copy-Item -Path $srcDll -Destination (Join-Path $publishDir $dll) -Force
    }

    Write-Host "==> Verifying ONNX Runtime & MathOcr assets..."
    foreach ($req in @(
        "onnxruntime.dll",
        "msvcp140.dll",
        "Assets\MathOcr\encoder_model_quantized.onnx",
        "Assets\MathOcr\decoder_model_quantized.onnx",
        "Assets\MathOcr\tokenizer.json"
    )) {
        $reqPath = Join-Path $publishDir $req
        if (-not (Test-Path $reqPath)) { throw "Required publish artifact missing: $reqPath" }
    }

    Write-Host "==> Compiling C watcher (watcher.c)..."
    $vcvars = "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat"
    if (-not (Test-Path $vcvars)) { throw "vcvars64.bat not found at $vcvars" }
    $watcherOut = Join-Path $publishDir "PPTBoardWatcher.exe"
    $watcherObj = Join-Path $setupStage "watcher.obj"
    $clCmd = "call `"$vcvars`" && cl.exe /nologo /O2 /W4 /MT /Fe:`"$watcherOut`" /Fo:`"$watcherObj`" `"src\watcher\watcher.c`" user32.lib"
    cmd /c $clCmd
    if ($LASTEXITCODE -ne 0) { throw "watcher.c compile failed ($LASTEXITCODE)" }

    Write-Host "==> Compiling Uninstall.cs..."
    $csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    if (-not (Test-Path $csc)) { throw "Framework csc.exe not found at $csc" }
    $uninstallOut = Join-Path $setupStage "uninstall.exe"
    & $csc /nologo /optimize+ /target:winexe /out:$uninstallOut `
        /r:System.Windows.Forms.dll /r:System.Drawing.dll `
        "installer\Uninstall.cs"
    if ($LASTEXITCODE -ne 0) { throw "Uninstall.cs compile failed ($LASTEXITCODE)" }

    # Copy app payload (excluding bat scripts) to setup stage
    Copy-Item -Path (Join-Path $publishDir "*") -Destination (Join-Path $setupStage "app") -Recurse -Force -Exclude @("*.bat")
    Copy-Item -Path "installer\install.ps1" -Destination (Join-Path $setupStage "install.ps1") -Force

    # Also add bat + uninstall.exe into green zip directory
    Copy-Item -Path $uninstallOut -Destination (Join-Path $publishDir "uninstall.exe") -Force
    Copy-Item -Path "installer\install.ps1", "installer\install.bat", "installer\uninstall.bat", "installer\README.txt" -Destination $publishDir -Force

    $sevenZip = "C:\Program Files\7-Zip\7z.exe"
    if (-not (Test-Path $sevenZip)) { throw "7z.exe not found at $sevenZip" }

    Write-Host "==> Creating zip: $zipPath"
    if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
    & $sevenZip a -tzip -mx=5 $zipPath (Join-Path $publishDir "*") | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "7z zip failed ($LASTEXITCODE)" }

    Write-Host "==> Creating setup payload.zip..."
    $payloadZip = Join-Path $setupStage "payload.zip"
    if (Test-Path $payloadZip) { Remove-Item -Force $payloadZip }
    Push-Location $setupStage
    try {
        & $sevenZip a -tzip -mx=5 $payloadZip "app" "uninstall.exe" "install.ps1" | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "7z payload failed ($LASTEXITCODE)" }
    } finally {
        Pop-Location
    }

    Write-Host "==> Compiling Setup.cs -> $setupExe"
    if (Test-Path $setupExe) { Remove-Item -Force $setupExe }
    & $csc /nologo /optimize+ /target:winexe /out:$setupExe `
        /r:System.Windows.Forms.dll /r:System.Drawing.dll `
        /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll `
        /resource:"$payloadZip,payload.zip" `
        "installer\Setup.cs"
    if ($LASTEXITCODE -ne 0) { throw "Setup.cs compile failed ($LASTEXITCODE)" }

    Write-Host "==> Build complete!"
    Get-Item $zipPath, $setupExe | Select-Object Name, Length, LastWriteTime
} finally {
    Pop-Location
}
