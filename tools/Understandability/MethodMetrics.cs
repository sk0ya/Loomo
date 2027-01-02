using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

record MethodMetric(string Key, string Name, string File, int Line, int Statements, int Branches,
    int Parameters, bool Static, string[] FieldsRead, string[] FieldsWritten, int UnresolvedNames, int Flags, string Body, string Owner, string Symbol, Diagnosis Diagnosis);

static class MethodMetrics
{
    static string Fingerprint(SyntaxNode? body)
    {
        if (body == null) return "";
        var tokens = string.Join(" ", body.DescendantTokens().Select(t => t.Text));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(tokens)));
    }

    static readonly Lazy<MetadataReference[]> Runtime = new(() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p).StartsWith("System.") || p == typeof(object).Assembly.Location)
            .Select(p => MetadataReference.CreateFromFile(p)).ToArray());

    public static List<MethodMetric> Collect(IEnumerable<SyntaxTree> trees, string root, KnowledgeEngine engine, Compilation? project = null)
    {
        var compilation = project ?? CSharpCompilation.Create("Observation", trees,
            Runtime.Value);
        var result = new List<MethodMetric>();
        foreach (var tree in trees) {
            var model = compilation.GetSemanticModel(tree);
            foreach (var method in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()) {
                var nodes = method.DescendantNodes(n => n == method ||
                    n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)).ToArray();
                var reads = new HashSet<string>();
                var writes = new HashSet<string>();
                int unresolved = 0;
                foreach (var name in nodes.OfType<IdentifierNameSyntax>()) {
                    var info = model.GetSymbolInfo(name);
                    var symbol = info.Symbol;
                    if (symbol == null && info.CandidateSymbols is [IFieldSymbol candidate])
                        symbol = candidate;
                    if (symbol == null) { unresolved++; continue; }
                    if (symbol is not IFieldSymbol field || field.IsConst || field.ContainingType.IsTupleType || field.ContainingType.TypeKind == TypeKind.Enum) continue;
                    // メンバー名だけを代入先として扱う。配列要素やオブジェクト内部の変更は含めない。
                    SyntaxNode target = name.Parent is MemberAccessExpressionSyntax access && access.Name == name ? access : name;
                    var assignment = target.Parent as AssignmentExpressionSyntax;
                    bool assigned = assignment?.Left == target;
                    bool increment = target.Parent is PostfixUnaryExpressionSyntax post &&
                        (post.IsKind(SyntaxKind.PostIncrementExpression) || post.IsKind(SyntaxKind.PostDecrementExpression)) ||
                        target.Parent is PrefixUnaryExpressionSyntax pre &&
                        (pre.IsKind(SyntaxKind.PreIncrementExpression) || pre.IsKind(SyntaxKind.PreDecrementExpression));
                    var kind = (target.Parent as ArgumentSyntax)?.RefKindKeyword.Kind();
                    var id = field.ToDisplayString();
                    if (assigned || increment || kind is SyntaxKind.OutKeyword or SyntaxKind.RefKeyword) writes.Add(id);
                    if (kind != SyntaxKind.OutKeyword && (!assigned || !assignment!.IsKind(SyntaxKind.SimpleAssignmentExpression))) reads.Add(id);
                }
                var declared = model.GetDeclaredSymbol(method);
                var owner = declared?.ContainingType.ToDisplayString() ?? "?";
                var parameters = method.ParameterList.Parameters.Select(p =>
                    string.Concat(p.Modifiers.Select(t => t.Text + " ")) + p.Type?.WithoutTrivia().ToString());
                var symbolName = $"{owner}.{method.ExplicitInterfaceSpecifier}{method.Identifier.Text}{method.TypeParameterList}({string.Join(", ", parameters)})";
                result.Add(new(symbolName, method.Identifier.ValueText, Path.GetRelativePath(root, tree.FilePath),
                    method.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                    nodes.Count(n => n is StatementSyntax and not BlockSyntax),
                    nodes.Count(n => n is IfStatementSyntax or SwitchExpressionArmSyntax or CaseSwitchLabelSyntax or CasePatternSwitchLabelSyntax or ConditionalExpressionSyntax),
                    method.ParameterList.Parameters.Count, method.Modifiers.Any(SyntaxKind.StaticKeyword),
                    reads.Order().ToArray(), writes.Order().ToArray(), unresolved,
                    nodes.OfType<ArgumentSyntax>().Count(a => a.NameColon == null &&
                        (a.Expression.IsKind(SyntaxKind.TrueLiteralExpression) || a.Expression.IsKind(SyntaxKind.FalseLiteralExpression))),
                    Fingerprint(method.Body ?? (SyntaxNode?)method.ExpressionBody),
                    owner, declared?.ToDisplayString() ?? symbolName, engine.Analyze(method, nodes, model)));
            }
        }
        return result;
    }
}




