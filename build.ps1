param(
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Runtime = "win-x64",

    [ValidatePattern("^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$")]
    [string]$Version
)

$ErrorActionPreference = "Stop"
$projectPath = Join-Path $PSScriptRoot "src\DuckDNSClient\DuckDNSClient.csproj"
$publishArguments = @(
    $projectPath
    "--configuration", "Release"
    "--runtime", $Runtime
    "--self-contained", "true"
    "--output", (Join-Path $PSScriptRoot "dist\$Runtime")
    "-p:PublishSingleFile=true"
    "-p:EnableCompressionInSingleFile=true"
    "-p:IncludeNativeLibrariesForSelfExtract=true"
)

if ($Version) {
    $publishArguments += "-p:Version=$Version"
}

dotnet publish @publishArguments

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

Write-Host ""
Write-Host "Build complete:"
Write-Host (Join-Path $PSScriptRoot "dist\$Runtime\DuckDNSClient.exe")
