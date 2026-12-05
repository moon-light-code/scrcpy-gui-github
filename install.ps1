param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA "moon-light-code\ScrcpyGui"),
    [switch]$NoLaunch
)

$ErrorActionPreference = "Stop"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$Repo = "moon-light-code/scrcpy-gui-github"
$ApiUrl = "https://api.github.com/repos/$Repo/releases/latest"

Write-Host "Fetching latest SCRCPY GUI release from github.com/$Repo..." -ForegroundColor Cyan
$Release = Invoke-RestMethod -Uri $ApiUrl -Headers @{ "User-Agent" = "ScrcpyGui-Installer/1.1" }
$ZipAsset = $Release.assets | Where-Object { $_.name -match "^ScrcpyGui-win64.*\.zip$" } | Select-Object -First 1

if (!$ZipAsset) {
    throw "No Windows x64 release ZIP found in $($Release.tag_name)."
}

$TempZip = Join-Path $env:TEMP ("ScrcpyGui_" + [guid]::NewGuid().ToString("N") + ".zip")
try {
    Write-Host "Downloading $($ZipAsset.name) ($($Release.tag_name))..." -ForegroundColor Cyan
    Invoke-WebRequest -Uri $ZipAsset.browser_download_url -OutFile $TempZip -UseBasicParsing

    if ($ZipAsset.digest -and $ZipAsset.digest.StartsWith("sha256:")) {
        $Expected = $ZipAsset.digest.Substring(7).Trim().ToLowerInvariant()
        $Actual = (Get-FileHash $TempZip -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($Expected -ne $Actual) {
            throw "SHA-256 mismatch! Expected $Expected, got $Actual"
        }
        Write-Host "Verified SHA-256: $Actual" -ForegroundColor Green
    }

    New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
    Expand-Archive -Path $TempZip -DestinationPath $InstallDir -Force
}
finally {
    if (Test-Path $TempZip) { Remove-Item $TempZip -Force }
}

$ExePath = Join-Path $InstallDir "ScrcpyGui.exe"
if (!(Test-Path $ExePath)) {
    throw "ScrcpyGui.exe was not found in extracted package."
}

Unblock-File -Path $ExePath -ErrorAction SilentlyContinue
$Sig = Get-AuthenticodeSignature -FilePath $ExePath
if ($Sig.SignerCertificate) {
    Write-Host "Binary Signature: $($Sig.SignerCertificate.Subject) [$($Sig.Status)]" -ForegroundColor Cyan
}

# Create Start Menu & Desktop shortcuts
try {
    $WshShell = New-Object -ComObject WScript.Shell
    $StartMenuDir = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\moon-light-code"
    New-Item -ItemType Directory -Force -Path $StartMenuDir | Out-Null

    foreach ($LinkPath in @(
        (Join-Path $StartMenuDir "SCRCPY GUI.lnk"),
        (Join-Path ([Environment]::GetFolderPath("Desktop")) "SCRCPY GUI.lnk")
    )) {
        $Shortcut = $WshShell.CreateShortcut($LinkPath)
        $Shortcut.TargetPath = $ExePath
        $Shortcut.WorkingDirectory = $InstallDir
        $Shortcut.Description = "SCRCPY GUI // GitHub Edition (moon-light-code)"
        $Shortcut.Save()
    }
    Write-Host "Created Start Menu & Desktop shortcuts." -ForegroundColor Green
}
catch {
    Write-Warning "Could not create shortcut: $($_.Exception.Message)"
}

Write-Host "Installed SCRCPY GUI to: $ExePath" -ForegroundColor Green
if (!$NoLaunch) {
    Start-Process -FilePath $ExePath
}
