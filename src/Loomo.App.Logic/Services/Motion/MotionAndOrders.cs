using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using sk0ya.Loomo.Core.Harness;
using sk0ya.Loomo.Core.Motion;
using sk0ya.Loomo.Core.Orders;
using sk0ya.Loomo.Core.Viewers;
using sk0ya.Loomo.Services.ClaudeCode;
using sk0ya.Loomo.Services.Motion;
using sk0ya.Loomo.Services.Orders;
using sk0ya.Loomo.Services.Viewers;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 動きで読む（§44.3）と言いつけ（§44.4）の、部屋の側の受け口。
/// <list type="bullet">
/// <item>Claude のターンが終わったら、見どころ（許された <c>when: "turn"</c> のもの）を裏で回して動きを録る。変わっていたら通知。</item>
/// <item>動きが悪い方へ変わったら（テストが落ちるようになった等）、きっかけが「動き」の言いつけを裏のワークツリーで進める。</item>
/// <item>毎日の時刻の言いつけを、時刻が来たら進める（Loomo が動いている間だけ・1 日の回数と使用量の線の内側で）。</item>
/// </list>
/// 見せるViewerは本体に作らず、<see cref="BuiltInViewers"/> が置くViewer（「動き」「言いつけ」）として生やす——口は
/// <see cref="ViewerApis"/>（<c>loomo.motion.*</c>・<c>loomo.orders.*</c>）。部屋には窓口（<see cref="IRoomViewers"/> など）からだけ触れる。
/// </summary>
internal sealed class MotionAndOrders
{
    /// <summary>時刻・動きのきっかけで走らせない、5 時間の使用量の線（%）。</summary>
    private const double OrderUsageLimitPercent = 80;

    private static readonly JsonSerializerOptions ViewerJson = new(JsonSerializerDefaults.Web);

    private readonly IWorkspaceService _workspace;
    private readonly PaneActivityTracker _paneActivity;
    private readonly ClaudeNoteQueue _claudeNotes;
    private readonly IRoomViewers _viewers;
    private readonly IRoomEditors _editors;
    private readonly IRoomDiff _diff;
    private readonly IRoomWindow _window;
    private readonly Action<string, int, string> _openClaudeTurnDiff;
    private readonly Func<ClaudeProvenanceIndex> _provenance;
    private readonly Dispatcher _dispatcher;
    private DispatcherTimer? _orderTimer;

    /// <param name="provenance">Claude の書き込みの索引（§43。部屋が最初に引いたときに作る）。</param>
    /// <param name="openClaudeTurnDiff">頼みごと（セッション・プロンプトの行）で変わった場所の差分を開く。3 つ目は使用記録の鍵。</param>
    public MotionAndOrders(IWorkspaceService workspace, PaneActivityTracker paneActivity, ClaudeNoteQueue claudeNotes,
        IRoomViewers viewers, IRoomEditors editors, IRoomDiff diff, IRoomWindow window,
        Func<ClaudeProvenanceIndex> provenance, Action<string, int, string> openClaudeTurnDiff, Dispatcher dispatcher)
    {
        _workspace = workspace;
        _paneActivity = paneActivity;
        _claudeNotes = claudeNotes;
        _viewers = viewers;
        _editors = editors;
        _diff = diff;
        _window = window;
        _provenance = provenance;
        _openClaudeTurnDiff = openClaudeTurnDiff;
        _dispatcher = dispatcher;
    }

    public MotionService Motion { get; } = new(new MotionStore());

    public OrderService Orders { get; } = new();

    /// <summary>Viewer に生やす口（<c>loomo.motion.*</c>・<c>loomo.orders.*</c>）。</summary>
    public IReadOnlyList<IViewerApiExtension> ViewerApis => [new MotionViewerApi(this), new OrdersViewerApi(this)];

    public void Start()
    {
        Motion.Recorded += (folder, snapshot) => _ = Task.Run(() => OnMotionRecorded(folder, snapshot));
        Orders.Changed += () => _dispatcher.BeginInvoke(DispatcherPriority.Background,
            () => _viewers.Emit("ordersChanged", null, ViewerApi.Orders));
        if (_workspace.PrimaryFolder is { } folder)
            _ = Task.Run(() => Orders.RecoverInterrupted(folder));
        _orderTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromMinutes(1) };
        _orderTimer.Tick += (_, _) => RunDueOrders();
        _orderTimer.Start();
    }

    // ── 動き ─────────────────────────────────────────────────

    /// <summary>ターンが終わった。頼みごとを引くのも録るのも裏で。</summary>
    public void RecordAfterTurn(Guid tabId)
    {
        if (_workspace.PrimaryFolder is not { } folder)
            return;
        var sessionId = _paneActivity.AgentSessionOf(tabId)?.SessionId;
        _ = Task.Run(() =>
        {
            if (!Motion.ApprovedProbes(folder).Any(probe => probe.EveryTurn))
                return;
            ClaudeWrite? latest = null;
            try { latest = _provenance().LatestRequest(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            var origin = latest is not null && (sessionId is null || latest.SessionId == sessionId)
                ? new MotionOrigin(latest.SessionId, latest.PromptLine, latest.PromptHead, MotionSnapshot.TriggerTurn)
                : new MotionOrigin(sessionId, 0, null, MotionSnapshot.TriggerTurn);
            Motion.RequestTurnRecord(folder, origin);
        });
    }

    /// <summary>録れた（背景）。比べて、変わっていたら知らせ、悪い方へ変わっていたら言いつけを起こす。
    /// 悪い方へ変わったターンのことは、そのセッションの次の頼みごとに添える（§45.6 P3）。</summary>
    private void OnMotionRecorded(string folder, MotionSnapshot snapshot)
    {
        var probes = Motion.Store.LoadProbes(folder, out _);
        var changes = Motion.Store.Compare(folder, snapshot, probes);
        var headline = MotionDiff.Headline(changes);
        var worsened = MotionDiff.Worsened(changes);
        if (worsened && headline is not null && snapshot.Trigger == MotionSnapshot.TriggerTurn && snapshot.SessionId is { } session)
            _claudeNotes.Add(session, new ClaudeNote(ClaudeNote.KindMotionWorsened,
                $"直前のターンのあと、動きが悪い方へ変わりました：{headline}。直すか、理由を確かめてください。", DateTimeOffset.Now));
        _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _viewers.Emit("motionRecorded", new JsonObject { ["id"] = snapshot.Id }, ViewerApi.Motion);
            if (snapshot.OrderResultId is not null || headline is null)
                return;
            if (snapshot.Trigger == MotionSnapshot.TriggerTurn)
                ToastService.Info($"動きが変わりました：{headline}（パレット「動きを開く」）");
            if (worsened)
                RunOrdersOnTrigger(StandingOrder.Motion, MotionNote(headline, changes));
        });
    }

    private static string MotionNote(string headline, IReadOnlyList<MotionChange> changes)
    {
        var failing = changes.SelectMany(change => change.Flips).Where(flip => flip.After == MotionTest.Failed)
            .Select(flip => flip.Name).Take(20).ToArray();
        return "（Loomo より）直前に動きが悪い方へ変わりました：" + headline
               + (failing.Length > 0 ? "\n落ちるようになったテスト：\n- " + string.Join("\n- ", failing) : "");
    }

    /// <summary>パレット「動き：いま録る」。</summary>
    public void RecordNow()
    {
        if (_workspace.PrimaryFolder is not { } folder)
            return;
        if (Motion.ApprovedProbes(folder).Count == 0)
        {
            ToastService.Info("許された見どころがありません（パレット「動き：見どころを編集」「動き：見どころを許す」）");
            return;
        }
        ToastService.Info("見どころを回しています…");
        _ = Task.Run(async () =>
        {
            var snapshot = await Motion.RecordAllAsync(folder, new MotionOrigin(null, 0, null, MotionSnapshot.TriggerManual), CancellationToken.None);
            if (snapshot is null)
                _dispatcher.Invoke(() => ToastService.Info("録れませんでした（回している間に作業ツリーが変わりました）"));
        });
    }

    /// <summary>パレット「動き：見どころを編集」。</summary>
    public void EditProbes()
    {
        if (_workspace.PrimaryFolder is not { } folder)
            return;
        try
        {
            _ = _editors.OpenAtAsync(Motion.Store.EnsureProbesFile(folder), 0, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ToastService.Error($"見どころの定義を開けませんでした: {ex.Message}");
        }
    }

    /// <summary>パレット「動き：見どころを許す」。行をそのまま見せて聞く（Viewerの許しと同じく、行が変わったら聞き直す）。</summary>
    public void ApproveProbes()
    {
        if (_workspace.PrimaryFolder is not { } folder)
            return;
        var probes = Motion.Store.LoadProbes(folder, out var error);
        if (error is not null)
        {
            ToastService.Error($"見どころの定義を読めません: {error}");
            return;
        }
        if (probes.Count == 0)
        {
            ToastService.Info("見どころがまだありません（パレット「動き：見どころを編集」）");
            return;
        }
        var lines = string.Join("\n\n", probes.Select(probe =>
            $"■ {probe.Title}（{(probe.EveryTurn ? "ターンが終わるたび" : "手で")}・{probe.TimeoutSeconds} 秒まで）\n{probe.Command}"));
        var answer = Dialogs.Message(_window.Window,
            $"次のコマンドを、このワークスペースで裏で回して動きを録ります（見えるターミナルには打ちません）。\n\n{lines}\n\n許しますか？",
            "動き：見どころを許す", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
            return;
        Motion.Store.Approve(folder, probes);
        _viewers.Emit("motionRecorded", null, ViewerApi.Motion);
        ToastService.Info("見どころを許しました。次のターンの終わりから録ります");
    }

    // ── 言いつけ ─────────────────────────────────────────────

    /// <summary>毎分：時刻の来た言いつけを進める。</summary>
    private void RunDueOrders()
    {
        if (_workspace.PrimaryFolder is not { } folder || Orders.Running is not null)
            return;
        var now = DateTime.Now;
        _ = Task.Run(() =>
        {
            foreach (var order in Orders.Orders(folder).Where(o => o.Trigger == StandingOrder.Daily))
            {
                if (order.IsDue(now, Orders.Runs(folder, order.Id, now).Last))
                {
                    _dispatcher.BeginInvoke(() => StartOrder(folder, order.Id, null, automatic: true));
                    return;
                }
            }
        });
    }

    private void RunOrdersOnTrigger(string trigger, string note)
    {
        if (_workspace.PrimaryFolder is not { } folder || Orders.Running is not null)
            return;
        if (Orders.Orders(folder).FirstOrDefault(o => o.Trigger == trigger) is { } order)
            StartOrder(folder, order.Id, note, automatic: true);
    }

    /// <summary>言いつけを裏で進める。自動のきっかけは、1 日の回数と使用量の線の内側でだけ。始められなければ理由を返す。</summary>
    private string? StartOrder(string folder, string orderId, string? note, bool automatic)
    {
        if (Orders.Running is { } running)
            return $"「{running}」を進めている最中です（同時に 1 本だけ）";
        if (automatic)
        {
            var order = Orders.Orders(folder).FirstOrDefault(o => o.Id == orderId);
            if (order is null || Orders.Runs(folder, orderId, DateTime.Now).Today >= order.MaxRunsPerDay)
                return "今日の回数の上限に達しています";
            var usage = new ClaudeUsageSource(new ClaudeUsageClient(), ClaudeUsageSource.DefaultStatePath()).LoadCached();
            if (usage.Usage?.FiveHour?.Percent is { } percent && percent >= OrderUsageLimitPercent)
            {
                ToastService.Info($"言いつけ「{orderId}」は見送りました（5 時間の使用量が {percent:0}%）");
                return "使用量の線を越えています";
            }
        }
        ToastService.Info($"言いつけ「{orderId}」を裏のワークツリーで進めます");
        _ = Task.Run(async () =>
        {
            OrderResult result;
            try
            {
                result = await Orders.RunAsync(folder, orderId, note, RecordOrderMotionAsync, CancellationToken.None);
            }
            catch (OrderException ex)
            {
                _dispatcher.Invoke(() => ToastService.Error(ex.Message));
                return;
            }
            _dispatcher.Invoke(() =>
            {
                var text = result.Status switch
                {
                    OrderResult.Done => $"言いつけ「{orderId}」が仕上がりました（{result.Files} ファイル）。言いつけのViewerの盆から採るか捨てます",
                    OrderResult.Empty => $"言いつけ「{orderId}」は変更なしで終わりました",
                    _ => $"言いつけ「{orderId}」は失敗しました：{Head(result.Summary)}",
                };
                if (result.Status == OrderResult.Failed) ToastService.Warning(text); else ToastService.Info(text);
                if (!_window.IsActive && result.Status == OrderResult.Done)
                    _window.FlashUntilForeground();
            });
        });
        return null;

        async Task<string?> RecordOrderMotionAsync(string worktree, string resultId, CancellationToken cancel)
        {
            var probes = Motion.ApprovedProbes(folder);
            if (probes.Count == 0)
                return null;
            var snapshot = await Motion.RecordAllAsync(folder,
                new MotionOrigin(null, 0, $"言いつけ「{orderId}」の仕上がり", MotionSnapshot.TriggerOrder), cancel, worktree, resultId);
            if (snapshot is null)
                return null;
            var changes = MotionDiff.Compare(Motion.Store.Latest(folder), snapshot, probes,
                (owner, name) => Motion.Store.ImagePrint(folder, owner, name));
            return MotionDiff.Headline(changes) ?? "動きは同じ";
        }

        static string Head(string text) => text.Split('\n')[0] is { Length: > 120 } line ? line[..120] + "…" : text.Split('\n')[0];
    }

    // ── Viewerの口 ───────────────────────────────────────────────

    private static JsonNode? ToNode<T>(T value) => JsonSerializer.SerializeToNode(value, ViewerJson);

    private static string Text(JsonObject? args, string name)
        => args?[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";

    /// <summary><c>loomo.motion.*</c>（§44.3）。読むのは裏、Diff を開くのは UI。</summary>
    private sealed class MotionViewerApi(MotionAndOrders owner) : IViewerApiExtension
    {
        public string Api => ViewerApi.Motion;

        private string Folder => owner._workspace.PrimaryFolder
            ?? throw new ViewerApiException("No workspace folder is open.");

        public async Task<JsonNode?> CallAsync(string method, JsonObject? args, CancellationToken cancel)
        {
            var folder = Folder;
            var store = owner.Motion.Store;
            switch (method)
            {
                case "state":
                {
                    var probes = store.LoadProbes(folder, out var error);
                    return new JsonObject
                    {
                        ["probes"] = new JsonArray(probes.Select(p => (JsonNode)new JsonObject
                        {
                            ["id"] = p.Id, ["title"] = p.Title, ["kind"] = p.Kind.ToString().ToLowerInvariant(), ["everyTurn"] = p.EveryTurn,
                        }).ToArray()),
                        ["approved"] = probes.Count > 0 && store.IsApproved(folder, probes),
                        ["error"] = error,
                        ["recording"] = owner.Motion.IsRecording,
                    };
                }
                case "snapshots":
                {
                    var probes = store.LoadProbes(folder, out _);
                    var all = store.List(folder, MotionStore.KeepSnapshots);
                    var prints = new Dictionary<(string, string), string?>();
                    var rows = new JsonArray();
                    for (var i = 0; i < Math.Min(all.Count, 60); i++)
                    {
                        var snapshot = all[i];
                        var before = all.Skip(i + 1).FirstOrDefault(other => other.OrderResultId is null);
                        var changes = MotionDiff.Compare(before, snapshot, probes, (probe, name) =>
                        {
                            if (!prints.TryGetValue((probe.Id, name), out var print))
                                prints[(probe.Id, name)] = print = store.ImagePrint(folder, probe, name);
                            return print;
                        });
                        rows.Add(new JsonObject
                        {
                            ["id"] = snapshot.Id, ["at"] = snapshot.At.ToString("o"), ["promptHead"] = snapshot.PromptHead,
                            ["trigger"] = snapshot.Trigger, ["hasBefore"] = before is not null,
                            ["changed"] = changes.Any(c => c.Changed), ["headline"] = MotionDiff.Headline(changes),
                        });
                    }
                    return rows;
                }
                case "get":
                {
                    if (store.Find(folder, Text(args, "id")) is not { } snapshot)
                        return null;
                    var before = store.Previous(folder, snapshot);
                    var changes = store.Compare(folder, snapshot, store.LoadProbes(folder, out _));
                    return new JsonObject
                    {
                        ["snapshot"] = ToNode(snapshot), ["before"] = ToNode(before), ["changes"] = ToNode(changes),
                    };
                }
                case "image":
                {
                    if (store.ImagePath(folder, Text(args, "id"), Text(args, "file")) is not { } path)
                        return null;
                    var bytes = await File.ReadAllBytesAsync(path, cancel);
                    if (bytes.Length > 12 * 1024 * 1024)
                        throw new ViewerApiException("The picture is too large.");
                    return "data:image/png;base64," + Convert.ToBase64String(bytes);
                }
                case "record":
                {
                    if (owner.Motion.ApprovedProbes(folder).Count == 0)
                        throw new ViewerApiException("見どころがまだ許されていません（パレット「動き：見どころを許す」）");
                    var snapshot = await owner.Motion.RecordAllAsync(folder,
                        new MotionOrigin(null, 0, null, MotionSnapshot.TriggerManual), cancel);
                    return snapshot?.Id;
                }
                case "openRequest":
                {
                    if (store.Find(folder, Text(args, "id")) is not { SessionId: { Length: > 0 } session } snapshot || snapshot.PromptLine <= 0)
                        throw new ViewerApiException("この動きには頼みごとが結ばれていません");
                    await owner._dispatcher.InvokeAsync(() => owner._openClaudeTurnDiff(session, snapshot.PromptLine, "motion.diff"));
                    return true;
                }
                default:
                    throw new ViewerApiException($"Unknown method: motion.{method}");
            }
        }
    }

    /// <summary><c>loomo.orders.*</c>（§44.4）。採る・捨てるは git を回すので裏。差分を開くのは UI。</summary>
    private sealed class OrdersViewerApi(MotionAndOrders owner) : IViewerApiExtension
    {
        public string Api => ViewerApi.Orders;

        public async Task<JsonNode?> CallAsync(string method, JsonObject? args, CancellationToken cancel)
        {
            var folder = owner._workspace.PrimaryFolder ?? throw new ViewerApiException("No workspace folder is open.");
            var orders = owner.Orders;
            try
            {
                switch (method)
                {
                    case "state":
                        return new JsonObject
                        {
                            ["running"] = orders.Running,
                            ["results"] = new JsonArray(orders.Results(folder).Select(r => (JsonNode)new JsonObject
                            {
                                ["id"] = r.Id, ["orderId"] = r.OrderId, ["at"] = r.At.ToString("o"), ["status"] = r.Status,
                                ["files"] = r.Files, ["motion"] = r.Motion, ["summary"] = r.Summary,
                            }).ToArray()),
                            ["orders"] = new JsonArray(orders.Orders(folder).Select(o => (JsonNode)new JsonObject
                            {
                                ["id"] = o.Id, ["prompt"] = o.Prompt, ["trigger"] = o.Trigger, ["at"] = o.At,
                            }).ToArray()),
                        };
                    case "save":
                    {
                        var id = Text(args, "id");
                        var existing = orders.Orders(folder).FirstOrDefault(o => o.Id == id);
                        var trigger = Text(args, "trigger");
                        orders.Save(folder, new StandingOrder(id, Text(args, "prompt"), trigger,
                            trigger == StandingOrder.Daily ? Text(args, "at") : null,
                            existing?.Tools ?? StandingOrder.DefaultTools,
                            existing?.MaxRunsPerDay ?? StandingOrder.DefaultMaxRunsPerDay,
                            existing?.TimeoutMinutes ?? StandingOrder.DefaultTimeoutMinutes));
                        return true;
                    }
                    case "remove":
                        orders.Remove(folder, Text(args, "id"));
                        return true;
                    case "run":
                    {
                        var problem = await owner._dispatcher.InvokeAsync(() => owner.StartOrder(folder, Text(args, "id"), null, automatic: false));
                        if (problem is not null)
                            throw new ViewerApiException(problem);
                        return true;
                    }
                    case "take":
                    {
                        var taken = await orders.TakeAsync(folder, Text(args, "id"), cancel);
                        _ = owner._dispatcher.BeginInvoke(() =>
                            ToastService.Info($"言いつけ「{taken.OrderId}」の {taken.Files} ファイルを作業ツリーへ当てました（コミットはしていません）"));
                        return true;
                    }
                    case "discard":
                        await orders.DiscardAsync(folder, Text(args, "id"));
                        return true;
                    case "openDiff":
                    {
                        if (orders.Results(folder).FirstOrDefault(r => r.Id == Text(args, "id")) is not { Commit: { } commit, BaseCommit: { } baseCommit } result)
                            throw new ViewerApiException("差分を開ける仕上がりではありません");
                        await owner._dispatcher.InvokeAsync(() => owner._diff.Show(
                            new DiffOpenTarget.CommitRange(baseCommit, commit, $"言いつけ「{result.OrderId}」の仕上がり")));
                        return true;
                    }
                    default:
                        throw new ViewerApiException($"Unknown method: orders.{method}");
                }
            }
            catch (OrderException ex)
            {
                throw new ViewerApiException(ex.Message);
            }
        }
    }
}
