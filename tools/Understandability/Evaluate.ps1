param(
    [Parameter(Mandatory)][string] $Report,
    [Parameter(Mandatory)][string] $Observations
)
# 従来の呼び出し方を維持し、集計は CLI に一本化する。
& dotnet (Join-Path $PSScriptRoot 'bin/Debug/net10.0/Understandability.dll') evaluate $Report $Observations
if ($LASTEXITCODE -ne 0) { throw '観測データの評価に失敗しました。' }
