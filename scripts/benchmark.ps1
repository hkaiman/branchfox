param(
    [int]$Commits = 20000,
    [int]$Runs = 2,
    [string]$Exe = 'dist\win-x64\BranchFox.exe',
    [int]$IdleSeconds = 4,
    [switch]$KeepRepo
)

$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if (-not (Test-Path $Exe)) { throw "Executable not found: $Exe (run scripts\build-release.ps1 first)" }
    $exePath = (Resolve-Path $Exe).Path
    $localDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
    if (-not $env:DOTNET_ROOT -and (Test-Path (Join-Path $localDotnet 'dotnet.exe'))) { $env:DOTNET_ROOT = $localDotnet }

    $benchRoot = Join-Path $env:TEMP 'opencode'
    New-Item -ItemType Directory -Force -Path $benchRoot | Out-Null
    $repo = Join-Path $benchRoot "BranchFoxBench-$Commits"

    if (-not (Test-Path (Join-Path $repo '.git'))) {
        if (Test-Path $repo) { Remove-Item $repo -Recurse -Force }
        New-Item -ItemType Directory -Path $repo | Out-Null
        Write-Output "Generating synthetic repo with $Commits commits (git fast-import)..."
        $stream = Join-Path $benchRoot 'bench.fastimport'
        $sb = New-Object System.Text.StringBuilder
        $baseTime = 1700000000
        $n = $Commits
        for ($i = 1; $i -le $n; $i++) {
            $msg = "bench commit $i"
            $msgLen = [System.Text.Encoding]::UTF8.GetByteCount($msg)
            $content = "line $i`n"
            $contentLen = [System.Text.Encoding]::UTF8.GetByteCount($content)
            $bmark = $i
            $cmark = $n + $i
            [void]$sb.Append("blob`nmark :$bmark`ndata $contentLen`n$content")
            [void]$sb.Append("commit refs/heads/main`nmark :$cmark`ncommitter Bench <bench@example.com> $($baseTime + $i) +0000`ndata $msgLen`n$msg`n")
            if ($i -gt 1) { [void]$sb.Append("from :$($cmark - 1)`n") }
            [void]$sb.Append("M 100644 :$bmark file$($i % 25).txt`n`n")
        }
        [System.IO.File]::WriteAllText($stream, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))
        Push-Location $repo
        try {
            git init -q -b main
            cmd /c ('git fast-import --quiet < "' + $stream + '"')
            git reset -q --hard
        }
        finally { Pop-Location }
        Remove-Item $stream -Force
    }

    Write-Output ""
    Write-Output "BranchFox benchmark ??? repo: $repo"
    $gitLog = Measure-Command { git -C $repo log --oneline -n 400 | Out-Null }
    $gitStatus = Measure-Command { git -C $repo status --porcelain | Out-Null }
    Write-Output ("git CLI baseline: log -n 400 = {0:F0} ms, status = {1:F0} ms" -f $gitLog.TotalMilliseconds, $gitStatus.TotalMilliseconds)

    foreach ($run in 1..$Runs) {
        Get-Process BranchFox -ErrorAction SilentlyContinue | Stop-Process -Force
        Start-Sleep -Milliseconds 400
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $p = Start-Process -FilePath $exePath -ArgumentList "`"$repo`"" -PassThru
        $ready = $false
        while ($sw.Elapsed.TotalSeconds -lt 30) {
            Start-Sleep -Milliseconds 50
            $p.Refresh()
            if ($p.HasExited) { break }
            if ($p.MainWindowHandle -ne 0) { $ready = $true; break }
        }
        $startup = $sw.ElapsedMilliseconds
        Start-Sleep -Seconds $IdleSeconds
        $p.Refresh()
        $ws = [math]::Round($p.WorkingSet64 / 1MB, 1)
        $priv = [math]::Round($p.PrivateMemorySize64 / 1MB, 1)
        $cpu = [math]::Round($p.TotalProcessorTime.TotalMilliseconds, 0)
        Write-Output ("run {0}: window={1} startup={2} ms  workingSet={3} MB  private={4} MB  cpu={5} ms  threads={6}" -f $run, $ready, $startup, $ws, $priv, $cpu, $p.Threads.Count)
        if (-not $p.HasExited) {
            $p.CloseMainWindow() | Out-Null
            if (-not $p.WaitForExit(2000)) { $p.Kill() }
        }
    }
    Get-Process BranchFox -ErrorAction SilentlyContinue | Stop-Process -Force

    if (-not $KeepRepo) {
        Get-ChildItem $repo -Recurse -Force -File -ErrorAction SilentlyContinue | ForEach-Object { $_.IsReadOnly = $false }
        Remove-Item $repo -Recurse -Force -ErrorAction SilentlyContinue
    }
}
finally {
    Pop-Location
}

