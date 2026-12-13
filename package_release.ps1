param(
    [string]$BuildDir = (Join-Path $PSScriptRoot "build"),
    [string]$OutputZip = ""
)

$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.IO.Compression.FileSystem

$BuildDir = [System.IO.Path]::GetFullPath($BuildDir)
if ([string]::IsNullOrWhiteSpace($OutputZip)) {
    $OutputZip = Join-Path $BuildDir "HelloVSRG-Windows-x64-Release.zip"
}
$OutputZip = [System.IO.Path]::GetFullPath($OutputZip)

# Only these top-level entries are allowed in a clean release package.
$allowedTopLevel = @(
    "HelloVSRG.exe",
    "HelloVSRG.pck",
    "data_HelloVSRG_windows_x86_64",
    "README.txt"
)

$requiredFiles = @("HelloVSRG.exe", "HelloVSRG.pck")
foreach ($name in $requiredFiles) {
    $path = Join-Path $BuildDir $name
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Missing build file: $path"
    }
}
$dataDir = Join-Path $BuildDir "data_HelloVSRG_windows_x86_64"
if (-not (Test-Path -LiteralPath $dataDir -PathType Container)) {
    throw "Missing build directory: $dataDir"
}

$stage = Join-Path ([System.IO.Path]::GetTempPath()) "HelloVSRG_release_package"
if (Test-Path -LiteralPath $stage) {
    Remove-Item -LiteralPath $stage -Recurse -Force
}
New-Item -ItemType Directory -Path $stage | Out-Null

try {
    Copy-Item -LiteralPath (Join-Path $BuildDir "HelloVSRG.exe") -Destination $stage
    Copy-Item -LiteralPath (Join-Path $BuildDir "HelloVSRG.pck") -Destination $stage
    Copy-Item -LiteralPath $dataDir -Destination $stage -Recurse

    # Do not copy Mapset, Skin, Cache, HudAssets or any settings/config files.
    # The game creates the empty data folders on first launch.
    $readme = Join-Path $PSScriptRoot "PACKAGE_README.txt"
    if (Test-Path -LiteralPath $readme) {
        Copy-Item -LiteralPath $readme -Destination (Join-Path $stage "README.txt")
    }

    if (Test-Path -LiteralPath $OutputZip) {
        Remove-Item -LiteralPath $OutputZip -Force
    }
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $stage, $OutputZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

    # Fail closed if an unexpected user-data directory ever slips into the package.
    $zip = [System.IO.Compression.ZipFile]::OpenRead($OutputZip)
    try {
        foreach ($entry in $zip.Entries) {
            $top = ($entry.FullName -replace "\\", "/").Split("/")[0]
            if ($allowedTopLevel -notcontains $top) {
                throw "Clean package check failed: unexpected entry '$($entry.FullName)'"
            }
            if ($entry.FullName -match "(^|/)(settings\.cfg|keys\.cfg|Mapset/|Skin/|Cache/|HudAssets/)") {
                throw "Clean package check failed: user data entry '$($entry.FullName)'"
            }
        }
    }
    finally {
        $zip.Dispose()
    }

    $sizeMb = [math]::Round((Get-Item -LiteralPath $OutputZip).Length / 1MB, 2)
    Write-Host "Clean release package created:"
    Write-Host "  $OutputZip ($sizeMb MB)"
    Write-Host "  Included: HelloVSRG.exe, HelloVSRG.pck, data_HelloVSRG_windows_x86_64, README.txt"
    Write-Host "  Excluded: Mapset, Skin, Cache, HudAssets, settings/config files"
}
finally {
    if (Test-Path -LiteralPath $stage) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}
