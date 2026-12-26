param(
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$projectRoot = $PSScriptRoot
$publishDirectory = Join-Path $projectRoot "publish"
$installerScript = Join-Path $projectRoot "automark.iss"

Write-Host "Publishing AutoMark..."
dotnet publish (Join-Path $projectRoot "AutoMark.csproj") `
    --configuration $Configuration `
    --runtime win-x64 `
    --self-contained true `
    "-p:Platform=x64" `
    --output $publishDirectory
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$compiler = Get-Command iscc.exe -ErrorAction SilentlyContinue
if (-not $compiler) {
    $candidatePaths = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    )

    foreach ($candidatePath in $candidatePaths) {
        if ($candidatePath -and (Test-Path $candidatePath)) {
            $compiler = $candidatePath
            break
        }
    }
}

if (-not $compiler) {
    throw "Inno Setup is not installed. Install it with 'winget install JRSoftware.InnoSetup', then rerun this script."
}

$compilerPath = if ($compiler.PSObject.Properties.Name -contains "Source") { $compiler.Source } else { $compiler }

Write-Host "Building installer..."
& $compilerPath "/Qp" $installerScript
if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup failed with exit code $LASTEXITCODE."
}

Write-Host "Installer created: $(Join-Path $projectRoot 'Output\AutoMark-Setup.exe')"
