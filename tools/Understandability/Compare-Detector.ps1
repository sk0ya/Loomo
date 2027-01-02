param(
    [Parameter(Mandatory)][string]$Baseline,
    [string]$Target = 'src/Loomo.Core',
    [string]$Output
)
# 以前の引数を受け取り、新しい CLI と同じ判定で比較する。
$ErrorActionPreference = 'Stop'
$cli = Join-Path $PSScriptRoot 'bin/Debug/net10.0/Understandability.dll'
$current = [IO.Path]::GetTempFileName()
try {
    & dotnet $cli analyze $Target > $current
    if ($LASTEXITCODE -ne 0) { throw (Get-Content -LiteralPath $current -Raw | ConvertFrom-Json).Errors[0] }
    $raw = & dotnet $cli compare $Baseline $current
    $report = $raw | ConvertFrom-Json -Depth 64
    if ($LASTEXITCODE -ne 0) { throw $report.Errors[0] }
    $report.Summary | Format-Table -AutoSize
    $report.Methods | ForEach-Object {
        $method = $_.After ?? $_.Before
        [pscustomobject]@{ Method=$method.Key; Match=$_.Kind; Delta=$_.PointsDelta; Changes=$_.Changes -join ' / ' }
    } | Format-Table -Wrap
    $report.Comparison | Format-Table -AutoSize
    if ($Output) {
        [pscustomobject]@{ Comparison=$report.Comparison; MethodChanges=$report.Methods
            Current=(Get-Content -LiteralPath $current -Raw | ConvertFrom-Json -Depth 64) } |
            ConvertTo-Json -Depth 64 | Set-Content -LiteralPath $Output -Encoding utf8
    }
} finally {
    Remove-Item -LiteralPath $current -ErrorAction SilentlyContinue
}
