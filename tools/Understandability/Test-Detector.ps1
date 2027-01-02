$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'Understandability.csproj'
$temp = Join-Path ([IO.Path]::GetTempPath()) ("understanding-" + [guid]::NewGuid() + ".cs")
try {
    'class C { void M() { F(true); F(enabled: true); } void F(bool enabled) {} }' | Set-Content $temp
    $raw = & dotnet run --no-build --project $project -- $temp --json
    if ($LASTEXITCODE -ne 0) { throw '解析失敗' }
    $result = ($raw -join "`n") | ConvertFrom-Json
    if ($result.Findings.Count -ne 1 -or $result.Findings[0].Rule -ne 'UC003') { throw '名前付き引数の区別に失敗' }
    $body = ('if (true) { F(); } ' * 30)
    "class C { void M() { $body } void F() {} }" | Set-Content $temp
    $result = ((& dotnet run --no-build --project $project -- $temp --json) -join "`n") | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or $result.Findings.Count -ne 2) { throw '規模・分岐の検出に失敗' }
    'class {' | Set-Content $temp
    $null = & dotnet run --no-build --project $project -- $temp --json
    if ($LASTEXITCODE -ne 2) { throw '構文エラーの報告に失敗' }
    Write-Output '3 ケース成功'
} finally {
    Remove-Item -LiteralPath $temp -ErrorAction SilentlyContinue
}
