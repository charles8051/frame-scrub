[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$FrameFlowDir,

    [Parameter(Mandatory = $false)]
    [string]$OutputDir,

    [Parameter(Mandatory = $false)]
    [string]$Version = "0.20.0-local.1",

    [Parameter(Mandatory = $false)]
    [string]$AvaloniaVersion = "12.*",

    [Parameter(Mandatory = $false)]
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot ".local-nuget"
}

$resolvedSource = (Resolve-Path $FrameFlowDir).Path
if (-not (Test-Path (Join-Path $resolvedSource "src"))) {
    throw "FrameFlowDir '$resolvedSource' does not contain a 'src' directory."
}

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$resolvedOutput = (Resolve-Path $OutputDir).Path

# Projects required for playback, decoding, video operators, Avalonia views, OpenAL audio,
# and test-time synthetic MP4 encoding. Order follows dependency order.
$projects = @(
    "FrameFlow.Graph",
    "FrameFlow.Media",
    "FrameFlow.Native",
    "FrameFlow.Decoding",
    "FrameFlow.Video",
    "FrameFlow.Playback",
    "FrameFlow.Player",
    "FrameFlow.Avalonia",
    "FrameFlow.Audio",
    "FrameFlow.Audio.OpenAL",
    "FrameFlow.Encoding"
)

Write-Host "Packing FrameFlow packages ($Version, Avalonia $AvaloniaVersion) from $resolvedSource into $resolvedOutput"

foreach ($name in $projects) {
    $csproj = Join-Path $resolvedSource "src\$name\$name.csproj"
    if (-not (Test-Path $csproj)) {
        throw "Expected project file not found: $csproj"
    }

    Write-Host "  Packing $name..."
    & dotnet pack $csproj `
        -c $Configuration `
        --output $resolvedOutput `
        -p:MinVerVersionOverride=$Version `
        -p:Version=$Version `
        -p:PackageVersion=$Version `
        -p:IsPackable=true `
        -p:FrameFlowLocalFeedDisable=true `
        -p:FrameFlowAvaloniaVersion=$AvaloniaVersion `
        -p:GeneratePackageOnBuild=false `
        -nologo `
        -v minimal

    if ($LASTEXITCODE -ne 0) {
        throw "dotnet pack failed for $name (exit code $LASTEXITCODE)."
    }
}

Write-Host "Done. Packed $($projects.Count) packages into $resolvedOutput."
