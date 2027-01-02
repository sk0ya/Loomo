<#
.SYNOPSIS
  普段使いの Loomo（安定版）を作る：Release でビルドし、出力を置き場 %LOCALAPPDATA%\Loomo\stable\next\ へ写す。
  スタートメニューの「Loomo」はいつも %LOCALAPPDATA%\Loomo\stable\app\ を指す。

.DESCRIPTION
  開発中のビルド（bin\Debug）とは別のフォルダーから動かすので、普段使いの Loomo を開いたままでもビルド・テストが
  ロックで落ちない。動いている版は stable\app をロックしているので、新しい版はいったん置き場に置く。置き場には
  写し先を書いた目印（install-to.txt）を入れておき、乗り換え（Restart-LoomoStable.ps1）で前の版が閉じたあと、
  置き場から起きた Loomo が stable\app へ写してそこから起こし直す（StableInstall）。だからパスは毎回同じ。
  データ（%APPDATA%\Loomo）はいつもの場所をそのまま使う。

.EXAMPLE
  pwsh tools/dev/Publish-LoomoStable.ps1
#>
[CmdletBinding()]
param(
    # スタートメニューのショートカットを作らない。
    [switch]$NoShortcut,
    # AI が呼び出す理解コスト検出器を専用フォルダーに同梱する。
    [switch]$IncludeComprehensionAnalyzer = $true
)

$ErrorActionPreference = 'Stop'
$repo = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$output = Join-Path $repo 'src\Loomo.App\bin\Release'
$stableRoot = Join-Path $env:LOCALAPPDATA 'Loomo\stable'
$exeName = 'sk0ya.Loomo.App.exe'

# MSBuild の常駐ノードがパイプを握って固まるのを避ける（AGENTS.md 参照のメモ）。
$env:MSBUILDDISABLENODEREUSE = '1'
# 出力フォルダーは空から作る。ビルドは古いファイルを消さないので、外した依存（2026-12-06 の Microsoft.Windows.SDK.NET.dll 等）が
# 残って下の /MIR で安定版にまで運ばれる。
if (Test-Path $output) { Remove-Item $output -Recurse -Force }
Write-Host "Release でビルドしています…" -ForegroundColor Cyan
dotnet build (Join-Path $repo 'src\Loomo.App\Loomo.App.csproj') -c Release -nologo -v:minimal "-p:IncludeComprehensionAnalyzer=$($IncludeComprehensionAnalyzer.IsPresent)"
if ($LASTEXITCODE -ne 0) { throw "ビルドに失敗しました（終了コード $LASTEXITCODE）。" }
if (-not (Test-Path (Join-Path $output $exeName))) { throw "$output に $exeName がありません。" }

$commit = (git -C $repo rev-parse --short HEAD 2>$null)
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$name = if ($commit) { "$stamp-$commit" } else { $stamp }
$next = Join-Path $stableRoot 'next'
$app = Join-Path $stableRoot 'app'

if (Get-Process -Name 'sk0ya.Loomo.App', 'sk0ya.Loomo.Room' -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -and $_.Path.StartsWith($next, [StringComparison]::OrdinalIgnoreCase) }) {
    throw "置き場（$next）から Loomo が動いています（前の入れ替えで stable\app へ写せなかった）。その Loomo を閉じてからやり直してください。"
}

Write-Host "置き場へ写しています: $next" -ForegroundColor Cyan
# サブフォルダー（ptyhost\x64\OpenConsole.exe・mcpbridge・runtimes…）ごと写す。
robocopy $output $next /MIR /NFL /NDL /NJH /NJS /NP /XF *.pdb | Out-Null
if ($LASTEXITCODE -ge 8) { throw "写せませんでした（robocopy 終了コード $LASTEXITCODE）。" }
Set-Content -Path (Join-Path $next 'version.txt') -Value $name -Encoding utf8
# 版の元（§46）：動いている安定版が、このリポジトリが pull されたら作り直すため。自動の作り直しはワークツリー
# （stable\src）からこのスクリプトを走らせるので、そのワークツリーではなく元のリポジトリ（共通の .git の親）を書く。
$commonGit = (git -C $repo rev-parse --path-format=absolute --git-common-dir 2>$null)
$fullCommit = (git -C $repo rev-parse HEAD 2>$null)
if ($commonGit -and $fullCommit) {
    $source = [ordered]@{ repository = (Split-Path ([IO.Path]::GetFullPath($commonGit)) -Parent); commit = $fullCommit }
    $source | ConvertTo-Json | Set-Content -Path (Join-Path $next 'build-source.json') -Encoding utf8
} else {
    Remove-Item (Join-Path $next 'build-source.json') -ErrorAction SilentlyContinue
}
Set-Content -Path (Join-Path $next 'install-to.txt') -Value $app -Encoding utf8

if (-not $NoShortcut) {
    $programs = [Environment]::GetFolderPath('Programs')
    $link = Join-Path $programs 'Loomo.lnk'
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($link)
    $shortcut.TargetPath = Join-Path $app $exeName
    $shortcut.WorkingDirectory = $app
    $shortcut.Description = 'Loomo（安定版）'
    $shortcut.Save()
}

# 日時入りのフォルダーに置いていたころの版を片づける（動いている版はロックされていて消えないので、そのまま残る）。
Get-ChildItem $stableRoot -Directory | Where-Object { $_.Name -match '^\d{8}-\d{6}' } | ForEach-Object {
    $old = $_
    try { Remove-Item $old.FullName -Recurse -Force -ErrorAction Stop; Write-Host "古い版を消しました: $($old.Name)" }
    catch { Write-Host "使用中なので残しました: $($old.Name)" -ForegroundColor DarkYellow }
}
Remove-Item (Join-Path $stableRoot 'current.txt') -ErrorAction SilentlyContinue

Write-Host "新しい版（$name）を置き場に用意しました。Restart-LoomoStable.ps1 で $app へ入れ替えます。" -ForegroundColor Green
