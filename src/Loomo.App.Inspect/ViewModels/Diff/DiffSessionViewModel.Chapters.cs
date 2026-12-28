using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Editor.Core.Syntax;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Diff;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>一覧に並べる 1 章（§15.4.4）。</summary>
public sealed partial class DiffChapterRow(string title, string note) : ObservableObject
{
    public string Title { get; } = title;
    public string Note { get; } = note;

    [ObservableProperty] private string _stats = "";

    /// <summary>指している変更がいまの差分に見つからない場所の数の知らせ。無ければ空。</summary>
    [ObservableProperty] private string _missingLabel = "";

    /// <summary>読んだ（この章からほかの章へ移った）。読んだあとに中身が変わったら外れる。</summary>
    [ObservableProperty] private bool _isRead;

    /// <summary>読んだときの中身。</summary>
    internal string? ReadContent { get; set; }

    /// <summary>読み上げ（UIA の名前）に使われる。型名を読ませない。</summary>
    public override string ToString() => Title;
}

/// <summary>
/// DiffSessionViewModel の「説明の順で読む」パート（§15.4.4）。Claude Code が <c>show_diff</c> に章（見出し・ひとこと・指す場所）を
/// 渡したとき、ファイル一覧の代わりに章を並べ、選んだ章の変更だけを 1 本の本文にして出す。どの章にも入らない変更は Claude に返して
/// 入れ直させ、それでも残ったときだけ最後の「どの章にも無い変更」に出す（黙って隠さない）。「ファイル順」でいつでもふつうの一覧へ戻れる。
/// 本文は通し（§24.50）の一種なので、章を見ている間は <see cref="IsContinuous"/> を立て、抜けるときに元の表示形式へ戻す。
/// </summary>
public sealed partial class DiffSessionViewModel
{
    internal const string UnexplainedTitle = "どの章にも無い変更";

    private IReadOnlyList<DiffChapter> _chapterPlan = [];
    private string _chapterRoot = "";

    /// <summary>章を渡された範囲の一覧が届いたか（届く前に組むと、前の差分のファイルに章を当ててしまう）。</summary>
    private bool _chapterFilesReady;

    /// <summary>開いたときの変更の行と、それを指す場所。ファイル（絶対パス）ごと。あとの書き込みにはこれを中身で引き継ぐ。</summary>
    private Dictionary<string, (IReadOnlyList<string> Keys, IReadOnlyList<int[]> Places)>? _chapterBaseline;

    private IReadOnlyList<UnifiedContent> _chapterContents = [];

    /// <summary>食い違いを返す先（1 度だけ呼ぶ）。</summary>
    private Action<DiffChapterGaps>? _chaptersApplied;

    /// <summary>章を見る前の表示形式。</summary>
    private (bool Side, bool Continuous, bool Full) _layoutBeforeChapters;

    /// <summary>コミットを選んで範囲が狭まったので、章をいったん引っ込めている。</summary>
    private bool _chaptersSuspended;

    public ObservableCollection<DiffChapterRow> Chapters { get; } = new();

    /// <summary>章があるか（範囲の全体を見ているときだけ。コミットを選ぶと行番号の元が変わる）。</summary>
    public bool HasChapters => _chapterPlan.Count > 0 && IsWholeScopeShown;

    /// <summary>章の順で読んでいるか（切るとファイル順）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFileOrder))]
    private bool _isChapterView;

    /// <summary>「ファイル順」の選び口（true だけを受ける——RadioButton は旧選択へ false を書く）。</summary>
    public bool IsFileOrder
    {
        get => !IsChapterView;
        set { if (value) IsChapterView = false; }
    }

    public bool IsChapterOrder
    {
        get => IsChapterView;
        set { if (value && HasChapters) IsChapterView = true; }
    }

    [ObservableProperty] private DiffChapterRow? _selectedChapter;

    /// <summary>左右／統合…の選び口を出すか（章は通しの形で固定なので出さない）。</summary>
    public bool CanChooseLayout => CanChooseTextLayout && !IsChapterView;

    private void SetChapters(IReadOnlyList<DiffChapter> chapters, string root, Action<DiffChapterGaps>? applied)
    {
        ClearChapters();
        if (chapters.Count == 0) return;
        _chapterPlan = chapters;
        _chapterRoot = root;
        _chaptersApplied = applied;
        OnPropertyChanged(nameof(HasChapters));
        IsChapterView = true;
    }

    private void ClearChapters()
    {
        if (_chapterPlan.Count == 0) return;
        _chapterPlan = [];
        _chapterFilesReady = false;
        _chapterBaseline = null;
        _chaptersApplied = null;
        _chapterContents = [];
        _chaptersSuspended = false;
        IsChapterView = false;
        SelectedChapter = null;
        Chapters.Clear();
        OnPropertyChanged(nameof(HasChapters));
    }

    partial void OnIsWholeScopeShownChanged(bool value)
    {
        OnPropertyChanged(nameof(HasChapters));
        if (_chapterPlan.Count == 0) return;
        if (!value && IsChapterView)
        {
            _chaptersSuspended = true;
            IsChapterView = false;
        }
        else if (value && _chaptersSuspended)
        {
            _chaptersSuspended = false;
            _chapterFilesReady = false;   // 全体の一覧が読み直されるまで、狭めた範囲のファイルに当てない
            IsChapterView = true;
        }
    }

    partial void OnIsChapterViewChanged(bool value)
    {
        OnPropertyChanged(nameof(IsChapterOrder));
        OnPropertyChanged(nameof(CanChooseLayout));
        if (value)
        {
            _layoutBeforeChapters = (IsSideBySide, IsContinuous, IsFullFileUnified);
            ChangeFilter = "";   // 絞ったままだと、隠れた変更がどの章にも出ない
        }
        var (side, continuous, full) = value ? (false, true, false) : _layoutBeforeChapters;
        _switchingLayout = true;
        try
        {
            IsSideBySide = side;
            IsContinuous = continuous;
            IsFullFileUnified = full;
        }
        finally
        {
            _switchingLayout = false;
        }
        OnLayoutChanged();
        OnPropertyChanged(nameof(FileListHeader));
    }

    partial void OnSelectedChapterChanged(DiffChapterRow? oldValue, DiffChapterRow? newValue)
    {
        if (!IsChapterView || newValue is null) return;
        MarkRead(oldValue);   // 一覧・矢印・∧∨・Alt+V のどれで移っても、見ていた章に印を付ける
        ResetChangeCursor();
        ShowSelectedChapter(chosen: true);
        AutoJumpRequested?.Invoke();
    }

    private void MarkRead(DiffChapterRow? chapter)
    {
        var index = chapter is null ? -1 : Chapters.IndexOf(chapter);
        if (index < 0 || index >= _chapterContents.Count) return;
        chapter!.ReadContent = ContentKey(_chapterContents[index]);
        chapter.IsRead = true;
    }

    /// <summary>次の章へ（Alt+V）。最後の章では移る先が無いので、その章に読んだ印を付けて残りを言う。</summary>
    private void NextChapter()
    {
        if (SelectedChapter is not { } chapter) return;
        var index = Chapters.IndexOf(chapter);
        if (index + 1 < Chapters.Count)
        {
            SelectedChapter = Chapters[index + 1];
            return;
        }
        MarkRead(chapter);
        var unread = Chapters.Count(c => !c.IsRead);
        SetStatus(unread == 0 ? "すべての章を読みました。" : $"最後の章です。まだ読んでいない章が {unread} つあります。", isError: false);
    }

    /// <summary>∧∨ で章の端を越えた：隣の章へ。</summary>
    private void MoveToAdjacentChapter(bool forward)
    {
        var index = SelectedChapter is { } chapter ? Chapters.IndexOf(chapter) + (forward ? 1 : -1) : -1;
        if (index < 0 || index >= Chapters.Count) return;
        _pendingJumpToLast = !forward;
        SelectedChapter = Chapters[index];
    }

    /// <summary>いまの一覧から章を組み直して出す（<see cref="LoadDiffAsync"/> から）。</summary>
    private async Task LoadChaptersAsync(int version)
    {
        if (!_chapterFilesReady) return;
        var built = await BuildChaptersAsync(Files.ToList());
        if (version != _diffLoadVersion || !IsChapterView) return;
        MarkdownRenderHtml = null;
        LineEndingNotice = "";
        _chapterBaseline ??= built.Baseline;
        _chapterContents = built.Chapters.Select(c => c.Content).ToList();

        // 増えたり減ったりするのは最後の「どの章にも無い変更」だけ。ほかの行は残す（選択と読んだ印を失わない）。
        while (Chapters.Count > built.Chapters.Count)
            Chapters.RemoveAt(Chapters.Count - 1);
        for (var i = Chapters.Count; i < built.Chapters.Count; i++)
            Chapters.Add(i < _chapterPlan.Count
                ? new DiffChapterRow(_chapterPlan[i].Title, _chapterPlan[i].Note)
                : new DiffChapterRow(UnexplainedTitle, ""));
        for (var i = 0; i < built.Chapters.Count; i++)
        {
            var (content, missing) = built.Chapters[i];
            var added = content.Rows.Count(r => r.Kind == nameof(DiffLineKind.Added));
            var removed = content.Rows.Count(r => r.Kind == nameof(DiffLineKind.Removed));
            Chapters[i].Stats = added + removed > 0 ? $"+{added} −{removed}" : content.Rows.Any(r => r.Owner is not null) ? "" : "なし";
            Chapters[i].MissingLabel = missing > 0 ? $"見つからない場所 {missing}" : "";
            Chapters[i].IsRead = Chapters[i].ReadContent is { } read && read == ContentKey(content);
        }
        if (built.Gaps is { } gaps)
        {
            _chaptersApplied?.Invoke(gaps);
            _chaptersApplied = null;
        }
        if (Chapters.Count == 0) return;
        if (SelectedChapter is null || !Chapters.Contains(SelectedChapter))
            SelectedChapter = built.Gaps is null ? Chapters[^1] : Chapters[0];   // 選ぶと本文も出る。見ていた最後の行が消えたら、その手前へ
        else
            ShowSelectedChapter();
    }

    /// <summary>選んでいる章の本文を出す。ファイルの選択も章の最初のファイルへ合わせる（「エディタで開く」・窓の名前・ファイル順へ戻った先）。</summary>
    /// <param name="chosen">章を選んだときは必ず最初のファイルへ。組み直しただけなら、いまのファイルが章にある限り動かさない。</param>
    private void ShowSelectedChapter(bool chosen = false)
    {
        var index = SelectedChapter is { } chapter ? Chapters.IndexOf(chapter) : -1;
        if (index < 0 || index >= _chapterContents.Count) return;
        var content = _chapterContents[index];
        UnifiedSyntax = content.Syntax;
        UnifiedInline = content.Inline;
        UnifiedMoves = content.Moves;
        ReplaceIfChanged(DiffRows, content.Rows);
        if (content.Rows.FirstOrDefault(r => r.Owner is not null)?.Owner is { } first && Files.Contains(first)
            && (chosen || !content.Rows.Any(r => ReferenceEquals(r.Owner, SelectedFile))))
            SelectedFile = first;
    }

    private static string ContentKey(UnifiedContent content)
        => string.Join('\n', content.Rows.Where(r => r.Kind is not nameof(DiffLineKind.Gap)).Select(r => r.Text));

    private sealed record ChapterBuild(
        IReadOnlyList<(UnifiedContent Content, int Missing)> Chapters,
        Dictionary<string, (IReadOnlyList<string> Keys, IReadOnlyList<int[]> Places)> Baseline,
        DiffChapterGaps? Gaps);   // 開いたときだけ

    private async Task<ChapterBuild> BuildChaptersAsync(IReadOnlyList<DiffFileItem> files)
    {
        // 場所は全章を通した番号で扱う。
        var plan = _chapterPlan;
        var root = _chapterRoot;
        var places = plan.SelectMany((chapter, index) => chapter.Places.Select(place => (Chapter: index, Place: place))).ToList();
        var placesOf = files.ToDictionary(file => file,
            file => Enumerable.Range(0, places.Count).Where(i => PointsTo(places[i].Place, file, root)).ToList());

        // 上限（通しと同じ）を超えるなら、章が指すファイルを先に組む。
        var contents = new Dictionary<DiffFileItem, UnifiedContent>();
        var plain = new Dictionary<DiffFileItem, string>();
        var rowCount = 0;
        foreach (var file in files.OrderBy(file => placesOf[file].Count == 0))
        {
            if (contents.Count >= ContinuousMaxFiles || rowCount >= ContinuousMaxRows) break;
            contents[file] = await BuildUnifiedContentAsync(file, context: 3);
            if (_chapterBaseline is null)
                plain[file] = await GetPatchTextAsync(file, 3);   // 章の行番号は、空白を無視しない差分で当てる
            rowCount += contents[file].Rows.Count + 1;
        }
        var known = _chapterBaseline;
        return await Task.Run(() => Assemble(plan, places, placesOf, files, contents, plain, known, root));
    }

    private static ChapterBuild Assemble(
        IReadOnlyList<DiffChapter> plan, IReadOnlyList<(int Chapter, DiffChapterPlace Place)> places,
        IReadOnlyDictionary<DiffFileItem, List<int>> placesOf, IReadOnlyList<DiffFileItem> files,
        IReadOnlyDictionary<DiffFileItem, UnifiedContent> contents, IReadOnlyDictionary<DiffFileItem, string> plain,
        Dictionary<string, (IReadOnlyList<string> Keys, IReadOnlyList<int[]> Places)>? known, string root)
    {
        var baseline = known ?? new(StringComparer.OrdinalIgnoreCase);
        var uncovered = new List<DiffChapterPlace>();
        var notFound = new List<DiffChapterPlace>();
        if (known is null)
            foreach (var (file, patch) in plain)
            {
                var candidates = placesOf[file];
                var changed = DiffChapterRows.ChangedRows(PatchRows(patch));
                var assigned = DiffChapterRows.Assign(changed, candidates.Select(i => places[i].Place).ToList());
                baseline[file.FullPath] = (changed.Select(c => c.Key).ToList(),
                    assigned.Select(hit => hit.Select(i => candidates[i]).ToArray()).ToList());
                if (changed.Count > 0 || candidates.Count == 0)
                    uncovered.AddRange(DiffChapterRows.Uncovered(RelativePath(root, file), changed, assigned));
            }

        // いまの行 → 指す場所。変更の行が無いファイル（バイナリ・名前だけ・空白だけ）は、挙げた場所に丸ごと入れる。
        var rowsOf = new Dictionary<DiffFileItem, List<(int Row, int[] Places)>>();
        foreach (var (file, content) in contents)
        {
            var changed = DiffChapterRows.ChangedRows(content.Rows);
            var keys = changed.Select(c => c.Key).ToList();
            var carried = baseline.TryGetValue(file.FullPath, out var before)
                ? DiffChapterRows.Carry(before.Keys, before.Places, keys)
                : keys.Select(_ => Array.Empty<int>()).ToList();
            rowsOf[file] = changed.Select((c, i) => (c.Row, carried[i])).ToList();
        }

        var chapters = new List<(UnifiedContent, int)>();
        for (var index = 0; index < plan.Count; index++)
        {
            var body = new ChapterBody();
            var missing = new List<DiffChapterPlace>();
            var emitted = new HashSet<(DiffFileItem, int)>();
            for (var p = 0; p < places.Count; p++)
            {
                if (places[p].Chapter != index) continue;
                var found = false;
                foreach (var file in files.Where(f => placesOf[f].Contains(p)))
                {
                    if (!contents.TryGetValue(file, out var content)) { found = true; continue; }   // 上限で組まなかった（最後の章で言う）
                    if (rowsOf[file].Count == 0)
                    {
                        found = true;
                        if (emitted.Add((file, -1))) body.AddWhole(file, content);
                        continue;
                    }
                    var mine = rowsOf[file].Where(r => r.Places.Contains(p)).Select(r => r.Row).ToList();
                    found |= mine.Count > 0;
                    body.Add(file, content, mine.Where(row => emitted.Add((file, row))).ToHashSet());
                }
                if (!found) missing.Add(places[p].Place);
            }
            notFound.AddRange(missing);
            chapters.Add((body.Build(missing.Select(place =>
                $"見つからない変更：{place}（説明のあとに変わったか、行がずれています）").ToList(),
                "（この章の指す変更は、いまの差分にありません）"), missing.Count));
        }

        var rest = new ChapterBody();
        foreach (var file in files)
        {
            if (!contents.TryGetValue(file, out var content)) continue;
            if (rowsOf[file].Count == 0)
            {
                if (placesOf[file].Count == 0) rest.AddWhole(file, content);
                continue;
            }
            rest.Add(file, content, rowsOf[file].Where(r => r.Places.Length == 0).Select(r => r.Row).ToHashSet());
        }
        var omitted = files.Count - contents.Count;
        if (!rest.IsEmpty || omitted > 0)
            chapters.Add((rest.Build(
                omitted > 0 ? [$"多すぎるので {omitted} ファイルはここに出していません（「ファイル順」から 1 つずつ開いてください）"] : [], ""), 0));
        uncovered.AddRange(files.Where(f => !contents.ContainsKey(f) && placesOf[f].Count == 0)
            .Select(f => new DiffChapterPlace(RelativePath(root, f), 0, 0)));
        return new ChapterBuild(chapters, baseline, known is null ? new DiffChapterGaps(uncovered, notFound) : null);
    }

    private static string RelativePath(string root, DiffFileItem file)
        => Path.GetRelativePath(root, file.FullPath).Replace('\\', '/');

    private static List<DiffRowVm> PatchRows(string patch)
        => patch.Replace("\r\n", "\n").Split('\n').Skip(HiddenPatchRows(patch, 3))
            .Select(raw => new DiffRowVm(SideBySideDiff.ClassifyPatchLine(raw).ToString(), raw) { Prefixed = true }).ToList();

    /// <summary>章の場所がこのファイルを指すか。絶対パスか、リポジトリの根からの相対パス。名前を変えたものは元の名前でも当てる。</summary>
    private static bool PointsTo(DiffChapterPlace place, DiffFileItem file, string root)
    {
        try
        {
            return IsSessionFile(file,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { NormalizeSessionPath(Path.Combine(root, place.Path)) }, root);
        }
        catch (ArgumentException) { return false; }
    }

    /// <summary>1 章の本文を組む。行・構文・行内差分は 1 対 1 のまま運ぶ。</summary>
    private sealed class ChapterBody
    {
        private readonly List<(DiffFileItem File, List<(DiffRowVm Row, SyntaxToken[]? Syntax, IReadOnlyList<TextSpan>? Inline)> Rows)> _parts = [];

        public bool IsEmpty => _parts.Count == 0;

        public void AddWhole(DiffFileItem file, UnifiedContent content)
            => Part(file).AddRange(content.Rows.Select((row, i) => (row, At(content.Syntax, i), At(content.Inline, i))));

        public void Add(DiffFileItem file, UnifiedContent content, IReadOnlySet<int> selected)
        {
            if (selected.Count == 0) return;
            Part(file).AddRange(DiffChapterRows.Cut(content.Rows, selected).Select(slice =>
                (slice.Row, At(content.Syntax, slice.Source), At(content.Inline, slice.Source))));
        }

        /// <summary>続けて同じファイルを指していれば、見出しは 1 つ。</summary>
        private List<(DiffRowVm, SyntaxToken[]?, IReadOnlyList<TextSpan>?)> Part(DiffFileItem file)
        {
            if (_parts.Count == 0 || !ReferenceEquals(_parts[^1].File, file)) _parts.Add((file, []));
            return _parts[^1].Rows;
        }

        private static T? At<T>(IReadOnlyList<T?> list, int index) where T : class
            => index >= 0 && index < list.Count ? list[index] : null;

        public UnifiedContent Build(IReadOnlyList<string> notices, string emptyMessage)
        {
            var rows = notices.Select(text => new DiffRowVm("Header", text)).ToList();
            if (_parts.Count == 0 && notices.Count == 0) rows.Add(new DiffRowVm("Header", emptyMessage));
            var syntax = rows.Select(_ => (SyntaxToken[]?)null).ToList();
            var inline = rows.Select(_ => (IReadOnlyList<TextSpan>?)null).ToList();
            foreach (var (file, part) in _parts)
            {
                rows.Add(ContinuousFileHeader(file,
                    part.Count(r => r.Row.Kind == nameof(DiffLineKind.Added)), part.Count(r => r.Row.Kind == nameof(DiffLineKind.Removed))));
                syntax.Add(null);
                inline.Add(null);
                foreach (var (row, tokens, spans) in part)
                {
                    rows.Add(row with { Owner = file });
                    syntax.Add(tokens);
                    inline.Add(spans);
                }
            }
            return new UnifiedContent(rows, syntax, inline).WithMoves();
        }
    }
}
