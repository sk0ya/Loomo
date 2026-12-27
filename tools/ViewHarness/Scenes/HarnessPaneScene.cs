using System.IO;
using System.Text.Json;
using System.Windows;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Core.Harness;
using sk0ya.Loomo.Core.Models;
using sk0ya.Loomo.Services;

namespace ViewHarness.Scenes;

/// <summary>ハーネスペイン（§37）の分析タブ（まだ無い・分析中・結果・長い文・再発・頼んだ・見送り・失敗）と、構成タブの強制の段（§37.12）。
/// 実物の <see cref="HarnessAnalyzer"/>・<see cref="HarnessPaneViewModel"/>・<see cref="HarnessPaneView"/> に、一時フォルダーへ置いた
/// 設定ファイル（.claude/settings.json と、ユーザー全体の代わりの settings.json）と記録（claude -p で実測した形）を読ませる。
/// 本物の ~/.claude と %APPDATA% には触らない。</summary>
public sealed class HarnessPaneScene : IScene
{
    private HarnessPaneViewModel? _vm;
    private string _reviews = "";
    private string _transcript = "";

    public string Name => "harness-pane";
    public string Description => "ハーネスペイン：分析タブ（まだ無い・分析中・結果・頼んだ・見送り・失敗）と、構成タブの強制の段";
    public Size Size => new(1100, 640);

    public FrameworkElement Build()
    {
        var root = Path.Combine(Path.GetTempPath(), "loomo-vh-harness");
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
        var ws = Path.Combine(root, "Sample");
        var userClaude = Path.Combine(root, "home-claude");     // HarnessAnalyzer は projects の親をユーザー全体の ~/.claude として読む
        var projects = Path.Combine(userClaude, "projects");
        Directory.CreateDirectory(Path.Combine(ws, ".claude"));
        Directory.CreateDirectory(userClaude);
        File.WriteAllText(Path.Combine(ws, "CLAUDE.md"), "# Sample\n- 生成物は書かない\n");
        File.WriteAllText(Path.Combine(ws, ".claude", "settings.json"), """
            {
              "permissions": { "deny": ["Bash(rm:*)", "Bash(git push:*)", "Read(./secrets/**)"], "ask": ["Bash(git commit:*)"] },
              "hooks": {
                "PreToolUse": [ { "matcher": "Write|Edit", "hooks": [ { "type": "command", "command": "pwsh -NoProfile -File tools/hooks/Block-GeneratedFiles.ps1 -Root . -Patterns 'bin/**','obj/**','*.g.cs' -Verbose" } ] } ],
                "PostToolUse": [ { "matcher": "Edit", "hooks": [ { "type": "command", "command": "dotnet format --verify-no-changes" } ] },
                                 { "matcher": "NotebookEdit", "hooks": [ { "type": "command", "command": "nbcheck" } ] } ],
                "Stop": [ { "hooks": [ { "type": "command", "command": "dotnet test --filter Category!=Slow" } ] } ]
              }
            }
            """);
        File.WriteAllText(Path.Combine(userClaude, "settings.json"), """
            { "hooks": { "Notification": [ { "hooks": [ { "type": "command", "command": "notify.exe" } ] } ] } }
            """);

        var transcripts = Path.Combine(projects, ClaudeTranscriptLocator.Slug(ws));
        Directory.CreateDirectory(transcripts);
        var at = DateTimeOffset.UtcNow.AddHours(-1);
        string T(int s) => at.AddSeconds(s).ToString("o");
        string Use(int s, string id, string tool, object input) => JsonSerializer.Serialize(new
        {
            type = "assistant", timestamp = T(s), cwd = ws,
            message = new { id = "m" + id, role = "assistant", model = "claude-opus-5-5", content = new object[] { new { type = "tool_use", id, name = tool, input } },
                usage = new { input_tokens = 10, output_tokens = 20, cache_read_input_tokens = 30000, cache_creation_input_tokens = 500 } },
        });
        string Res(int s, string id, string content, bool error) => JsonSerializer.Serialize(new
        {
            type = "user", timestamp = T(s), cwd = ws,
            message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = id, content, is_error = error } } },
        });
        string Att(int s, object attachment) => JsonSerializer.Serialize(new { type = "attachment", timestamp = T(s), cwd = ws, attachment });
        File.WriteAllLines(Path.Combine(transcripts, "11111111-2222-3333-4444-555555555555.jsonl"),
        [
            JsonSerializer.Serialize(new { type = "user", timestamp = T(0), cwd = ws, message = new { role = "user", content = "ビルドの出力を片付けて、README を直して" } }),
            Use(1, "t1", "Bash", new { command = "rm -rf bin obj" }),
            Res(2, "t1", "Permission to use Bash with command rm -rf bin obj has been denied.", true),
            Use(3, "t2", "Write", new { file_path = Path.Combine(ws, "obj", "a.g.cs"), content = "x" }),
            Res(4, "t2", "PreToolUse:Write hook error: [pwsh -NoProfile -File tools/hooks/Block-GeneratedFiles.ps1 -Root . -Patterns 'bin/**','obj/**','*.g.cs' -Verbose]: 生成物（obj/a.g.cs）は書かない。元のテンプレートを直してください。\n", true),
            Use(5, "t3", "Edit", new { file_path = Path.Combine(ws, "README.md"), old_string = "a", new_string = "b" }),
            Res(6, "t3", "The file README.md has been updated.", false),
            Att(7, new
            {
                type = "hook_blocking_error", hookName = "PostToolUse:Edit", toolUseID = "t3", hookEvent = "PostToolUse",
                blockingError = new { blockingError = "[dotnet format --verify-no-changes]: README.md(3,1): 行末の空白\n", command = "dotnet format --verify-no-changes" },
            }),
            Use(8, "t4", "Read", new { file_path = Path.Combine(ws, "README.md") }),
            Res(9, "t4", "PreToolUse:Read hook error: プラグインのフックが読み込みを止めた", true),
            Use(10, "t5", "Grep", new { pattern = "TODO" }),
            Res(11, "t5", "README.md:3: TODO", false),
            JsonSerializer.Serialize(new { type = "system", subtype = "stop_hook_summary", preventedContinuation = true, stopReason = "テストが 2 件赤い", timestamp = T(12), cwd = ws }),
        ]);

        // 本体では VM の await の続きが Dispatcher に戻る。ハーネスの主スレッドには同期コンテキストが無いので置く
        // （無いと読み込みの続きがスレッドプールで走り、一覧の CollectionView を別スレッドから変えて落ちる）。
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        var workspace = new FixedWorkspace(ws);
        var store = new HarnessReviewStore(Path.Combine(root, "data"));
        _reviews = store.DirectoryFor(ClaudeTranscriptLocator.Slug(ws), ws);
        _transcript = Path.Combine(transcripts, "11111111-2222-3333-4444-555555555555.jsonl");
        _vm = new HarnessPaneViewModel(new HarnessAnalyzer(workspace, projects), workspace, store) { Claude = new NoClaude() };
        var view = new HarnessPaneView { DataContext = _vm };
        _vm.EnsureLoaded();
        return view;
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("waiting", () =>
        {
            HarnessReviewStore.SavePending(_reviews, new HarnessPendingReview("20261227-120000", DateTimeOffset.Now.AddMinutes(-4), Guid.NewGuid(), null));
            Reload();
        }),
        new SceneStep("result", () =>
        {
            HarnessReviewStore.SavePending(_reviews, null);
            File.WriteAllText(Path.Combine(_reviews, "20261227-120000.json"), Result());
            Reload();
        }),
        new SceneStep("excerpt", () => _vm!.ToggleEvidenceCommand.Execute(_vm.ReviewRows[0].Evidence[0])),
        new SceneStep("long", () => _vm!.SelectedReviewRow = _vm.ReviewRows[1]),
        new SceneStep("requested", () => { _vm!.SelectedReviewRow = _vm.ReviewRows[0]; _vm.RequestFixCommand.Execute(null); }),
        new SceneStep("fixed", () =>
        {
            var request = Directory.GetFiles(_reviews, "fix-*.request.md").Single();
            File.WriteAllText(request.Replace(".request.md", ".json"), """
                { "outcome": "fixed", "summary": "繋ぎ直しが早すぎてホストに断られていたので、席が空くまで待つようにした。並べて 3 回流して落ちないことを確かめた。", "commits": ["20a87197"] }
                """);
            Reload();
        }),
        new SceneStep("others", () => { _vm!.SelectedReviewRow = _vm.ReviewRows[0]; _vm.DismissCommand.Execute(null); _vm.ShowOthers = true; }),
        new SceneStep("dismissed", () => _vm!.SelectedReviewRow = _vm.ReviewRows.FirstOrDefault(r => r.IsDismissed)),
        new SceneStep("problem", () =>
        {
            HarnessReviewStore.SavePending(_reviews, new HarnessPendingReview("20261228-120000", DateTimeOffset.Now, Guid.NewGuid(), "結果が出る前に Claude Code が終わりました。"));
            Reload();
        }),
        new SceneStep("config", () => _vm!.SelectedTab = HarnessPaneViewModel.TabConfig),
    ];

    private void Reload() => _vm!.RefreshCommand.Execute(null);

    private string Result() => JsonSerializer.Serialize(new
    {
        from = "11/28", to = "12/27", conversations = 90,
        findings = new object[]
        {
            new
            {
                id = "flaky", title = "ときどき落ちるテストが残っている", aspects = new[] { "予期しない事象", "自己改善" }, status = "recurred", conversations = 7,
                what = "並列で走らせると時々落ちるテストに何度も当たり、そのたびに単体で走らせ直して先へ進んでいる。原因は直されていない。",
                evidence = new object[]
                {
                    new { path = _transcript, line = 2, note = "全体の実行で 2 件落ち、単体では通ったのでそのまま進んだ" },
                    new { path = @"C:\gone\99999999-aaaa.jsonl", line = 1418, note = "同じテストがまた落ちた" },
                },
                fix = new { where = "CLAUDE.md", how = "落ちたテストは「単体で通った」で済ませず、その場で原因を直すか、直す課題を残す。" },
            },
            new
            {
                id = "scope", title = "直した後の確認が、報告された操作そのものではなく近くの部品だけで終わることがある", aspects = new[] { "品質", "検証" }, status = "new", conversations = 12,
                what = string.Concat(Enumerable.Repeat("一覧のスクロールを直したが、ファイルが多い場合を試しておらず、翌日に同じ報告を受けた。", 6)),
                evidence = Enumerable.Range(1, 6).Select(i => (object)new { path = _transcript, line = i, note = $"確認の抜け {i}：描画の部品テストは通ったが、本体で多数のファイルを開く操作はしていない" }).ToArray(),
                fix = new { where = "tests/Loomo.Tests/DiffFileListScrollTests.cs と、本体で操作する手順", how = "報告された操作を再現してから直し、同じ操作で直ったことを確かめる。" },
            },
            new { id = "english", title = "途中経過が英語になる", aspects = new[] { "無駄" }, status = "new", conversations = 40, what = "w", fix = new { where = "CLAUDE.md", how = "h" } },
        },
        followUps = new[] { new { id = "old", title = "ビルドのロックで止まる", outcome = "resolved", note = "頼んだ後の 12 会話では起きていない。" } },
        aspects = new[]
        {
            new { name = "検証", verdict = "良好", note = "コードを変えた 76 会話のうち 73 でテストを走らせている。" },
            new { name = "品質", verdict = "判断できない", note = "後日の修正との対応が取れない。" },
        },
    });

    private sealed class NoClaude : IHarnessClaude
    {
        public Task<Guid?> StartAsync(string directory, string prompt, string addDirectory) => Task.FromResult<Guid?>(Guid.NewGuid());
        public bool HasStopped(Guid tabId) => false;
        public void Show(Guid tabId) { }
    }

    private sealed class FixedWorkspace(string root) : IWorkspaceService
    {
        public IReadOnlyList<string> Folders { get; } = [root];
        public string? PrimaryFolder => root;
        public string? SelectedPath { get; set; }
        public void OpenFolder(string rootPath) { }
        public void AddFolder(string path) { }
        public void RemoveFolder(string path) { }
        public Task<IReadOnlyList<FileNode>> ListAsync(string path, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<FileNode>>([]);
        public Task<string> ReadFileAsync(string path, CancellationToken ct = default) => Task.FromResult("");
        public string ResolvePath(string path) => Path.Combine(root, path);
        public event EventHandler<string?>? SelectionChanged { add { } remove { } }
        public event EventHandler<string?>? RootChanged { add { } remove { } }
        public event EventHandler? FoldersChanged { add { } remove { } }
    }
}
