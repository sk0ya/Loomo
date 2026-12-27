#requires -Version 7
<#
.SYNOPSIS
  テストを流し、落ちたテストの名前・理由・日時を必ず表示して、会話をまたぐ記録に残す。

.DESCRIPTION
  既定は普段の実行（時間のかかる Category=Slow を除く）。-All で全部。
  落ちたテストは %LOCALAPPDATA%\Loomo\dev\test-failures.jsonl に 1 件 1 行で足し、過去に何回落ちたかを添えて出す。
  流し直して通っても、記録に 2 回以上あるテストは「たまに落ちるテスト」なので、その場で原因を直す。
  -Filter で絞った実行は、直している途中の失敗が混ざるので表示だけして記録しない。
  出力の末尾だけを見ても分かるように、落ちたテストは最後にまとめて出す。

.EXAMPLE
  pwsh tools/dev/Test-Loomo.ps1
  pwsh tools/dev/Test-Loomo.ps1 -All
  pwsh tools/dev/Test-Loomo.ps1 -NoBuild -Filter "FullyQualifiedName~DiffUtil"
#>
[CmdletBinding()]
param(
    # Category=Slow も含めて全部流す（コミット前）。
    [switch]$All,
    # ビルド済みのものをそのまま流す。
    [switch]$NoBuild,
    # dotnet test の --filter。
    [string]$Filter,
    # 記録ファイル。
    [string]$History = (Join-Path $env:LOCALAPPDATA 'Loomo\dev\test-failures.jsonl')
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
[Console]::OutputEncoding = [Text.Encoding]::UTF8
# 出力を受け取る側があるとき、常駐ノードがパイプを握って終わらなくなるのを防ぐ。
$env:MSBUILDDISABLENODEREUSE = '1'

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$project = Join-Path $repo 'tests\Loomo.Tests\Loomo.Tests.csproj'

if (-not $NoBuild) {
    # ビルドの失敗とテストの失敗を取り違えないように、先に分けてビルドする。
    dotnet build $project -nologo -v:quiet -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) {
        Write-Host 'ビルドに失敗しました（テストは流していません）。' -ForegroundColor Red
        exit 1
    }
}

$results = Join-Path ([IO.Path]::GetTempPath()) ('loomo-test-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $results | Out-Null
$log = Join-Path $results 'output.log'
$trx = Join-Path $results 'result.trx'

$arguments = @('test', $project, '--no-build', '-nologo', '--results-directory', $results, '--logger', 'trx;LogFileName=result.trx')
if ($Filter) { $arguments += '--filter', $Filter }
elseif (-not $All) { $arguments += '--filter', 'Category!=Slow' }

dotnet @arguments *> $log
$exitCode = $LASTEXITCODE

$failures = @()
if (Test-Path $trx) {
    $document = [Xml.XmlDocument]::new()
    $document.Load($trx)
    foreach ($node in $document.SelectNodes("//*[local-name()='UnitTestResult'][@outcome='Failed']")) {
        $message = $node.SelectSingleNode(".//*[local-name()='ErrorInfo']/*[local-name()='Message']")?.InnerText
        $stack = $node.SelectSingleNode(".//*[local-name()='ErrorInfo']/*[local-name()='StackTrace']")?.InnerText
        $failures += [pscustomobject]@{
            Name   = $node.testName
            Reason = "$message".Trim()
            At     = ("$stack" -split '\r?\n' | Where-Object { $_ -match '\.cs:' } | Select-Object -Last 1)?.Trim()
        }
    }
}
$aborted = $exitCode -ne 0 -and (Select-String -Path $log -Pattern 'テスト実行が中止|Test Run Aborted' -Quiet)
if ($exitCode -ne 0 -and ($aborted -or $failures.Count -eq 0)) {
    # テストホストが落ちた・起きなかったなど、どのテストかが残らない終わり方。黙って流し直さないように、これも 1 件と数える。
    $failures += [pscustomobject]@{
        Name   = '（テスト名なし：実行が途中で終わった）'
        # 落ちたときのスタックは数十行あり、肝心の理由が流れてしまうので、Loomo の行だけ残す。
        Reason = ((Get-Content $log | Where-Object { $_.Trim() -and ($_ -notmatch '^\s+at ' -or $_ -match 'Loomo') } |
            Select-Object -Last 30) -join "`n").Trim()
        At     = $null
    }
}

$summary = Get-Content $log | Where-Object { $_ -match '^\s*(成功|失敗|Passed|Failed)!' } | Select-Object -Last 1
if ($exitCode -eq 0) {
    # 絞り込みに 1 件も当たらなくても dotnet test は成功で終わるので、集計行が無ければそのまま見せる。
    if ($summary) { Write-Host $summary } else { Get-Content $log -Tail 5 | Write-Host }
    Remove-Item $results -Recurse -Force
    exit 0
}

$past = @()
if (Test-Path $History) {
    $past = @(Get-Content $History | ForEach-Object { try { $_ | ConvertFrom-Json -DateKind String } catch { } })
}

$now = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
$record = -not $Filter
if ($record) {
    $commit = git -C $repo rev-parse --short HEAD
    $lines = foreach ($failure in $failures) {
        [ordered]@{ time = $now; commit = $commit; name = $failure.Name; reason = $failure.Reason; at = $failure.At } | ConvertTo-Json -Compress
    }
    New-Item -ItemType Directory -Force (Split-Path $History) | Out-Null
    [IO.File]::AppendAllText($History, (($lines -join "`n") + "`n"))
}

Write-Host "落ちたテスト（$now）：$($failures.Count) 件" -ForegroundColor Red
foreach ($failure in $failures) {
    Write-Host ''
    Write-Host "✗ $($failure.Name)" -ForegroundColor Red
    foreach ($line in $failure.Reason -split '\r?\n' | Select-Object -First 30) { Write-Host "    $line" }
    if ($failure.At) { Write-Host "    $($failure.At)" }
    $before = @($past | Where-Object name -eq $failure.Name)
    if ($before.Count -gt 0) {
        $dates = ($before | Select-Object -Last 5).time -join '、'
        Write-Host "    以前にも $($before.Count) 回落ちている（$dates）。流し直して通っても、その場で原因を直す。" -ForegroundColor Yellow
    }
}
Write-Host ''
if ($summary) { Write-Host $summary }
Write-Host "全出力: $log"
if ($record) { Write-Host "記録: $History" }
exit $exitCode
