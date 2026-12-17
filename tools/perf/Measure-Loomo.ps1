#Requires -Version 7
<#
.SYNOPSIS
  Loomo の起動時間とメモリを、毎回同じ部屋で数回測って中央値とばらつきを出す。

.DESCRIPTION
  Release のビルドを、専用のデータと専用の作業フォルダー（%TEMP%\Loomo-perf）で起こしては止めるのを繰り返す。
  部屋はいつも同じ：エディタ（.txt 1 つ）・ブラウザ（手元の小さなページ 1 つ）・ターミナル 1 つを分割で並べる。
  最初の 1 回は慣らし（WebView2 のプロファイル作り・ディスクのキャッシュ）で、数えない。

  普段使いの Loomo には触らない：
  - 端末の常駐ホストを使わず（persistentTerminalSessions=false）、MCP の窓口も出さない（claudeCodeIdeIntegration=false）。
    どちらも起動中の Loomo すべてで共有しているもの。
  - 終わりは自分が起こしたプロセスの木だけを止める。ふつうに閉じると常駐ホストへ「終わる」と伝わり、ほかに Loomo が
    いなければ残っているシェルまで片づけてしまう（PtyHostClient.Leave）。

  測るあいだ窓が前に出る。ほかの重い仕事（ビルド・テスト）と同時に回すと値が荒れる。

  -Baseline に前の結果を渡すと項目ごとに比べる。「改善」「悪化」と言うのは、中央値の差が、両方のばらつきの大きいほうと
  下限（-MinChangePercent）の両方を超えたときだけ。ばらつきは中央値からのずれの中央値（MAD）で見る——最小〜最大の幅だと、
  1 回だけ遅かった外れ値が幅を広げ、1 秒を超える悪化まで「差なし」になった（2026-12-17）。
  ばらつきが -MaxNoisePercent を超えて荒れていたら「差なし」ではなく「判定できない」。測り直す。
  CPU 時間は同じビルドでも 3 割ほど揺れるので参考値（判定しない）。

  終了コード：0＝悪化なし、2＝悪化あり、3＝悪化は無いが判定できない項目がある。

.EXAMPLE
  pwsh tools/perf/Measure-Loomo.ps1 -Label before
  pwsh tools/perf/Measure-Loomo.ps1 -Label after -Baseline artifacts\perf\before.json
  pwsh tools/perf/Measure-Loomo.ps1 -Label after -Baseline artifacts\perf\before.json -CompareOnly
#>
[CmdletBinding()]
param(
    [ValidateRange(1, 100)][int]$Runs = 5,
    # 結果の名前。artifacts\perf\<Label>.json に書く。
    [ValidatePattern('^[\w.-]+$')][string]$Label = (Get-Date -Format 'yyyyMMdd-HHmmss'),
    # 比べる相手（前にこのスクリプトが書いた JSON）。
    [string]$Baseline,
    [switch]$NoBuild,
    # 初フレームのあと、メモリを読むまで待つ秒数。
    [ValidateRange(1, 300)][int]$SettleSeconds = 12,
    # これ未満の差は、ばらつきを超えていても「差なし」とする。
    [double]$MinChangePercent = 3,
    # ばらつきがこれを超えたら「差なし」と言わない。
    [double]$MaxNoisePercent = 15,
    # 測らずに、前に書いた <Label>.json を -Baseline と比べ直す。
    [switch]$CompareOnly,
    # 慣らしの回の窓を撮って、部屋がそろっているか目で確かめる。
    [string]$ShotPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$exe = Join-Path $repo 'src\Loomo.App\bin\Release\sk0ya.Loomo.App.exe'
$work = Join-Path ([IO.Path]::GetTempPath()) 'Loomo-perf'
$data = Join-Path $work 'data'
$room = Join-Path $work 'room'
$workspaceId = '10000000-0000-4000-8000-000000000001'

# 項目は「小さいほど良い」ものだけにする。
$metrics = [ordered]@{
    firstFrameMs = '初フレーム (ms)'
    restoredMs   = '部屋の復元まで (ms)'
    appCpuMs     = '本体の CPU 時間 (ms)'
    appMB        = '本体のメモリ (MB)'
    webViewMB    = 'WebView2 のメモリ (MB)'
}
$referenceOnly = @('appCpuMs')

function New-Room {
    # 中身は毎回同じ。リポジトリの中身で値が動かないよう、Loomo 自身は開かない。
    if (Test-Path $room) { Remove-Item $room -Recurse -Force }
    foreach ($p in 1..20) {
        $dir = Join-Path $room ('src\part-{0:00}' -f $p)
        New-Item -ItemType Directory -Force $dir | Out-Null
        foreach ($f in 1..10) {
            $lines = 1..200 | ForEach-Object { "part $p file $f line $_ : the quick brown fox jumps over the lazy dog" }
            [IO.File]::WriteAllLines((Join-Path $dir ('notes-{0:00}.txt' -f $f)), [string[]]$lines)
        }
    }
    [IO.File]::WriteAllText((Join-Path $room 'page.html'), '<!doctype html><meta charset="utf-8"><title>page</title><h1>page</h1>')
    git -C $room init -q
    git -C $room add -A
    git -C $room -c user.name=perf -c user.email=perf@example.invalid -c commit.gpgsign=false commit -q -m room
    if ($LASTEXITCODE -ne 0) { throw '計測用の部屋のリポジトリを作れませんでした。' }
}

function Reset-Data {
    # WebView2 のプロファイルだけ残す（作り直すと毎回「初めての起動」を測ることになる）。
    New-Item -ItemType Directory -Force $data | Out-Null
    Get-ChildItem $data -Force | Where-Object Name -ne 'WebView2' | Remove-Item -Recurse -Force
    $now = [DateTime]::UtcNow.ToString('o')
    @{ persistentTerminalSessions = $false; claudeCodeIdeIntegration = $false; gitAutoFetch = $false } |
        ConvertTo-Json | Set-Content (Join-Path $data 'settings.json') -Encoding utf8NoBOM
    @{ left = 80; top = 80; right = 1360; bottom = 880; shape = 'Normal' } |
        ConvertTo-Json | Set-Content (Join-Path $data 'window.json') -Encoding utf8NoBOM
    @{ version = 2; activeWorkspaceId = $workspaceId
       workspaces = @(@{ id = $workspaceId; rootPath = $room; name = 'room'; lastUsedUtc = $now; pinned = $false; additionalFolders = @() }) } |
        ConvertTo-Json -Depth 5 | Set-Content (Join-Path $data 'workspaces.json') -Encoding utf8NoBOM
    $stateDir = Join-Path $data "workspaces\$($workspaceId.Replace('-', ''))"
    New-Item -ItemType Directory -Force $stateDir | Out-Null
    (Get-Content (Join-Path $PSScriptRoot 'room.state.json') -Raw).
        Replace('{{ROOT_URL}}', $room.Replace('\', '/')).Replace('{{ROOT}}', $room.Replace('\', '\\')) |
        Set-Content (Join-Path $stateDir 'state.json') -Encoding utf8NoBOM
}

function Get-Tree([int]$rootId) {
    $children = Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId | Group-Object ParentProcessId -AsHashTable
    $queue = [Collections.Generic.Queue[int]]::new(); $queue.Enqueue($rootId)
    while ($queue.Count) {
        $id = $queue.Dequeue(); $id
        if ($children.ContainsKey([uint32]$id)) { foreach ($c in $children[[uint32]$id]) { $queue.Enqueue([int]$c.ProcessId) } }
    }
}

function Read-Mark([string]$name) {
    $log = Join-Path $data 'startup.log'
    if (-not (Test-Path $log)) { return $null }
    $hit = Select-String -Path $log -Pattern "^\s*(\d+) ms .*$([regex]::Escape($name))" | Select-Object -First 1
    if ($hit) { [int]$hit.Matches[0].Groups[1].Value }
}

function Invoke-Run([string]$shot) {
    Reset-Data
    $start = [Diagnostics.ProcessStartInfo]::new($exe)
    $start.UseShellExecute = $false
    $start.WorkingDirectory = $room
    # Loomo のターミナルから測ると、そのタブの LOOMO_* が付いてくる。
    foreach ($key in @($start.Environment.Keys | Where-Object { $_ -like 'LOOMO_*' })) { [void]$start.Environment.Remove($key) }
    $start.Environment['LOOMO_DATA_DIR'] = $data
    $start.Environment['LOOMO_STARTUP_PROFILE'] = '1'
    $process = [Diagnostics.Process]::Start($start)
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds(60)
        while ($null -eq (Read-Mark 'ContentRendered') -or $null -eq (Read-Mark 'OnLoaded 完了')) {
            if ($process.HasExited) { throw "Loomo が起動の途中で終わりました（終了コード $($process.ExitCode)）。" }
            if ([DateTime]::UtcNow -gt $deadline) { throw '60 秒たっても部屋が出ませんでした。' }
            Start-Sleep -Milliseconds 250
        }
        Start-Sleep -Seconds $SettleSeconds
        $process.Refresh()
        if ($process.HasExited) { throw '落ち着くのを待つ間に Loomo が終わりました。' }
        if (Test-Path (Join-Path $data 'crash.log')) { throw "例外が出ています: $(Join-Path $data 'crash.log')" }
        $webView = @(Get-Process -Id @(Get-Tree $process.Id) -ErrorAction SilentlyContinue | Where-Object ProcessName -eq 'msedgewebview2')
        # WebView2 が居ない回は「軽くなった」のではなく、部屋がそろっていない。
        if ($webView.Count -eq 0) { throw 'ブラウザの WebView2 が起きていません。部屋が復元されていない疑いがあります。' }
        $run = [ordered]@{
            firstFrameMs = Read-Mark 'ContentRendered'
            restoredMs   = Read-Mark 'OnLoaded 完了'
            appCpuMs     = [math]::Round($process.TotalProcessorTime.TotalMilliseconds)
            appMB        = [math]::Round($process.PrivateMemorySize64 / 1MB, 1)
            webViewMB    = [math]::Round(($webView | Measure-Object PrivateMemorySize64 -Sum).Sum / 1MB, 1)
        }
        if ($shot) {
            Import-Module (Join-Path $repo 'tools\ui\LoomoUi.psm1') -Force
            $env:LOOMO_UI_PID = $process.Id
            try { Save-LoomoShot -Title 'Loomo' -Path $shot | Out-Null } finally { $env:LOOMO_UI_PID = $null }
        }
        [pscustomobject]$run
    }
    finally {
        if (-not $process.HasExited) { $process.Kill($true); [void]$process.WaitForExit(10000) }
        $process.Dispose()
        Start-Sleep -Seconds 2   # WebView2 がプロファイルを放すまで
    }
}

function Get-Median([double[]]$values) {
    $sorted = @($values | Sort-Object)
    $mid = [int][math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2) { $sorted[$mid] } else { ($sorted[$mid - 1] + $sorted[$mid]) / 2 }
}

function Get-Summary($runs, [string]$key) {
    $values = [double[]]@($runs | ForEach-Object { $_.$key })
    $median = Get-Median $values
    $mad = Get-Median ([double[]]@($values | ForEach-Object { [math]::Abs($_ - $median) }))
    $range = $values | Measure-Object -Minimum -Maximum
    # 1.4826 は MAD を標準偏差の目盛りに直す係数。その 3 倍をばらつきとする。
    [pscustomobject]@{ median = $median; min = $range.Minimum; max = $range.Maximum; noise = [math]::Round(3 * 1.4826 * $mad, 1) }
}

$before = if ($Baseline) { Get-Content $Baseline -Raw | ConvertFrom-Json }
$outDir = Join-Path $repo 'artifacts\perf'
$outFile = Join-Path $outDir "$Label.json"
if ($CompareOnly -and -not $before) { throw '-CompareOnly には -Baseline が要ります。' }

if (-not $CompareOnly) {
    if (-not $NoBuild) {
        $env:MSBUILDDISABLENODEREUSE = '1'
        Write-Host 'Release でビルドしています…' -ForegroundColor Cyan
        dotnet build (Join-Path $repo 'src\Loomo.App\Loomo.App.csproj') -c Release -nologo -v:quiet
        if ($LASTEXITCODE -ne 0) { throw "ビルドに失敗しました（終了コード $LASTEXITCODE）。" }
    }
    if (-not (Test-Path $exe)) { throw "$exe がありません。-NoBuild を外してください。" }

    New-Item -ItemType Directory -Force $work | Out-Null
    New-Room
    Write-Host '慣らし（数えない）…'
    Invoke-Run $ShotPath | Out-Null
    $results = foreach ($i in 1..$Runs) {
        $run = Invoke-Run
        Write-Host ("{0}/{1}  {2}" -f $i, $Runs, (($metrics.Keys | ForEach-Object { "$_=$($run.$_)" }) -join '  '))
        $run
    }

    $summary = [ordered]@{}
    foreach ($key in $metrics.Keys) { $summary[$key] = Get-Summary $results $key }
    $output = [ordered]@{
        label = $Label; measuredAt = (Get-Date).ToString('o')
        commit = (git -C $repo rev-parse --short HEAD); dirty = [bool](git -C $repo status --porcelain -- src Directory.Build.props eng)
        machine = $env:PROCESSOR_IDENTIFIER; settleSeconds = $SettleSeconds
        summary = $summary; runs = @($results)
    }
    New-Item -ItemType Directory -Force $outDir | Out-Null
    $output | ConvertTo-Json -Depth 5 | Set-Content $outFile -Encoding utf8NoBOM
}
$after = Get-Content $outFile -Raw | ConvertFrom-Json

$worse = $false
$unclear = $false
$table = foreach ($key in $metrics.Keys) {
    $now = Get-Summary $after.runs $key
    $row = [ordered]@{ 項目 = $metrics[$key]; 中央値 = $now.median; 最小 = $now.min; 最大 = $now.max; ばらつき = $now.noise }
    if ($before) {
        $old = Get-Summary $before.runs $key
        $diff = $now.median - $old.median
        $noise = [math]::Max($now.noise, $old.noise)
        $row['前'] = $old.median
        $row['差'] = '{0:+0.#;-0.#;0}' -f $diff
        $row['判定'] = if ($key -in $referenceOnly) { '（参考）' }
        elseif ([math]::Abs($diff) -gt [math]::Max($noise, $old.median * $MinChangePercent / 100)) {
            if ($diff -lt 0) { '改善' } else { $worse = $true; '悪化' }
        }
        elseif ($noise -gt $old.median * $MaxNoisePercent / 100) { $unclear = $true; '判定できない' }
        else { '差なし' }
    }
    [pscustomobject]$row
}
$table | Format-Table -AutoSize | Out-Host
Write-Host "結果: $outFile"
if ($before -and $before.settleSeconds -ne $after.settleSeconds) { Write-Warning '待ち時間（SettleSeconds）が前と違うので、CPU 時間とメモリは比べられません。' }
if ($worse) { exit 2 }
if ($unclear) { exit 3 }
