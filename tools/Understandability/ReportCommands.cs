using System.Text.Json;

// 保存済みの解析結果をそのまま再利用する。比較時に現在の作業ツリーや定義は読み込まない。
static class ReportCommands
{
    record Report(int SchemaVersion, Catalog Catalog, MethodMetric[] Methods, Finding[] Findings, string[] Errors);
    record Trial(string File, string Key, double Seconds, bool Correct);

    static readonly JsonSerializerOptions Input = new() {
        PropertyNameCaseInsensitive = true, RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    static T Read<T>(string file) where T : class
    {
        using var stream = File.OpenRead(file);
        return JsonSerializer.Deserialize<T>(stream, Input) ?? throw new JsonException($"空の JSON です {file}");
    }

    static Report Load(string file)
    {
        var report = Read<Report>(file);
        if (report.SchemaVersion != 3 || report.Errors.Length != 0)
            throw new ArgumentException($"エラーのない analyze の全件出力が必要です {file}");
        return report;
    }

    public static object Compare(string beforePath, string afterPath, int? limit)
    {
        var before = Load(beforePath);
        var after = Load(afterPath);
        if (JsonSerializer.Serialize(before.Catalog) != JsonSerializer.Serialize(after.Catalog))
            throw new ArgumentException("知識定義が異なります。同じ定義で再解析してください。");
        var rules = before.Findings.Concat(after.Findings).Select(f => f.Rule).Distinct().Order()
            .Select(id => {
                var a = before.Findings.Count(f => f.Rule == id);
                var b = after.Findings.Count(f => f.Rule == id);
                return new { Rule = id, Before = a, After = b, Delta = b - a };
            });
        var rows = GitReview.Compare(before.Methods.ToList(), after.Methods.ToList()).ToArray();
        return new { Command = "compare", Estimated = true, Version = before.Catalog.Version,
            Comparison = rules, Summary = GitReview.Summary(rows), Methods = GitReview.SelectChanges(rows, limit) };
    }

    public static object Evaluate(string reportPath, string observations)
    {
        var report = Load(reportPath);
        var methods = report.Methods.ToLookup(m => (m.File, m.Key));
        var trials = Read<Trial[]>(observations);
        if (trials.Length == 0) throw new ArgumentException("観測記録がありません。");
        var rows = trials.Select(t => {
            var targets = methods[(t.File, t.Key)];
            if (targets.Count() != 1) throw new ArgumentException($"対象が一意に決まりません {t.File} {t.Key}");
            if (!double.IsFinite(t.Seconds) || t.Seconds <= 0) throw new ArgumentException($"時間が不正です {t.Key}");
            return new { targets.Single().Diagnosis.Points, t.Correct, t.Seconds };
        }).ToArray();
        var correct = rows.Where(r => r.Correct).ToArray();
        var rho = Correlation(correct.Select(r => (double)r.Points).ToArray(), correct.Select(r => r.Seconds).ToArray());
        return new { Command = "evaluate", report.Catalog.Version, Attempts = rows.Length, Correct = correct.Length,
            Accuracy = (double)correct.Length / rows.Length, SpearmanCorrectSeconds = rho,
            ByPoints = rows.GroupBy(r => r.Points).OrderBy(g => g.Key).Select(g =>
                new { Points = g.Key, Attempts = g.Count(), Correct = g.Count(r => r.Correct) }) };
    }

    static double[] CenteredRanks(double[] values)
    {
        var ranks = new double[values.Length];
        int offset = 0;
        foreach (var group in Enumerable.Range(0, values.Length).GroupBy(i => values[i]).OrderBy(g => g.Key)) {
            var rank = offset + (group.Count() - values.Length) / 2.0;
            foreach (int index in group) ranks[index] = rank;
            offset += group.Count();
        }
        return ranks;
    }

    static double? Correlation(double[] points, double[] seconds)
    {
        if (points.Length < 3) return null;
        var x = CenteredRanks(points);
        var y = CenteredRanks(seconds);
        var denominator = Math.Sqrt(x.Sum(v => v*v) * y.Sum(v => v*v));
        return denominator == 0 ? null : x.Zip(y, (a, b) => a*b).Sum() / denominator;
    }
}
