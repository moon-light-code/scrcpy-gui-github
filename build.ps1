param(
    [string]$Version = "v4.3.0"
)

$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$SrcDir = Join-Path $Root "src"
$UiFile = Join-Path $Root "ui\index.html"
$LibDir = Join-Path $Root "lib\webview2"
$DistDir = Join-Path $Root "dist"
$OutExe = Join-Path $DistDir "ScrcpyGui.exe"
$OutZip = Join-Path $DistDir "ScrcpyGui-win64-$Version.zip"
$OutCer = Join-Path $DistDir "moon-light-code.cer"
$IconPath = Join-Path $SrcDir "app.ico"
$ManifestPath = Join-Path $SrcDir "app.manifest"
$Csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (!(Test-Path $Csc)) {
    throw "csc.exe not found at $Csc (.NET Framework 4.x required)."
}

New-Item -ItemType Directory -Force -Path $LibDir, $DistDir | Out-Null

$CoreDll = Join-Path $LibDir "Microsoft.Web.WebView2.Core.dll"
$WpfDll = Join-Path $LibDir "Microsoft.Web.WebView2.Wpf.dll"
$LoaderDll = Join-Path $LibDir "WebView2Loader.dll"

if (!(Test-Path $CoreDll) -or !(Test-Path $WpfDll) -or !(Test-Path $LoaderDll)) {
    Write-Host "Downloading Microsoft.Web.WebView2 NuGet package..." -ForegroundColor Cyan
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $Nupkg = Join-Path $Root "lib\webview2.nupkg.zip"
    $PkgDir = Join-Path $Root "lib\webview2_pkg"
    Invoke-WebRequest -Uri "https://www.nuget.org/api/v2/package/Microsoft.Web.WebView2" -OutFile $Nupkg -UseBasicParsing
    Expand-Archive -Path $Nupkg -DestinationPath $PkgDir -Force
    Copy-Item (Join-Path $PkgDir "lib\net462\Microsoft.Web.WebView2.Core.dll") $CoreDll -Force
    Copy-Item (Join-Path $PkgDir "lib\net462\Microsoft.Web.WebView2.Wpf.dll") $WpfDll -Force
    Copy-Item (Join-Path $PkgDir "runtimes\win-x64\native\WebView2Loader.dll") $LoaderDll -Force
    Remove-Item $Nupkg, $PkgDir -Recurse -Force
}

if (!(Test-Path $IconPath)) {
    Add-Type -AssemblyName System.Drawing
    $bmp = New-Object System.Drawing.Bitmap 64, 64
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::FromArgb(255, 16, 16, 26))
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 139, 92, 246)), 4
    $g.DrawRectangle($pen, 18, 8, 28, 48)
    $brush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 139, 92, 246))
    $g.FillRectangle($brush, 23, 15, 18, 30)
    $dot = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 16, 185, 129))
    $g.FillEllipse($dot, 29, 48, 6, 6)
    $g.Dispose()
    $hIcon = $bmp.GetHicon()
    $icon = [System.Drawing.Icon]::FromHandle($hIcon)
    $fs = [System.IO.File]::Create($IconPath)
    $icon.Save($fs)
    $fs.Close()
    $bmp.Dispose()
}

$WpfRefDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
$CsFiles = Get-ChildItem $SrcDir -Filter "*.cs" | ForEach-Object { $_.FullName }

$Args = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/out:$OutExe",
    "/win32icon:$IconPath",
    "/win32manifest:$ManifestPath",
    "/reference:System.dll",
    "/reference:System.Core.dll",
    "/reference:System.Drawing.dll",
    "/reference:System.Windows.Forms.dll",
    "/reference:System.Net.Http.dll",
    "/reference:System.IO.Compression.dll",
    "/reference:System.IO.Compression.FileSystem.dll",
    "/reference:System.Web.Extensions.dll",
    "/reference:System.Xaml.dll",
    "/reference:$WpfRefDir\WindowsBase.dll",
    "/reference:$WpfRefDir\PresentationCore.dll",
    "/reference:$WpfRefDir\PresentationFramework.dll",
    "/reference:$CoreDll",
    "/reference:$WpfDll",
    "/resource:$UiFile,ScrcpyGui.ui.index.html",
    "/resource:$CoreDll,ScrcpyGui.lib.Microsoft.Web.WebView2.Core.dll",
    "/resource:$WpfDll,ScrcpyGui.lib.Microsoft.Web.WebView2.Wpf.dll",
    "/resource:$LoaderDll,ScrcpyGui.lib.WebView2Loader.dll"
) + $CsFiles

Write-Host "Compiling standalone ScrcpyGui.exe..." -ForegroundColor Cyan
& $Csc @Args
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

# Authenticode code-signing as CN=moon-light-code
$Cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert -ErrorAction SilentlyContinue |
    Where-Object { $_.Subject -like "*CN=moon-light-code*" -and $_.NotAfter -gt (Get-Date) } |
    Select-Object -First 1

if (!$Cert) {
    Write-Host "Creating Authenticode CodeSigning certificate for CN=moon-light-code..." -ForegroundColor Cyan
    $Cert = New-SelfSignedCertificate `
        -Type CodeSigningCert `
        -Subject "CN=moon-light-code, O=moon-light-code, OU=GitHub" `
        -FriendlyName "moon-light-code Code Signing" `
        -KeyExportPolicy Exportable `
        -KeyLength 2048 `
        -HashAlgorithm SHA256 `
        -NotAfter (Get-Date).AddYears(5) `
        -CertStoreLocation "Cert:\CurrentUser\My"
}

Export-Certificate -Cert $Cert -FilePath $OutCer -Force | Out-Null

$Signed = $false
foreach ($Ts in @("http://timestamp.digicert.com", "http://timestamp.sectigo.com")) {
    try {
        $sigRes = Set-AuthenticodeSignature -FilePath $OutExe -Certificate $Cert -HashAlgorithm SHA256 -TimestampServer $Ts -ErrorAction Stop
        if ($sigRes.SignerCertificate) {
            Write-Host "Signed ScrcpyGui.exe ($($sigRes.SignerCertificate.Subject)) with timestamp $Ts" -ForegroundColor Green
            $Signed = $true
            break
        }
    }
    catch { }
}
if (!$Signed) {
    $sigRes = Set-AuthenticodeSignature -FilePath $OutExe -Certificate $Cert -HashAlgorithm SHA256
    Write-Host "Signed ScrcpyGui.exe ($($sigRes.SignerCertificate.Subject))" -ForegroundColor Green
}

if (Test-Path $OutZip) { Remove-Item $OutZip -Force }
Compress-Archive -Path $OutExe -DestinationPath $OutZip -Force
$ExeHash = (Get-FileHash $OutExe -Algorithm SHA256).Hash.ToLowerInvariant()
$ZipHash = (Get-FileHash $OutZip -Algorithm SHA256).Hash.ToLowerInvariant()

Write-Host "Build EXE: $OutExe ($([math]::Round((Get-Item $OutExe).Length / 1KB, 1)) KB) [sha256: $ExeHash]" -ForegroundColor Green
Write-Host "Release ZIP (EXE only): $OutZip ($([math]::Round((Get-Item $OutZip).Length / 1KB, 1)) KB) [sha256: $ZipHash]" -ForegroundColor Green
