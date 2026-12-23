param(
    [string]$Version
)

$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if (-not $Version) {
        [xml]$project = Get-Content BranchFox.csproj
        $Version = ($project.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)
    }
    if (-not $Version) { $Version = '0.0.0' }

    $out = 'dist\win-x64'
    dotnet publish -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=None -p:DebugSymbols=false -p:Version=$Version `
        -o $out -nologo -v minimal
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

    $zip = "dist\BranchFox-v$Version-win-x64.zip"
    if (Test-Path $zip) { Remove-Item $zip -Force }
    Compress-Archive -Path (Join-Path $out 'BranchFox.exe') -DestinationPath $zip

    $size = [math]::Round((Get-Item $zip).Length / 1MB, 1)
    Write-Output "Built $zip ($size MB)"
}
finally {
    Pop-Location
}
