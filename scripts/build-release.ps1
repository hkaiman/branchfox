param(
    [string]$Version
)

$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
    if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }

    if (-not $Version) {
        [xml]$project = Get-Content BranchFox.csproj
        $Version = ($project.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)
    }
    if (-not $Version) { $Version = '0.0.0' }

    # 1. Standalone: self-contained single-file exe (recommended; no runtime install needed)
    $out = 'dist\win-x64'
    & $dotnet publish -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=None -p:DebugSymbols=false -p:Version=$Version `
        -o $out -nologo -v minimal
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish (standalone) failed ($LASTEXITCODE)" }

    $zip = "dist\BranchFox-v$Version-win-x64.zip"
    if (Test-Path $zip) { Remove-Item $zip -Force }
    Compress-Archive -Path (Join-Path $out 'BranchFox.exe') -DestinationPath $zip
    $size = [math]::Round((Get-Item $zip).Length / 1MB, 1)
    Write-Output "Built $zip ($size MB) [standalone, self-contained]"

    # 2. Lite: framework-dependent single-file exe with ReadyToRun (requires .NET 10 Desktop Runtime)
    $outLite = 'dist\win-x64-lite'
    & $dotnet publish -c Release -r win-x64 --self-contained false `
        -p:PublishSingleFile=true -p:PublishReadyToRun=true `
        -p:DebugType=None -p:DebugSymbols=false -p:Version=$Version `
        -o $outLite -nologo -v minimal
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish (lite) failed ($LASTEXITCODE)" }

    $zipLite = "dist\BranchFox-v$Version-win-x64-lite.zip"
    if (Test-Path $zipLite) { Remove-Item $zipLite -Force }
    Compress-Archive -Path (Join-Path $outLite 'BranchFox.exe') -DestinationPath $zipLite
    $sizeLite = [math]::Round((Get-Item $zipLite).Length / 1MB, 2)
    Write-Output "Built $zipLite ($sizeLite MB) [lite, requires .NET 10 Desktop Runtime]"
}
finally {
    Pop-Location
}
