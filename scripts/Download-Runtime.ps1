$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $PSScriptRoot
$Runtime = Join-Path $Root "Belal.App\Assets\Runtime"
$Url = "https://github.com/ValdikSS/GoodbyeDPI/releases/download/0.2.3rc3/goodbyedpi-0.2.3rc3-2.zip"

$Expected = @{
    "goodbyedpi.exe" = "8D412B094BB9C137FF25BA9A794D1122ECC84BB776DEBFF6C249723A13CC31CD"
    "WinDivert.dll" = "6110BFA44667405179C3E15E12AF1B62037E447ED59B054B19042032995E6C7E"
    "WinDivert64.sys" = "E69B5BA3F0CD6CFB2983E442636E7F0B342B61B15264B0328317D4559C82CF50"
}

$Work = Join-Path $env:TEMP ("Belal-Runtime-" + [guid]::NewGuid().ToString("N"))

try {
    New-Item -ItemType Directory -Path $Work | Out-Null

    $Zip = Join-Path $Work "goodbyedpi.zip"

    Write-Host "Downloading official GoodbyeDPI release..."
    Invoke-WebRequest -Uri $Url -OutFile $Zip -UseBasicParsing

    Write-Host "Extracting archive..."
    Expand-Archive -Path $Zip -DestinationPath $Work

    $Source = Join-Path $Work "goodbyedpi-0.2.3rc3-2\x86_64"

    foreach ($File in $Expected.Keys) {
        $Path = Join-Path $Source $File

        if (-not (Test-Path $Path)) {
            throw "Missing runtime file: $File"
        }

        $Actual = (Get-FileHash $Path -Algorithm SHA256).Hash

        if ($Actual -ne $Expected[$File]) {
            throw "SHA-256 verification failed for $File"
        }

        Write-Host "Verified: $File" -ForegroundColor Green
    }

    New-Item -ItemType Directory -Force -Path $Runtime | Out-Null

    foreach ($File in $Expected.Keys) {
        Copy-Item (Join-Path $Source $File) (Join-Path $Runtime $File) -Force
    }

    Write-Host "`nAll runtime files installed and verified." -ForegroundColor Green
}
finally {
    Remove-Item $Work -Recurse -Force -ErrorAction SilentlyContinue
}
