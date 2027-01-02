$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'Understandability.csproj'
$raw = & dotnet run --no-build --project $project -- diff 'fa02575f^' fa02575f --json
if ($LASTEXITCODE) { throw '実コミットの比較に失敗' }
$report = ($raw -join "`n") | ConvertFrom-Json
$open = @($report.Methods | Where-Object { $_.After.Name -eq 'OpenSideOriginAsync' })
if ($open.Count -ne 1 -or $open[0].Before.Branches -ne 8 -or $open[0].After.Branches -ne 5 -or
    $open[0].Changes -match '_openCommitInGit') { throw '宣言の対応またはフィールド参照が不正' }
$places = $report.Methods | Where-Object { $_.After.Name -eq 'BuildPlaces' }
if ($places.Kind -ne '移動・改名候補') { throw '移動を検出できません' }
if (!($report.Methods | Where-Object { $_.After.Name -eq 'Move' -and $_.Changes -match '_navigationKey' })) { throw '状態の書き込み追加を検出できません' }
Write-Output '実コミットの3ケース成功'
