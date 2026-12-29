using System.IO;
using System.Text.Json;
using System.Threading;
using System.Windows.Threading;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Harness;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>ハーネスペインの分析（§37.5）：結果の読み取り、一覧の組み立て、依頼への前回の引き継ぎ、
/// 始める→待つ→結果が入る／途中で終わる／見送る、の流れ。Claude Code は起こさない。</summary>
public sealed class HarnessReviewTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), $"loomo-harness-review-{Guid.NewGuid():N}");

    public HarnessReviewTests() => Directory.CreateDirectory(_base);

    public void Dispose()
    {
        try { Directory.Delete(_base, recursive: true); } catch (IOException) { }
    }

    private const string TwoFindings = """
        {
          "from": "11/28", "to": "12/27", "conversations": "90",
          "findings": [
            { "id": "flaky", "title": "不安定なテストが残る", "aspects": ["予期しない事象", "自己改善"], "status": "recurred", "conversations": 7,
              "what": "W", "evidence": [ { "path": "C:\\none\\a.jsonl", "line": 12, "note": "N" }, { "note": "場所が無い" } ],
              "fix": { "where": "AGENTS.md", "how": "H" } },
            { "id": "scope", "title": "確認の範囲が狭い" },
            { "id": "scope", "title": "同じ id は 1 つだけ" },
            { "id": "no-title" }
          ],
          "followUps": [ { "id": "old", "title": "前の件", "outcome": "resolved", "note": "起きていない" },
                         { "id": "flaky", "title": "不安定なテストが残る", "outcome": "recurred" } ],
          "aspects": [ { "name": "検証", "verdict": "良好", "note": "見た" } ],
          "extra": 1,
        }
        """;

    private static HarnessReviewDecision Decision(HarnessDecisionKind kind, string title, string review = "20261227-120000")
        => new(kind, DateTimeOffset.Parse("2026-12-20T00:00:00Z"), title, review);

    [Fact]
    public void Result_is_read_leniently_but_must_have_findings()
    {
        var review = HarnessReviewStore.Parse("20261227-120000", TwoFindings);

        Assert.Equal(["flaky", "scope"], review.Findings.Select(f => f.Id));
        Assert.Equal(90, review.Conversations);
        Assert.True(review.Findings[0].Recurred);
        Assert.Equal(12, Assert.Single(review.Findings[0].Evidence).Line);
        Assert.Equal("", review.Findings[1].FixWhere);
        Assert.Equal(new DateTime(2026, 12, 27, 12, 0, 0), review.At.LocalDateTime);

        Assert.Contains("行目", Assert.Throws<HarnessReviewFormatException>(() => HarnessReviewStore.Parse("x", "{ \"findings\": [")).Message);
        Assert.Contains("findings", Assert.Throws<HarnessReviewFormatException>(() => HarnessReviewStore.Parse("x", "{}")).Message);
    }

    [Fact]
    public void Latest_readable_result_wins_and_other_files_are_ignored()
    {
        File.WriteAllText(Path.Combine(_base, "20261201-100000.json"), TwoFindings);
        File.WriteAllText(Path.Combine(_base, "20261220-100000.json"), "{ \"findings\": [] }");
        File.WriteAllText(Path.Combine(_base, "20261227-100000.json"), "書きかけ");
        HarnessReviewStore.SaveDecisions(_base, new Dictionary<string, HarnessReviewDecision> { ["a"] = Decision(HarnessDecisionKind.Dismissed, "A") });

        Assert.Equal("20261220-100000", HarnessReviewStore.LoadLatest(_base)!.Id);
        Assert.Equal(HarnessDecisionKind.Dismissed, HarnessReviewStore.LoadDecisions(_base)["a"].Kind);
        Assert.Null(HarnessReviewStore.LoadLatest(Path.Combine(_base, "none")));
    }

    [Fact]
    public void Folders_that_collapse_to_the_same_name_do_not_share_results()
    {
        var store = new HarnessReviewStore(_base);
        Assert.NotEqual(store.DirectoryFor("C--a-b", @"C:\a-b"), store.DirectoryFor("C--a-b", @"C:\a_b"));
        Assert.Equal(store.DirectoryFor("C--a-b", @"C:\a-b"), store.DirectoryFor("C--a-b", @"c:\A-B\"));
    }

    [Fact]
    public void Rows_follow_what_the_human_decided()
    {
        var review = HarnessReviewStore.Parse("20261227-120000", TwoFindings);
        var decisions = new Dictionary<string, HarnessReviewDecision>
        {
            ["flaky"] = Decision(HarnessDecisionKind.Requested, "不安定なテストが残る"),
            ["gone"] = Decision(HarnessDecisionKind.Dismissed, "昔に見送ったもの"),
        };

        var (main, others) = HarnessReviewRows.Build(review, decisions, new Dictionary<string, HarnessFixResult>(), _ => null, _ => null);
        Assert.Equal([("scope", HarnessReviewRowKind.Open), ("flaky", HarnessReviewRowKind.Requested)], main.Select(r => (r.DecisionId!, r.Kind)));
        // また起きた件は要改善の側に出ているので、確認には重ねて出さない。
        Assert.Equal(["前の件", "検証", "昔に見送ったもの"], others.Select(r => r.Title));

        // 前の分析で頼んだだけのものは、次の分析でまた出たら要改善に戻る。
        decisions["flaky"] = Decision(HarnessDecisionKind.Requested, "不安定なテストが残る", review: "20261201-000000");
        Assert.All(HarnessReviewRows.Build(review, decisions, new Dictionary<string, HarnessFixResult>(), _ => null, _ => null).Main, r => Assert.True(r.IsOpen));
    }

    [Fact]
    public void Request_carries_over_the_previous_review()
    {
        var review = HarnessReviewStore.Parse("20261227-120000", TwoFindings);
        var text = HarnessAnalysisPrompt.Build([], [], DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, p => p, "r.json", previous: review,
            decisions: new Dictionary<string, HarnessReviewDecision>
            {
                ["flaky"] = Decision(HarnessDecisionKind.Requested, "不安定なテストが残る"),
                ["scope"] = Decision(HarnessDecisionKind.Dismissed, "確認の範囲が狭い"),
            });

        Assert.Contains("- `flaky` 不安定なテストが残る：直すよう頼んだ", text);
        Assert.Contains("載せない", text);
        Assert.Contains("- `scope` 確認の範囲が狭い\n", text.ReplaceLineEndings("\n"));
        Assert.DoesNotContain("- `scope` 確認の範囲が狭い：", text);
    }

    [Theory]
    [InlineData(@"C:\d\harness-reviews\ws\20261227-120000.request.md を読んで", true)]
    [InlineData(@"C:\d\harness-reviews\ws\fix-20261227-120000.request.md を読んで", false)]
    [InlineData("harness-reviews の置き場を変えて", false)]
    public void Only_the_analysis_itself_is_left_out(string prompt, bool isReview)
        => Assert.Equal(isReview, HarnessReviewStore.IsReviewRun(new HarnessRun { Id = "a", TranscriptPath = "a", Title = "a", Prompts = [prompt] }));

    [Fact]
    public void Fix_place_opens_only_when_the_file_exists()
    {
        File.WriteAllText(Path.Combine(_base, "AGENTS.md"), "x");
        Assert.Equal(Path.Combine(_base, "AGENTS.md"), HarnessPaneViewModel.ResolveFixPath("`AGENTS.md`", [_base]));
        Assert.Equal(Path.Combine(_base, "AGENTS.md"), HarnessPaneViewModel.ResolveFixPath("AGENTS.md（テストの節）", [_base]));
        Assert.Null(HarnessPaneViewModel.ResolveFixPath("テストの本体", [_base]));
        Assert.Null(HarnessPaneViewModel.ResolveFixPath("", [_base]));
    }

    [Fact]
    public void Excerpt_shows_the_talk_around_a_line_and_skips_the_machinery()
    {
        static string Line(string type, object content, bool meta = false) => JsonSerializer.Serialize(new { type, isMeta = meta, message = new { content } });
        string[] lines =
        [
            Line("user", "一つ目"), Line("assistant", new[] { new { type = "text", text = "返事" } }),
            Line("user", "差し込み", meta: true), Line("user", "<command-name>/clear</command-name>"),
            Line("user", new[] { new { type = "tool_result", content = "落ちた", is_error = true } }), "壊れた行 \"text\"",
            JsonSerializer.Serialize(new { type = "attachment", attachment = new { type = "queued_command", prompt = "割り込み" } }),
        ];

        IEnumerable<ReadOnlyMemory<byte>> Utf8() => lines.Select(l => (ReadOnlyMemory<byte>)System.Text.Encoding.UTF8.GetBytes(l));
        var talk = HarnessTranscriptExcerpt.Read(Utf8(), 5);
        Assert.Equal([(HarnessSpeaker.Human, "一つ目"), (HarnessSpeaker.Claude, "返事"), (HarnessSpeaker.Tool, "落ちた"), (HarnessSpeaker.Human, "割り込み")],
            talk.Select(l => (l.Speaker, l.Text)));
        Assert.Equal(5, Assert.Single(talk, l => l.IsTarget).Line);
        Assert.DoesNotContain(HarnessTranscriptExcerpt.Read(Utf8(), 1), l => l.Speaker == HarnessSpeaker.Tool);
    }

    [Fact]
    public void Claude_may_touch_only_the_exchange_folder_without_asking()
        => Assert.Equal("claude 'a を読んで' --allowedTools 'Read(//c/Users/o''x/data/ws/**)' 'Edit(//c/Users/o''x/data/ws/**)'",
            HarnessClaude.CommandLine("a を読んで", @"C:\Users\o'x\data\ws"));

    // ===== 画面の流れ =====

    private sealed class FakeClaude : IHarnessClaude
    {
        public List<(string Directory, string Prompt, string Add)> Started { get; } = [];
        public bool Stopped { get; set; }
        public Task<Guid?> StartAsync(string directory, string prompt, string addDirectory)
        {
            Started.Add((directory, prompt, addDirectory));
            return Task.FromResult<Guid?>(Guid.NewGuid());
        }
        public bool HasStopped(Guid tabId) => Stopped;
        public void Show(Guid tabId) { }
    }

    private (HarnessPaneViewModel Vm, FakeClaude Claude, string Directory) NewPane()
    {
        var ws = Path.Combine(_base, "ws");
        Directory.CreateDirectory(ws);
        var projects = Path.Combine(_base, "projects");
        var transcripts = Path.Combine(projects, ClaudeTranscriptLocator.Slug(ws));
        Directory.CreateDirectory(transcripts);
        File.WriteAllText(Path.Combine(transcripts, "s1.jsonl"), JsonSerializer.Serialize(new
        {
            type = "user", timestamp = DateTimeOffset.UtcNow.ToString("o"), cwd = ws, message = new { content = "直して" },
        }) + "\n");
        var workspace = new FakeWorkspaceService(ws);
        var store = new HarnessReviewStore(Path.Combine(_base, "data"));
        var claude = new FakeClaude();
        return (new HarnessPaneViewModel(new HarnessAnalyzer(workspace, projects), workspace, store) { Claude = claude }, claude,
            store.DirectoryFor(ClaudeTranscriptLocator.Slug(ws), ws));
    }

    private static string RequestIn(string prompt) => prompt[..(prompt.IndexOf(".request.md", StringComparison.Ordinal) + ".request.md".Length)];

    [Fact]
    public void Analysis_starts_waits_and_shows_the_result() => RunOnDispatcher(async () =>
    {
        var (vm, claude, directory) = NewPane();
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.True(vm.ShowIntro);
        vm.Note = "気になる点";

        await vm.AnalyzeCommand.ExecuteAsync(null);
        Assert.True(vm.IsWaiting);
        Assert.False(vm.AnalyzeCommand.CanExecute(null));
        Assert.Equal("", vm.Note);
        var start = Assert.Single(claude.Started);
        Assert.Equal(directory, start.Add);
        var request = RequestIn(start.Prompt);
        Assert.Contains("気になる点", File.ReadAllText(request));

        await vm.PollAsync();
        Assert.True(vm.IsWaiting);

        File.WriteAllText(request.Replace(".request.md", ".json"), TwoFindings);
        await vm.PollAsync();
        Assert.False(vm.IsWaiting);
        Assert.Equal(["不安定なテストが残る", "確認の範囲が狭い"], vm.ReviewRows.Select(r => r.Title));
        Assert.Null(HarnessReviewStore.LoadPending(directory));

        // 見送ると次の行へ移り、「そのほか」から戻せる。
        await vm.DismissCommand.ExecuteAsync(null);
        Assert.Equal("確認の範囲が狭い", Assert.Single(vm.ReviewRows).Title);
        Assert.Equal("確認の範囲が狭い", vm.SelectedReviewRow!.Title);
        vm.ShowOthers = true;
        vm.SelectedReviewRow = vm.ReviewRows.Single(r => r.IsDismissed);
        await vm.RestoreDismissedCommand.ExecuteAsync(null);
        Assert.Equal(HarnessReviewRowKind.Open, vm.SelectedReviewRow!.Kind);

        // 直してもらう：1 件だけの依頼が渡り、頼んだ印が残る。
        await vm.RequestFixCommand.ExecuteAsync(null);
        Assert.Contains("不安定なテストが残る", File.ReadAllText(RequestIn(claude.Started[1].Prompt)));
        Assert.Equal(HarnessReviewRowKind.Requested, vm.SelectedReviewRow!.Kind);
        Assert.Equal(HarnessDecisionKind.Requested, HarnessReviewStore.LoadDecisions(directory)["flaky"].Kind);
        Assert.Equal("作業中", vm.SelectedReviewRow.Meta);

        // 終わったら「直した」へ移り、直した内容と変更が見られる。
        await vm.PollFixesAsync();
        Assert.Equal(HarnessReviewRowKind.Requested, vm.SelectedReviewRow.Kind);
        File.WriteAllText(RequestIn(claude.Started[1].Prompt).Replace(".request.md", ".json"),
            """{ "outcome": "fixed", "summary": "待ち方を直した", "commits": ["abcdef1", "--bad", "abcdef2"] }""");
        await vm.PollFixesAsync();
        Assert.Equal(HarnessReviewRowKind.Fixed, vm.SelectedReviewRow.Kind);
        Assert.Equal("待ち方を直した", vm.SelectedReviewRow.Result!.Summary);
        DiffOpenTarget? shown = null;
        vm.ChangesRequested += (_, target) => shown = target;
        vm.ShowFixChangesCommand.Execute(null);
        var scope = Assert.IsType<DiffOpenTarget.CommitScope>(shown);
        Assert.Equal(("abcdef1^", "abcdef2"), (scope.FromRef, scope.ToRef));

        // 開き直しても「直した」のまま。
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(HarnessReviewRowKind.Fixed, vm.ReviewRows.Single(r => r.DecisionId == "flaky").Kind);

        // 直さなかったものは理由を出して、もう一度決めてもらう。結果なしで終わったら、そう出す。
        vm.SelectedReviewRow = vm.ReviewRows.Single(r => r.DecisionId == "scope");
        await vm.RequestFixCommand.ExecuteAsync(null);
        claude.Stopped = true;
        await vm.PollFixesAsync();
        await vm.PollFixesAsync();
        Assert.Equal("途中で終わった", vm.SelectedReviewRow!.Meta);
        Assert.True(vm.RequestFixCommand.CanExecute(null));
        File.WriteAllText(RequestIn(claude.Started[2].Prompt).Replace(".request.md", ".json"), """{ "outcome": "notFixed", "summary": "見立てが違う" }""");
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(HarnessReviewRowKind.NotFixed, vm.SelectedReviewRow!.Kind);
        Assert.True(vm.SelectedReviewRow.IsOpen);
    });

    [Fact]
    public void Evidence_older_than_the_shown_period_still_names_its_conversation() => RunOnDispatcher(async () =>
    {
        var (vm, _, directory) = NewPane();
        Directory.CreateDirectory(directory);
        var record = Path.Combine(directory, "old.jsonl");
        File.WriteAllLines(record, [
            """{"type":"user","timestamp":"2026-10-01T03:00:00Z","message":{"content":"古い頼みごと"}}""",
            """{"type":"ai-title","aiTitle":"古い会話"}"""]);
        File.WriteAllText(Path.Combine(directory, "20261201-100000.json"), JsonSerializer.Serialize(new
        {
            findings = new[] { new { id = "a", title = "題", evidence = new[] { new { path = record, line = 1, note = "根拠" } } } },
        }));
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.EndsWith("古い会話", Assert.Single(Assert.Single(vm.ReviewRows).Evidence).Conversation);
    });

    [Fact]
    public void Failed_analysis_says_why_and_keeps_the_previous_result() => RunOnDispatcher(async () =>
    {
        var (vm, claude, directory) = NewPane();
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "20261201-100000.json"), TwoFindings);
        await vm.RefreshCommand.ExecuteAsync(null);
        await vm.AnalyzeCommand.ExecuteAsync(null);

        claude.Stopped = true;
        await vm.PollAsync();
        Assert.True(vm.IsWaiting);   // 1 度だけでは決めない
        await vm.PollAsync();
        Assert.False(vm.IsWaiting);
        Assert.Contains("終わりました", vm.ProblemText);
        Assert.Equal(2, vm.ReviewRows.Count);
        Assert.True(vm.AnalyzeCommand.CanExecute(null));

        // 読めない結果は、中身が変わらないまま 2 度読めなかったら知らせる。書き直されれば入る。
        var result = RequestIn(claude.Started[0].Prompt).Replace(".request.md", ".json");
        File.WriteAllText(result, "{ broken");
        await vm.PollAsync();
        await vm.PollAsync();
        Assert.Contains("結果を読めませんでした", vm.ProblemText);
        File.WriteAllText(result, "{ \"findings\": [] }");
        await vm.PollAsync();
        Assert.Equal("", vm.ProblemText);
        Assert.True(vm.NothingToImprove);
    });

    [Fact]
    public void Saved_tab_of_the_old_layout_opens_the_matching_tab() => RunOnDispatcher(() =>
    {
        var (vm, _, _) = NewPane();
        foreach (var (saved, tab) in new[] { (0, HarnessPaneViewModel.TabAnalysis), (1, HarnessPaneViewModel.TabAnalysis), (2, HarnessPaneViewModel.TabConfig), (3, HarnessPaneViewModel.TabAnalysis) })
        {
            vm.Restore(new HarnessPaneSnapshot { SelectedTab = saved });
            Assert.Equal(tab, vm.SelectedTab);
        }
        vm.SelectedTab = HarnessPaneViewModel.TabConfig;
        Assert.Equal(2, vm.Capture().SelectedTab);
        return Task.CompletedTask;
    });

    /// <summary>本体と同じく、await の続きが 1 本の STA スレッドの Dispatcher に戻るところで動かす。</summary>
    private static void RunOnDispatcher(Func<Task> body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try { await body(); }
                catch (Exception ex) { failure = ex; }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "時間内に終わらなかった");
        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
