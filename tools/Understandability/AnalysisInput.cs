using Microsoft.Build.Locator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.MSBuild;

record AnalysisInput(Compilation? Compilation, SyntaxTree[] Trees)
{
    public static bool Include(string file) =>
        file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) &&
        !file.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) &&
        !file.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase);

    public static IEnumerable<AnalysisInput> Read(string path, string root, List<string> warnings)
    {
        if (File.Exists(path) && Path.GetExtension(path).ToLowerInvariant() is ".sln" or ".csproj" or ".slnx") {
            MSBuildLocator.RegisterDefaults();
            return Projects(path, warnings);
        }
        var files = File.Exists(path) ? new[] { path } :
            Directory.EnumerateFiles(path, "*.cs", new EnumerationOptions {
                RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint,
                IgnoreInaccessible = false
            }).Where(p => !Path.GetRelativePath(root, p).Split(Path.DirectorySeparatorChar).Any(s =>
                s is "bin" or "obj" or ".git" or "node_modules"));
        return [new(null, files.Where(Include).Order(StringComparer.Ordinal)
            .Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), path: f)).ToArray())];
    }

    static IEnumerable<AnalysisInput> Projects(string path, List<string> warnings)
    {
        using var workspace = MSBuildWorkspace.Create();
        var solution = path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
            ? workspace.OpenProjectAsync(path).GetAwaiter().GetResult().Solution
            : workspace.OpenSolutionAsync(path).GetAwaiter().GetResult();
        foreach (var project in solution.Projects.Where(p => p.Language == LanguageNames.CSharp)) {
            if (path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(path, project.FilePath, StringComparison.OrdinalIgnoreCase)) continue;
            var compilation = project.GetCompilationAsync().GetAwaiter().GetResult()
                ?? throw new IOException($"解析できません {project.Name}");
            var source = project.Documents.Where(d => d.FilePath != null && Include(d.FilePath) &&
                !d.FilePath.Split(Path.DirectorySeparatorChar).Contains("obj")).Select(d => d.FilePath).ToHashSet();
            yield return new(compilation, compilation.SyntaxTrees.Where(t => source.Contains(t.FilePath)).ToArray());
        }
        foreach (var diagnostic in workspace.Diagnostics) {
            if (diagnostic.Kind == WorkspaceDiagnosticKind.Failure) throw new IOException(diagnostic.Message);
            warnings.Add(diagnostic.Message);
        }
    }
}

record FeatureReport(ScopeSummary Summary, string[] Members, string[] Unmatched, int UnresolvedCalls);

record ScopeSummary(string Name, int Methods, int Points, string[] Knowledge, string[] Relations)
{
    public static ScopeSummary Summarize(string name, IEnumerable<MethodMetric> methods, KnowledgeEngine engine)
    {
        var members = methods.ToArray();
        var ids = members.SelectMany(m => m.Diagnosis.Knowledge).Select(x => x.Id).Distinct().Order().ToArray();
        var links = members.SelectMany(m => m.Diagnosis.Relations).Select(x => x.Id).Distinct().Order().ToArray();
        return new(name, members.Length, engine.Cost(ids, links), ids, links);
    }

    public static FeatureReport? Feature(string? entry, List<MethodMetric> methods, KnowledgeEngine engine)
    {
        if (entry == null) return null;
        var roots = methods.Where(m => m.Key == entry || m.Symbol == entry || m.Name == entry).ToArray();
        if (roots.Length != 1) throw new ArgumentException($"入口 {entry} の一致は {roots.Length} 件です。JSON の Key で一意に指定してください。");
        var lookup = methods.ToLookup(m => m.Symbol);
        var seen = new HashSet<MethodMetric>();
        var queue = new Queue<MethodMetric>(roots);
        var skipped = new HashSet<string>();
        while (queue.TryDequeue(out var current)) {
            if (!seen.Add(current)) continue;
            foreach (var call in current.Diagnosis.Calls) {
                var targets = lookup[call.Target];
                if (targets.Count() == 1) queue.Enqueue(targets.Single());
                else skipped.Add(call.Target);
            }
        }
        return new(Summarize(entry, seen, engine), seen.Select(m => m.Key).Order().ToArray(),
            skipped.Order().ToArray(), seen.Sum(m => m.Diagnosis.UnresolvedCalls));
    }
}
