#Requires -Version 7
<#
.SYNOPSIS
  部分 ReadyToRun のプロファイル（tools/perf/profile/startup.mibc）を作り直す。

.DESCRIPTION
  Release の dll は、起動で JIT されたメソッドだけを事前コンパイルしている（Loomo.App.csproj の PublishReadyToRunPgoFiles）。
  どのメソッドかはこのプロファイルが決める。コードが変わって起動で通るメソッドが替わると、プロファイルに無いメソッドは
  JIT に戻る（動きは変わらず、起動が少しずつ遅くなる）。Measure-Loomo.ps1 で初フレームが伸びてきたら作り直す。

  1. IL のままの Release をビルドする（事前コンパイル済みのメソッドは JIT されず、記録に出ないため）。
  2. 計測用の部屋（PerfRoom.ps1）で dotnet-trace の下に起こし、JIT の記録を取る。
  3. dotnet-pgo で記録をプロファイルに直し、tools/perf/profile/startup.mibc へ置く。
  4. ふつうの Release をビルドし直す（新しいプロファイルで部分 ReadyToRun になる）。

  dotnet-pgo は nuget.org に無いので、.NET の公開フィード（dotnet10-transport）から作業フォルダーへ入れる。
  dotnet-trace はグローバル ツール（dotnet tool install -g dotnet-trace）。
  終わったら Measure-Loomo.ps1 で前の結果と比べ、悪化していないことを確かめてからコミットする。

  ふだんは -RealRoom で取る：固定の部屋で取ったプロファイルは、普段の部屋の起動で通るメソッドを取りこぼし、
  全メソッドを変換した版より初フレームが 57ms 遅かった。普段の部屋で取り直すと 14ms（差なし）まで縮んだ（2026-12-19）。
  プロファイルに入るのはメソッドの名前と呼ばれ方だけで、部屋の中身（ファイル名・URL）は入らない。

.EXAMPLE
  pwsh tools/perf/Update-StartupProfile.ps1 -RealRoom
#>
[CmdletBinding()]
param(
    # 記録を取る秒数（起動から部屋が落ち着くまでを含める）。
    [ValidateRange(10, 120)][int]$TraceSeconds = 25,
    [string]$PgoVersion = '10.0.0-rtm.25531.102',
    # 固定の部屋でなく普段の部屋（Measure-Loomo.ps1 -RealRoom と同じ写し）で記録する。普段の起動で通るメソッドを拾える。
    [switch]$RealRoom,
    [switch]$NewSnapshot
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'PerfRoom.ps1')
if ($RealRoom) { $data = Join-Path $work 'real-data' }

$profilePath = Join-Path $PSScriptRoot 'profile\startup.mibc'
$tools = Join-Path $work 'tools'
$pgo = Join-Path $tools 'dotnet-pgo.exe'
$trace = Join-Path $work 'startup.nettrace'
$project = Join-Path $repo 'src\Loomo.App\Loomo.App.csproj'
$env:MSBUILDDISABLENODEREUSE = '1'

if (-not (Get-Command dotnet-trace -ErrorAction SilentlyContinue)) { throw 'dotnet-trace がありません（dotnet tool install -g dotnet-trace）。' }
if (-not (Test-Path $pgo)) {
    Write-Host "dotnet-pgo $PgoVersion を入れています…" -ForegroundColor Cyan
    dotnet tool install dotnet-pgo --tool-path $tools --version $PgoVersion `
        --add-source 'https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet10-transport/nuget/v3/index.json'
    if ($LASTEXITCODE -ne 0) { throw 'dotnet-pgo を入れられませんでした。' }
}

Write-Host 'IL のままの Release をビルドしています…' -ForegroundColor Cyan
dotnet build $project -c Release -nologo -v:quiet -p:PublishReadyToRun=false
if ($LASTEXITCODE -ne 0) { throw "ビルドに失敗しました（終了コード $LASTEXITCODE）。" }

New-Item -ItemType Directory -Force $work | Out-Null
if ($RealRoom) {
    if ($NewSnapshot -or -not (Test-Path $snapshot)) { Save-RealSnapshot }
    Reset-RealData
}
else { New-Room; Reset-Data }
if (Test-Path $trace) { Remove-Item $trace -Force }
Write-Host "計測用の部屋で起こして $TraceSeconds 秒記録します（窓が前に出ます）…" -ForegroundColor Cyan
$start = [Diagnostics.ProcessStartInfo]::new('dotnet-trace')
# JIT のメソッドの読み込み（名前つき）を取る。2026-12-18 に startup.mibc を作ったときと同じ指定。
foreach ($a in @('collect', '--providers', 'Microsoft-Windows-DotNETRuntime:0x1F000080018:5',
                 '--duration', ('00:00:00:{0:00}' -f $TraceSeconds), '--output', $trace, '--', $exe)) { $start.ArgumentList.Add($a) }
$start.UseShellExecute = $false
$start.WorkingDirectory = $room
foreach ($key in @($start.Environment.Keys | Where-Object { $_ -like 'LOOMO_*' })) { [void]$start.Environment.Remove($key) }
$start.Environment['LOOMO_DATA_DIR'] = $data
$start.Environment['LOOMO_STARTUP_PROFILE'] = '1'   # startup.log を書かせる（部屋が出きったかを見る）
$tracer = [Diagnostics.Process]::Start($start)
try {
    if (-not $tracer.WaitForExit(($TraceSeconds + 60) * 1000)) { throw 'dotnet-trace が終わりませんでした。' }
}
finally {
    # dotnet-trace が起こした Loomo（計測用のデータで動くもの）だけを止める。普段使いの Loomo は別のデータなので当たらない。
    $leftovers = @(Get-CimInstance Win32_Process | Where-Object {
        $_.Name -eq 'sk0ya.Loomo.Room.exe' -and $_.ExecutablePath -eq $exe })
    foreach ($p in $leftovers) {
        foreach ($id in @(Get-Tree ([int]$p.ProcessId))) { Stop-Process -Id $id -Force -ErrorAction SilentlyContinue }
    }
    if (-not $tracer.HasExited) { $tracer.Kill($true) }
    Start-Sleep -Seconds 2
}
if (-not (Test-Path $trace)) { throw '記録ができませんでした。' }
if ($null -eq (Read-Mark 'OnLoaded 完了')) { throw '記録の間に部屋が出きりませんでした。-TraceSeconds を延ばしてください。' }

Write-Host 'プロファイルに直しています…' -ForegroundColor Cyan
$mibc = Join-Path $work 'startup.mibc'
& $pgo create-mibc -t $trace -o $mibc
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $mibc)) { throw "dotnet-pgo が失敗しました（終了コード $LASTEXITCODE）。" }
New-Item -ItemType Directory -Force (Split-Path $profilePath) | Out-Null
Copy-Item $mibc $profilePath -Force

Write-Host 'Release をビルドし直しています…' -ForegroundColor Cyan
dotnet build $project -c Release -nologo -v:quiet
if ($LASTEXITCODE -ne 0) { throw "ビルドに失敗しました（終了コード $LASTEXITCODE）。" }
Write-Host "プロファイルを更新しました: $profilePath（$([math]::Round((Get-Item $profilePath).Length / 1KB)) KB）"
Write-Host '次に Measure-Loomo.ps1 -NoBuild -Baseline <前の結果> で比べてからコミットしてください。'
