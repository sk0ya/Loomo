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
    [string]$ShotPath,
    # 固定の部屋でなく、普段の部屋（%APPDATA%\Loomo の写し）で測る。写しは初回に取って使い回す（前後で同じ部屋を比べるため）。
    # WebView2 のプロファイル（Cookie など）は写さない。常駐ホスト・MCP の窓口・自動 fetch は固定の部屋と同じく切る。
    [switch]$RealRoom,
    # 普段の部屋の写しを取り直す。
    [switch]$NewSnapshot
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'PerfRoom.ps1')
if ($RealRoom) { $data = Join-Path $work 'real-data' }

# 項目は「小さいほど良い」ものだけにする。
$metrics = [ordered]@{
    firstFrameMs = '初フレーム (ms)'
    restoredMs   = '部屋の復元まで (ms)'
    appCpuMs     = '部屋の CPU 時間 (ms)'
    appMB        = '部屋のメモリ (MB)'
    boxMB        = '箱のメモリ (MB)'
    webViewMB    = 'WebView2 のメモリ (MB)'
}
$referenceOnly = @('appCpuMs')

function Invoke-Run([string]$shot) {
    if ($RealRoom) { Reset-RealData } else { Reset-Data }
    $start = [Diagnostics.ProcessStartInfo]::new($boxExe)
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
        $tree = @(Get-Process -Id @(Get-Tree $process.Id) -ErrorAction SilentlyContinue)
        # 普段の部屋の写しでは、部屋がいくつか開くことがある。
        $rooms = @($tree | Where-Object ProcessName -eq 'sk0ya.Loomo.Room')
        if ($rooms.Count -eq 0) { throw '部屋のプロセスが居ません。' }
        if (Test-Path (Join-Path $data 'crash.log')) { throw "例外が出ています: $(Join-Path $data 'crash.log')" }
        $webView = @($tree | Where-Object ProcessName -eq 'msedgewebview2')
        # WebView2 が居ない回は「軽くなった」のではなく、部屋がそろっていない。
        if ($webView.Count -eq 0 -and -not $RealRoom) { throw 'ブラウザの WebView2 が起きていません。部屋が復元されていない疑いがあります。' }
        $run = [ordered]@{
            firstFrameMs = Read-Mark 'ContentRendered'
            restoredMs   = Read-Mark 'OnLoaded 完了'
            appCpuMs     = [math]::Round([double]($rooms | ForEach-Object { $_.TotalProcessorTime.TotalMilliseconds } | Measure-Object -Sum).Sum)
            appMB        = [math]::Round([double]($rooms | Measure-Object PrivateMemorySize64 -Sum).Sum / 1MB, 1)
            boxMB        = [math]::Round($process.PrivateMemorySize64 / 1MB, 1)
            webViewMB    = [math]::Round([double]($webView | Measure-Object PrivateMemorySize64 -Sum).Sum / 1MB, 1)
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
    if ($RealRoom) {
        if ($NewSnapshot -or -not (Test-Path $snapshot)) { Write-Host '普段の部屋を写しています…'; Save-RealSnapshot }
        Write-Host "普段の部屋の写し: $((Get-Item $snapshot).LastWriteTime)"
    }
    else { New-Room }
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
        room = if ($RealRoom) { "real:$((Get-Item $snapshot).LastWriteTime.ToString('o'))" } else { 'fixed' }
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
    # 箱を測る前（2026-12-31 より前）の結果には boxMB が無い。
    if ($before -and $before.runs[0].PSObject.Properties[$key]) {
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
$roomOf = { param($r) if ($r.PSObject.Properties['room']) { $r.room } else { 'fixed' } }
if ($before -and (& $roomOf $before) -ne (& $roomOf $after)) { Write-Warning "部屋が前と違います（前 $(& $roomOf $before)・今 $(& $roomOf $after)）。比べられません。" }
if ($before -and $before.settleSeconds -ne $after.settleSeconds) { Write-Warning '待ち時間（SettleSeconds）が前と違うので、CPU 時間とメモリは比べられません。' }
if ($worse) { exit 2 }
if ($unclear) { exit 3 }
