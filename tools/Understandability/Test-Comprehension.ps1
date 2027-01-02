$ErrorActionPreference = 'Stop'
$cli = Join-Path $PSScriptRoot 'bin/Debug/net10.0/Understandability.dll'
$folder = [IO.Directory]::CreateTempSubdirectory('loomo-comprehension-').FullName
function Invoke-Analysis {
    $raw = & dotnet $cli @args --json
    if ($LASTEXITCODE -ne 0) { throw "解析失敗 $args" }
    ($raw -join "`n") | ConvertFrom-Json -Depth 64
}
function Assert-Result($ok, $message) {
    if (!$ok) { throw $message }
    Write-Host "成功  $message"
}
Push-Location $folder
try {
    @"
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;

class Counter {
    readonly SemaphoreSlim gate = new(1);
    readonly SemaphoreSlim other = new(1);
    record Item(bool IsActive);
    Item[] values = new[] { new Item(true) };
    public async Task<int> GetCountAsync() {
        await gate.WaitAsync();
        try { return values.Count(x => x.IsActive); }
        finally { gate.Release(); }
    }
    public async Task WrongGate() {
        await gate.WaitAsync();
        try { Console.WriteLine(1); }
        finally { other.Release(); }
    }
    public async Task Timeout() {
        await gate.WaitAsync(100);
        try { Console.WriteLine(1); }
        finally { gate.Release(); }
    }
    public async Task Reassign(SemaphoreSlim s) {
        await s.WaitAsync();
        try { s = other; }
        finally { s.Release(); }
    }
    public async Task Separate() {
        await gate.WaitAsync();
        gate.Release();
        try { Console.WriteLine(1); }
        finally { Console.WriteLine(2); }
    }
    public int Recurse(int n) => n < 1 ? 0 : n + Recurse(n - 1);
    public int Start() => Recurse(2) + Recurse(3);
    public async Task DisposeAsync(System.IO.Stream source) {
        await using var stream = source;
        await stream.FlushAsync();
    }
    public int Fake() => Count(x => x > 0);
    int Count(Func<int,bool> filter) => 0;
}
"@ | Set-Content Counter.cs
    $report = Invoke-Analysis Counter.cs --entry Start
    $sample = $report.Methods | Where-Object Name -eq GetCountAsync
    Assert-Result ($sample.Diagnosis.Relations.Id -contains 'async-permit' -and $sample.Diagnosis.Relations.Id -contains 'linq-lambda') '非同期取得と finally 解放、LINQ へのラムダ引き渡し'
    Assert-Result ($sample.Diagnosis.Knowledge.Id -contains 'concurrency.shared') '前提知識を展開'
    foreach ($name in 'WrongGate','Timeout','Reassign','Separate','Fake') {
        $m = @($report.Methods | Where-Object Name -eq $name)
        Assert-Result ($m.Count -eq 1 -and $m[0].Diagnosis.Relations.Count -eq 0) "$name の誤検出なし"
    }
    Assert-Result (($report.Methods | Where-Object Name -eq DisposeAsync).Diagnosis.Relations.Id -contains 'async-dispose') '非同期解放'
    Assert-Result ($report.Feature.Members.Count -eq 2 -and $report.Feature.Summary.Knowledge -contains 'algorithm.recursion') '再帰の循環と呼び出し重複を除外'
    $domain = $report.Catalog | ConvertTo-Json -Depth 32 | ConvertFrom-Json
    $domain.Knowledge += @{ Id='domain.active'; Label='有効状態'; Category='業務'; Weight=2; Symbols=@('Counter.Item.IsActive') }
    $domain | ConvertTo-Json -Depth 32 | Set-Content domain.json
    $withDomain = Invoke-Analysis Counter.cs --rules domain.json
    $diagnosis = ($withDomain.Methods | Where-Object Name -eq GetCountAsync).Diagnosis
    Assert-Result ($diagnosis.Knowledge.Id -contains 'domain.active' -and $diagnosis.Points -eq $sample.Diagnosis.Points+2) 'ラムダ内の業務シンボルを明示定義で検出'
    $custom = $report.Catalog
    ($custom.Knowledge | Where-Object Id -eq csharp.method).Weight += 10
    $custom | ConvertTo-Json -Depth 20 | Set-Content custom.json
    $second = Invoke-Analysis Counter.cs --rules custom.json
    Assert-Result ((($second.Methods | Where-Object Name -eq GetCountAsync).Diagnosis.Points - $sample.Diagnosis.Points) -eq 10) '重み変更と重複計上の防止'
    Write-Host "GetCountAsync  $($sample.Diagnosis.Points) pt  知識 $($sample.Diagnosis.Knowledge.Count) 件"
    $report | ConvertTo-Json -Depth 32 | Set-Content report.json
    $cases = @($report.Methods | Sort-Object { $_.Diagnosis.Points } | Group-Object { $_.Diagnosis.Points } |
        Select-Object -First 3 | ForEach-Object {
            $method = $_.Group[0]
            @{File=$method.File; Key=$method.Key; Seconds=($method.Diagnosis.Points * 2); Correct=$true}
        })
    $cases += @{File=$sample.File; Key=$sample.Key; Seconds=100; Correct=$false}
    $cases | ConvertTo-Json | Set-Content observed.json
    $stats = Invoke-Analysis evaluate report.json observed.json
    $limited = (& dotnet $cli analyze Counter.cs --limit 1) | ConvertFrom-Json
    Assert-Result ($limited.MethodCount -gt 1 -and $limited.Methods.Count -eq 1) 'JSON 既定出力と件数制限'
    $same = Invoke-Analysis compare report.json report.json
    Assert-Result ($same.Summary.Total -eq 0) '同じ解析結果を比較'
    $failure = (& dotnet $cli analyze missing.cs) | ConvertFrom-Json
    Assert-Result ($LASTEXITCODE -eq 2 -and $failure.Errors.Count -gt 0) '入力エラーの JSON と終了コード'
    Assert-Result ($stats.SpearmanCorrectSeconds -eq 1 -and $stats.Accuracy -eq 0.75) '合成記録の順位相関と正答率'
    git init --quiet
    $body = 'int sum = 0; foreach (var x in items) { if (x > 0) sum += x; } return sum;'
    "class Original { int Total(int[] items) { $body } }" | Set-Content Original.cs
    git add Original.cs
    git -c user.name=Fixture -c user.email=fixture@example.invalid commit -qm baseline
    if ($LASTEXITCODE) { throw '一時リポジトリを初期化できません。' }
    $renamed = $body.Replace('sum','result').Replace('items','numbers').Replace('x','value')
    @"
class NewCode {
    int Copy(int[] items) { $body }
    int Renamed(int[] numbers) { $renamed }
    int Boundary(int[] numbers) { $($renamed.Replace('> 0','>= 0')) }
    int Other(string s) { var n = s.Trim(); if (n.Length == 0) return 0; return n.IndexOf('q'); }
}
"@ | Set-Content Extra.cs
    $diff = Invoke-Analysis diff
    foreach ($name in 'Copy','Renamed','Boundary') {
        $match = @($diff.Similarity | Where-Object { $_.Added.Name -eq $name -and $_.Existing.Name -eq 'Total' })
        Assert-Result ($match.Count -eq 1) "$name から既存の Total を検出"
        Write-Host "$name  $($match[0].Score.ToString('P1'))"
        if ($name -eq 'Boundary') { Assert-Result ($match[0].Score -lt 1) '演算子の違いを保持' }
    }
    Assert-Result ($diff.Similarity.Added.Name -notcontains 'Other') '無関係なメソッドを除外'
    git add Extra.cs
    git -c user.name=Fixture -c user.email=fixture@example.invalid commit -qm added
    'class Original {}' | Set-Content Original.cs
    $historical = Invoke-Analysis diff 'HEAD^' HEAD
    Assert-Result ($historical.Similarity.Count -eq 3) '過去差分の結果は作業ツリーに依存しない'
} finally {
    Pop-Location
    if ([IO.Path]::GetDirectoryName($folder).TrimEnd('\') -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
        [IO.Path]::GetFileName($folder).StartsWith('loomo-comprehension-')) {
        Remove-Item -LiteralPath $folder -Recurse -Force
    }
}
