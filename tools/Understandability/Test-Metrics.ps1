$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'Understandability.csproj'
$temp = Join-Path ([IO.Path]::GetTempPath()) ("metrics-" + [guid]::NewGuid() + ".cs")
try {
    'class C { int state; void Write() { state = 1; } int Read() => state; int Shadow(int state) => state; void Increment() { state++; } }' | Set-Content $temp
    $r = ((& dotnet run --no-build --project $project -- $temp --json) -join "`n") | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0) { throw '解析失敗' }
    $write = $r.Methods | Where-Object Name -eq Write
    $read = $r.Methods | Where-Object Name -eq Read
    $shadow = $r.Methods | Where-Object Name -eq Shadow
    $increment = $r.Methods | Where-Object Name -eq Increment
    if ($write.FieldsWritten.Count -ne 1 -or $write.FieldsRead.Count -ne 0) { throw '単純代入の分類に失敗' }
    if ($read.FieldsRead.Count -ne 1 -or $read.FieldsWritten.Count -ne 0) { throw '読み取りの分類に失敗' }
    if ($shadow.FieldsRead.Count -ne 0) { throw '同名引数をフィールドと誤認' }
    if ($increment.FieldsRead.Count -ne 1 -or $increment.FieldsWritten.Count -ne 1) { throw '増分の分類に失敗' }
    Write-Output '状態依存の4ケース成功'
} finally { Remove-Item -LiteralPath $temp -ErrorAction SilentlyContinue }
