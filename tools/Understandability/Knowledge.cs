using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

record Concept(string Id, string Label, string Category, int Weight,
    string[]? Requires = null, string[]? Syntax = null, string[]? Symbols = null);
record Rule(string Id, int Weight, string[] Members, string Reason, string Suggestion);
record Catalog(string Version, Concept[] Knowledge, Rule[] Relations);
record Evidence(string Id, int Line, string Source);
record Link(string Id, int[] Lines, string Evidence);
record Call(string Target, int Line);
record Diagnosis(int Points, Evidence[] Knowledge, Link[] Relations, Call[] Calls, int UnresolvedCalls,
    Dictionary<string, int> CategoryPoints, int RelationPoints);

sealed class KnowledgeEngine
{
    public Catalog Catalog { get; }
    readonly Dictionary<string, Concept> concepts;
    readonly Dictionary<string, Rule> rules;
    readonly ILookup<SyntaxKind, string> syntax;
    readonly ILookup<string, string> symbols;

    public KnowledgeEngine(string file)
    {
        Catalog = JsonSerializer.Deserialize<Catalog>(File.ReadAllText(file), new JsonSerializerOptions {
            PropertyNameCaseInsensitive = true, RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true }) ?? throw new ArgumentException("知識定義が空です。");
        concepts = Catalog.Knowledge.ToDictionary(c => c.Id);
        rules = Catalog.Relations.ToDictionary(r => r.Id);
        syntax = concepts.Values.SelectMany(c => (c.Syntax ?? []).Select(s =>
            (Kind: Enum.Parse<SyntaxKind>(s), c.Id))).ToLookup(x => x.Kind, x => x.Id);
        symbols = concepts.Values.SelectMany(c => (c.Symbols ?? []).Select(s =>
            (Symbol: s, c.Id))).ToLookup(x => x.Symbol, x => x.Id);
        var active = new HashSet<string>();
        var done = new HashSet<string>();
        void Check(string id)
        {
            if (done.Contains(id)) return;
            if (!concepts.TryGetValue(id, out var c) || c.Weight < 0 || !active.Add(id))
                throw new ArgumentException($"未定義、負の重み、または循環する前提知識 {id}");
            foreach (var next in c.Requires ?? []) Check(next);
            active.Remove(id);
            done.Add(id);
        }
        foreach (var id in concepts.Keys) Check(id);
        foreach (var rule in rules.Values) {
            if (rule.Weight < 0 || rule.Members.Length < 2 ||
                rule.Id is not ("async-permit" or "linq-lambda" or "async-dispose"))
                throw new ArgumentException($"組み合わせ定義を確認してください {rule.Id}");
            foreach (var member in rule.Members) Check(member);
        }
    }

    public int Cost(IEnumerable<string> ids, IEnumerable<string> links) =>
        ids.Distinct().Sum(id => concepts[id].Weight) + links.Distinct().Sum(id => rules[id].Weight);

    static int Line(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
    public Diagnosis Analyze(MethodDeclarationSyntax method, SyntaxNode[] nodes, SemanticModel model)
    {
        var facts = new Dictionary<string, Evidence>();
        var links = new List<Link>();
        var calls = new List<Call>();
        int unknown = 0;
        void Hit(string id, SyntaxNode n, string source) => facts.TryAdd(id, new(id, Line(n), source));
        void Match(string symbol, SyntaxNode n)
        {
            foreach (var id in symbols[symbol]) Hit(id, n, symbol);
        }
        var self = model.GetDeclaredSymbol(method);
        // ラムダに渡した業務条件も知識に含める。遅延実行される本体の呼び出しは直接呼び出しに含めない。
        foreach (var lambda in nodes.OfType<AnonymousFunctionExpressionSyntax>())
            foreach (var name in lambda.DescendantNodes(n => n is not LocalFunctionStatementSyntax).OfType<SimpleNameSyntax>())
                if (model.GetSymbolInfo(name).Symbol is { } member && member is IPropertySymbol or IFieldSymbol)
                    Match(member.ToDisplayString(), name);
        foreach (var node in nodes.Prepend(method)) {
            if (node is LocalFunctionStatementSyntax) continue;
            foreach (var id in syntax[node.Kind()]) Hit(id, node, node.Kind().ToString());
            foreach (var token in node.ChildTokens())
                foreach (var id in syntax[token.Kind()]) Hit(id, node, token.Kind().ToString());
            if (node is SimpleNameSyntax name && model.GetSymbolInfo(name).Symbol is { } s) {
                if (s is INamedTypeSymbol t) Match(t.OriginalDefinition.ToDisplayString(), name);
                else if (s is IPropertySymbol or IFieldSymbol) Match(s.ToDisplayString(), name);
            }
            if (node is UsingStatementSyntax { AwaitKeyword.RawKind: not 0 } or
                LocalDeclarationStatementSyntax { AwaitKeyword.RawKind: not 0, UsingKeyword.RawKind: not 0 }) {
                if (concepts.ContainsKey("csharp.async")) Hit("csharp.async", node, "await using");
                links.Add(new("async-dispose", [Line(node)], "await using"));
            }
            if (node is not InvocationExpressionSyntax invocation) continue;
            if (model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol target) { unknown++; continue; }
            var original = (target.ReducedFrom ?? target).OriginalDefinition;
            var owner = original.ContainingType?.OriginalDefinition.ToDisplayString();
            Match(owner + "." + original.Name, node);
            if (owner != null) Match(owner, node);
            if (original.DeclaringSyntaxReferences.Length > 0)
                calls.Add(new(original.ToDisplayString(), Line(node)));
            if (SymbolEqualityComparer.Default.Equals(self, original) && concepts.ContainsKey("algorithm.recursion"))
                Hit("algorithm.recursion", node, original.ToDisplayString());
            if (owner is "System.Linq.Enumerable" or "System.Linq.Queryable")
                foreach (var arg in invocation.ArgumentList.Arguments)
                    if (arg.Expression is AnonymousFunctionExpressionSyntax)
                        links.Add(new("linq-lambda", [Line(node), Line(arg)], owner + "." + original.Name));
        }
        foreach (var block in nodes.OfType<TryStatementSyntax>())
            if (PermitLink(block, model) is { } link) links.Add(link);

        void Expand(string id)
        {
            foreach (var pre in concepts[id].Requires ?? [])
                if (facts.TryAdd(pre, new(pre, facts[id].Line, "前提 " + id))) Expand(pre);
        }
        foreach (var id in facts.Keys.ToArray()) Expand(id);
        links.RemoveAll(l => !rules.TryGetValue(l.Id, out var rule) || !rule.Members.All(facts.ContainsKey));
        var categories = facts.Keys.Select(id => concepts[id]).GroupBy(c => c.Category)
            .ToDictionary(g => g.Key, g => g.Sum(c => c.Weight));
        var relationPoints = Cost([], links.Select(l => l.Id));
        return new(categories.Values.Sum() + relationPoints, facts.Values.ToArray(), links.ToArray(),
            calls.ToArray(), unknown, categories, relationPoints);
    }

    // 直前で成功を待ち、同じ変数を finally で直接解放する形に限定する。
    static Link? PermitLink(TryStatementSyntax attempt, SemanticModel model)
    {
        if (attempt.Finally == null || attempt.Parent is not BlockSyntax scope) return null;
        var index = scope.Statements.IndexOf(attempt);
        if (index < 1 || scope.Statements[index - 1] is not ExpressionStatementSyntax {
            Expression: AwaitExpressionSyntax { Expression: InvocationExpressionSyntax wait } }) return null;
        if (wait.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ConfigureAwait",
            Expression: InvocationExpressionSyntax inner }) wait = inner;
        ISymbol? Receiver(InvocationExpressionSyntax call, string name)
        {
            if (model.GetOperation(call) is not IInvocationOperation op ||
                op.TargetMethod.Name != name || op.TargetMethod.ContainingType.ToDisplayString() != "System.Threading.SemaphoreSlim") return null;
            if (name == "WaitAsync" && op.TargetMethod.ReturnType.ToDisplayString() != "System.Threading.Tasks.Task") return null;
            return op.Instance switch {
                IFieldReferenceOperation { Instance: null or IInstanceReferenceOperation } f => f.Field,
                ILocalReferenceOperation l => l.Local,
                IParameterReferenceOperation p => p.Parameter,
                _ => null
            };
        }
        var receiver = Receiver(wait, "WaitAsync");
        if (receiver == null) return null;
        foreach (var statement in attempt.Finally.Block.Statements.OfType<ExpressionStatementSyntax>()) {
            if (statement.Expression is not InvocationExpressionSyntax release ||
                !SymbolEqualityComparer.Default.Equals(receiver, Receiver(release, "Release"))) continue;
            var flow = model.AnalyzeDataFlow(attempt);
            if (flow is not { Succeeded: true } || flow.WrittenInside.Contains(receiver, SymbolEqualityComparer.Default)) continue;
            return new("async-permit", [Line(wait), Line(attempt), Line(release)],
                $"{receiver.Name}.WaitAsync → try → finally → {receiver.Name}.Release");
        }
        return null;
    }
}
