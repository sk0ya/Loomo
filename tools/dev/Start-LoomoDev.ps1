<#
.SYNOPSIS
  開発中の Loomo（bin\Debug）を、普段使いとは別のデータフォルダーで起こす。

.DESCRIPTION
  環境変数 LOOMO_DATA_DIR（既定 %APPDATA%\Loomo-dev）を付けて起こすので、設定・ワークスペース・軌跡・履歴などは
  普段使いの Loomo（%APPDATA%\Loomo）と混ざらない。初めて起こすときは、見た目と道具の設定だけ普段使いから写す
  （settings.json・themes・lsp-servers.json・formatters.json）。ワークスペースは写さない——タブの ID が同じになり、
  共有している端末の常駐ホストで普段使いのシェルに繋がってしまうため。

  起こす前に、bin\Debug から動いている開発版だけを閉じてビルドする（普段使いの安定版は別のフォルダーなので閉じない）。

.EXAMPLE
  pwsh tools/dev/Start-LoomoDev.ps1
  pwsh tools/dev/Start-LoomoDev.ps1 -NoBuild
  pwsh tools/dev/Start-LoomoDev.ps1 -DataDir D:\loomo-try -Fresh
#>
[CmdletBinding()]
param(
    # 開発版のデータフォルダー。
    [string]$DataDir = (Join-Path $env:APPDATA 'Loomo-dev'),
    # ビルドせずに起こす。
    [switch]$NoBuild,
    # 普段使いの設定を写さず、空のデータで始める（フォルダーが既にあれば消してから）。
    [switch]$Fresh
)

$ErrorActionPreference = 'Stop'
$repo = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$debugDir = Join-Path $repo 'src\Loomo.App\bin\Debug'
$exe = Join-Path $debugDir 'sk0ya.Loomo.App.exe'
$stableData = Join-Path $env:APPDATA 'Loomo'
$DataDir = [IO.Path]::GetFullPath($DataDir)

if ([string]::Equals($DataDir.TrimEnd('\'), $stableData.TrimEnd('\'), [StringComparison]::OrdinalIgnoreCase)) {
    throw "開発版のデータフォルダーに普段使いのフォルダー（$stableData）は指定できません。"
}

# bin\Debug から動いている開発版だけを閉じる（ロックでビルドが落ちるため）。
$running = Get-Process -Name 'sk0ya.Loomo.App', 'sk0ya.Loomo.Room' -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($debugDir, [StringComparison]::OrdinalIgnoreCase) }
if ($running) {
    Write-Host "動いている開発版を閉じます（PID $($running.Id -join ', ')）" -ForegroundColor DarkYellow
    $running | Stop-Process -Force
    $running | Wait-Process -Timeout 10 -ErrorAction SilentlyContinue
}

if (-not $NoBuild) {
    $env:MSBUILDDISABLENODEREUSE = '1'
    Write-Host "ビルドしています…" -ForegroundColor Cyan
    dotnet build (Join-Path $repo 'src\Loomo.App\Loomo.App.csproj') -nologo -v:minimal
    if ($LASTEXITCODE -ne 0) { throw "ビルドに失敗しました（終了コード $LASTEXITCODE）。" }
}
if (-not (Test-Path $exe)) { throw "$exe がありません。先にビルドしてください。" }

if ($Fresh -and (Test-Path $DataDir)) {
    Remove-Item $DataDir -Recurse -Force
}
if (-not (Test-Path $DataDir)) {
    New-Item -ItemType Directory -Force $DataDir | Out-Null
    if (-not $Fresh) {
        foreach ($item in 'settings.json', 'lsp-servers.json', 'formatters.json', 'themes') {
            $source = Join-Path $stableData $item
            if (Test-Path $source) {
                Copy-Item $source (Join-Path $DataDir $item) -Recurse -Force
                Write-Host "普段使いから写しました: $item"
            }
        }
    }
}

Write-Host "開発版を起こします（データ: $DataDir）" -ForegroundColor Green
$previous = $env:LOOMO_DATA_DIR
try {
    $env:LOOMO_DATA_DIR = $DataDir
    Start-Process -FilePath $exe -WorkingDirectory $debugDir
}
finally {
    $env:LOOMO_DATA_DIR = $previous
}
