<#
.SYNOPSIS
  普段使いの Loomo（安定版）を作る：Release でビルドし、出力を %LOCALAPPDATA%\Loomo\stable\<日時>\ へ写して、
  スタートメニューの「Loomo」をそこへ向ける。

.DESCRIPTION
  開発中のビルド（bin\Debug）とは別のフォルダーから動かすので、普段使いの Loomo を開いたままでもビルド・テストが
  ロックで落ちない。動いている安定版のフォルダーには触らず、毎回新しいフォルダーへ写す（古いものは -Keep 個だけ残す）。
  データ（%APPDATA%\Loomo）はいつもの場所をそのまま使う。

.EXAMPLE
  pwsh tools/dev/Publish-LoomoStable.ps1
  pwsh tools/dev/Publish-LoomoStable.ps1 -Launch
#>
[CmdletBinding()]
param(
    # 写したあと、新しい安定版を起こす（動いている安定版は閉じない——自分で閉じてから開き直す）。
    [switch]$Launch,
    # 残す版の数（今回の分を含む）。使用中で消せないフォルダーは残る。
    [int]$Keep = 3,
    # スタートメニューのショートカットを作らない。
    [switch]$NoShortcut
)

$ErrorActionPreference = 'Stop'
$repo = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$output = Join-Path $repo 'src\Loomo.App\bin\Release'
$stableRoot = Join-Path $env:LOCALAPPDATA 'Loomo\stable'
$exeName = 'sk0ya.Loomo.App.exe'

# MSBuild の常駐ノードがパイプを握って固まるのを避ける（AGENTS.md 参照のメモ）。
$env:MSBUILDDISABLENODEREUSE = '1'
Write-Host "Release でビルドしています…" -ForegroundColor Cyan
dotnet build (Join-Path $repo 'src\Loomo.App\Loomo.App.csproj') -c Release -nologo -v:minimal
if ($LASTEXITCODE -ne 0) { throw "ビルドに失敗しました（終了コード $LASTEXITCODE）。" }
if (-not (Test-Path (Join-Path $output $exeName))) { throw "$output に $exeName がありません。" }

$commit = (git -C $repo rev-parse --short HEAD 2>$null)
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$name = if ($commit) { "$stamp-$commit" } else { $stamp }
$target = Join-Path $stableRoot $name
New-Item -ItemType Directory -Force $target | Out-Null

Write-Host "写しています: $target" -ForegroundColor Cyan
# サブフォルダー（ptyhost\x64\OpenConsole.exe・mcpbridge・netfxdbg・runtimes…）ごと写す。
robocopy $output $target /E /NFL /NDL /NJH /NJS /NP /XF *.pdb | Out-Null
if ($LASTEXITCODE -ge 8) { throw "写せませんでした（robocopy 終了コード $LASTEXITCODE）。" }
Set-Content -Path (Join-Path $stableRoot 'current.txt') -Value $target -Encoding utf8

if (-not $NoShortcut) {
    $programs = [Environment]::GetFolderPath('Programs')
    $link = Join-Path $programs 'Loomo.lnk'
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($link)
    $shortcut.TargetPath = Join-Path $target $exeName
    $shortcut.WorkingDirectory = $target
    $shortcut.Description = "Loomo（安定版 $name）"
    $shortcut.Save()
    Write-Host "スタートメニューの「Loomo」を更新しました: $link"
}

# 古い版を片づける（動いている版はロックされていて消えないので、そのまま残る）。
Get-ChildItem $stableRoot -Directory | Sort-Object Name -Descending | Select-Object -Skip $Keep | ForEach-Object {
    try { Remove-Item $_.FullName -Recurse -Force -ErrorAction Stop; Write-Host "古い版を消しました: $($_.Name)" }
    catch { Write-Host "使用中なので残しました: $($_.Name)" -ForegroundColor DarkYellow }
}

Write-Host "安定版を用意しました: $target" -ForegroundColor Green
if ($Launch) {
    $env:LOOMO_DATA_DIR = $null   # 開発版のデータを指したまま起こさない
    Start-Process -FilePath (Join-Path $target $exeName) -WorkingDirectory $target
}
