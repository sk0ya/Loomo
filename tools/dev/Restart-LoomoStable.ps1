<#
.SYNOPSIS
  動いている普段使いの Loomo（安定版）を、ターミナルのシェルを残したまま新しい版へ乗り換える。

.DESCRIPTION
  ターミナルのシェルは Loomo とは別の常駐ホストで動いている（§34）。Loomo はふつうに閉じると最後にホストへ「終わる」
  （Leave）と伝え、ホストはそれでシェルを全部終わらせる。ここでは stable\ の下から動いている Loomo に、中継のパイプで
  「乗り換え」（handoff）を頼む。頼まれた Loomo は状態を保存して閉じるが Leave を送らないので、シェル（中で動いている
  Claude Code ごと）はホストに残り、閉じた Loomo が起こした新しい版が同じタブ ID で繋ぎ直す。

  新しい版を起こすのはこのスクリプトではなく閉じる側の Loomo：ターミナルの中のシェルはタブと一緒に終わるジョブに
  入っていて、ここから起こした Loomo もそのジョブに入り、このタブを閉じると道連れになるため。

  乗り換えを知らない古い版が動いているときは何もしない（ふつうに閉じるとシェルが終わるので、人が決める）。
  安定版が動いていなければ、ふつうに起こす。

.EXAMPLE
  pwsh -NoProfile -File tools/dev/Restart-LoomoStable.ps1
#>
[CmdletBinding()]
param(
    # 起こす版のフォルダー。省略すると置き場（stable\next）に新しい版があればそれ、無ければ stable\app。
    # 置き場から起きた Loomo は stable\app へ写して、そこから起こし直す（StableInstall）。
    [string]$Target,
    # 前の版が閉じて新しい版が立ち上がるのを待つ秒数。
    [int]$TimeoutSeconds = 90
)

$ErrorActionPreference = 'Stop'
$stableRoot = Join-Path $env:LOCALAPPDATA 'Loomo\stable'
$exeName = 'sk0ya.Loomo.App.exe'
$processName = [IO.Path]::GetFileNameWithoutExtension($exeName)
$app = Join-Path $stableRoot 'app'
if (-not $Target) {
    $next = Join-Path $stableRoot 'next'
    $Target = if (Test-Path (Join-Path $next 'install-to.txt')) { $next } else { $app }
}
$exe = Join-Path $Target $exeName
if (-not (Test-Path $exe)) { throw "新しい版がありません: $exe" }

function Send-Handoff([int]$processId, [int]$sessionId, [string]$executable) {
    $pipe = [System.IO.Pipes.NamedPipeClientStream]::new('.', "sk0ya.Loomo.Relay.$sessionId.$processId",
        [System.IO.Pipes.PipeDirection]::InOut, [System.IO.Pipes.PipeOptions]::CurrentUserOnly)
    try {
        $pipe.Connect(3000)
        $message = @{ op = 'handoff'; executable = $executable } | ConvertTo-Json -Compress
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($message + "`n")
        $pipe.Write($bytes, 0, $bytes.Length)
        $pipe.Flush()
        $line = [System.IO.StreamReader]::new($pipe, [System.Text.Encoding]::UTF8).ReadLine()
        return [bool]($line -and (ConvertFrom-Json $line).ok)
    } catch {
        return $false
    } finally {
        $pipe.Dispose()
    }
}

function Get-StableLoomo {
    @(Get-Process -Name $processName -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -and $_.Path.StartsWith($stableRoot, [StringComparison]::OrdinalIgnoreCase) })
}

$running = Get-StableLoomo
if ($running.Count -eq 0) {
    $env:LOOMO_DATA_DIR = $null   # 開発版のデータを指したまま起こさない
    Start-Process -FilePath $exe -WorkingDirectory $Target
    Write-Host "安定版は動いていなかったので起こしました: $Target" -ForegroundColor Green
    exit 0
}
if ($running.Count -gt 1) {
    Write-Host "安定版が $($running.Count) つ動いています。どれを乗り換えるか決められないので何もしません。" -ForegroundColor Yellow
    exit 2
}

$old = $running[0]
if (-not (Send-Handoff $old.Id $old.SessionId $exe)) {
    Write-Host "動いている版（$(Split-Path (Split-Path $old.Path) -Leaf)）は乗り換えを知らないか答えません。閉じずに残します——ふつうに閉じるとターミナルのシェルが終わるので、閉じて開き直すかは人が決めてください。" -ForegroundColor Yellow
    exit 2
}
Write-Host "乗り換えを頼みました: PID $($old.Id)（$(Split-Path (Split-Path $old.Path) -Leaf)）"

if (-not $old.WaitForExit($TimeoutSeconds * 1000)) {
    Write-Host "PID $($old.Id) が $TimeoutSeconds 秒で閉じませんでした（閉じるのを取りやめたかもしれません）。" -ForegroundColor Yellow
    exit 3
}

$deadline = (Get-Date).AddSeconds(60)   # 置き場からは stable\app へ写してから立ち上がる
while ((Get-Date) -lt $deadline) {
    $new = Get-StableLoomo | Where-Object { $_.Path.StartsWith($app, [StringComparison]::OrdinalIgnoreCase) }
    if ($new) {
        Write-Host "新しい版が立ち上がりました: PID $($new[0].Id)（$((Get-Content (Join-Path $app 'version.txt') -ErrorAction SilentlyContinue) -join '')）" -ForegroundColor Green
        exit 0
    }
    Start-Sleep -Milliseconds 250
}
Write-Host "stable\app から新しい版が立ち上がりません（写せなかったときは置き場の版のまま動いています）。シェルはホストに残っているので、スタートメニューの「Loomo」から開けば繋ぎ直します。" -ForegroundColor Yellow
exit 4
