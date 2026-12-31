using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// <see cref="Views.CodeOutlineView"/>（LSP コード構造アウトライン＋②呼び出し解析のネイティブ WPF 表示）の
/// ビューモデル。<see cref="Views.ShellWindow"/> が LSP から組んだ内部モデル（<see cref="OutlineNode"/> ツリー・
/// <see cref="CallPanels"/>・案内）を受け取り、バインド可能な表示ツリーへ写す。構造（アウトライン）は編集でしか
/// 変わらないので <see cref="ShowOutline"/> で作り直し、キャレット追従（②の差し替え・current 付替え）は
/// <see cref="SetCurrent"/>・<see cref="SetPanels"/> で<b>ツリーを作り直さず</b>行う（折りたたみ状態を保つ）。
/// </summary>
public sealed partial class CodeOutlineViewModel : ObservableObject
{
    /// <summary>案内（未接続／未導入）を表示中か。false ならアウトライン＋②パネルを表示。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOutline))]
    private bool _isNotice;

    /// <summary><see cref="IsNotice"/> の反転（アウトライン領域の表示条件・XAML から使う）。</summary>
    public bool IsOutline => !IsNotice;

    // ---- アウトライン ----
    public RowCollection<CodeOutlineItem> Roots { get; } = new();

    /// <summary>アウトラインが空（シンボル無し）か。プレースホルダ表示に使う。</summary>
    [ObservableProperty] private bool _isOutlineEmpty;

    // current ハイライトの付替え用に全ノードを平坦保持する（ツリーを辿らず flip できる）。
    private readonly List<CodeOutlineItem> _allItems = new();

    // ---- ②呼び出し解析 ----
    /// <summary>②の見出し（「◯◯ の呼び出し関係」）。対象シンボル未解決なら null。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCallTitle))]
    private string? _callTitle;
    /// <summary><see cref="CallTitle"/> が非空か（見出し／区切り線の表示条件）。</summary>
    public bool HasCallTitle => !string.IsNullOrEmpty(CallTitle);

    public RowCollection<CodeCallSection> Sections { get; } = new();

    // ---- 案内（未接続／未導入） ----
    private LspNoticeModel.Notice? _notice;

    private static readonly string[] NoticeProperties =
        [nameof(NoticeHeading), nameof(HasNoticeHeading), nameof(NoticeMessage), nameof(ServerLine), nameof(HasServerLine),
            nameof(CommandText), nameof(HasCommandText), nameof(ShowInstall), nameof(ShowDocs), nameof(ShowSettings)];

    /// <summary>案内の見出し。無い案内（対応するサポートが無いファイル）では出さない。</summary>
    public string? NoticeHeading => _notice?.Heading;
    public bool HasNoticeHeading => !string.IsNullOrEmpty(NoticeHeading);
    public string NoticeMessage => _notice?.Message ?? "";
    public string? ServerLine => _notice?.ServerName is { } name ? $"対応サーバー: {name}" : null;
    public bool HasServerLine => ServerLine is not null;
    public string? CommandText => _notice?.InstallCommand;
    public bool HasCommandText => !string.IsNullOrEmpty(CommandText);
    public bool ShowInstall => _notice?.ShowInstall == true;
    public bool ShowDocs => _notice?.ShowDocs == true;
    public bool ShowSettings => _notice?.ShowSettings == true;
    /// <summary>「導入手順」ボタンで開く URL。</summary>
    public string? NoticeDocsUrl => _notice?.DocsUrl;

    /// <summary>アウトライン＋②パネルを（作り直して）表示する。構造が変わったとき（初回・編集後）に呼ぶ。</summary>
    internal void ShowOutline(IReadOnlyList<OutlineNode> roots, int currentLine1, CallPanels panels)
    {
        IsNotice = false;

        _allItems.Clear();
        Roots.ReplaceAll(roots.Select(BuildItem).ToList());
        IsOutlineEmpty = Roots.Count == 0;

        SetCurrent(currentLine1);
        SetPanels(panels);
    }

    /// <summary>キャレット追従：ツリーは作り直さず current ハイライトだけを付け替える（折りたたみ・スクロールを保つ）。
    /// <paramref name="currentLine1"/> は 1 始まり（0＝current なし）。</summary>
    internal void SetCurrent(int currentLine1)
    {
        foreach (var item in _allItems)
            item.IsCurrent = currentLine1 > 0 && item.DataLine1 == currentLine1;
    }

    /// <summary>LSP の呼び出し解析が済んだら②パネルだけを差し替える（current ハイライトには触れない）。</summary>
    internal void SetPanels(CallPanels panels)
    {
        var (target, sections) = CallPanelModel.Build(panels);
        CallTitle = string.IsNullOrEmpty(target) ? null : $"{target} の呼び出し関係";
        Sections.ReplaceAll(sections);
    }

    /// <summary>案内（未接続／未導入）を表示する。</summary>
    internal void ShowNotice(LspNoticeModel.Notice notice)
    {
        IsNotice = true;
        _notice = notice;
        foreach (var name in NoticeProperties) OnPropertyChanged(name);
    }

    private CodeOutlineItem BuildItem(OutlineNode node)
    {
        var (glyph, brushKey, title) = CodeOutline.KindBadge(node.Kind);
        // サーバーが名前へ埋め込む型情報（"Preview : string" 等）は切り離し、ビューで別の色に描く。
        var (name, typeInfo) = SymbolNameParts.Split(node.Name);
        var item = new CodeOutlineItem
        {
            Glyph = glyph,
            GlyphBrushKey = brushKey, // パレットの Sym* キー。ビューが SetResourceReference で張る（テーマ追従）。
            KindTitle = title,
            Name = name,
            TypeInfo = typeInfo,
            Signature = node.Detail,
            DataLine1 = node.Line0 + 1,      // Range.Start（0 始まり）→ 1 始まり。current ハイライトの一致キー。
            JumpLine1 = node.NameLine0 + 1,  // SelectionRange.Start（名前の行）→ ジャンプ先（宣言行に着地）。
            JumpColumn0 = node.NameCol0,     // SelectionRange.Start（名前の列）→ シンボル名の先頭に着地。
        };
        foreach (var child in node.Children)
            item.Children.Add(BuildItem(child));
        _allItems.Add(item);
        return item;
    }
}

/// <summary>アウトラインの 1 ノード（クラス／メソッド等）。折りたたみ状態と current ハイライトだけ可変。</summary>
public sealed partial class CodeOutlineItem : ObservableObject
{
    public string Glyph { get; init; } = "";
    /// <summary>グリフ色のパレットリソースキー（<c>Sym*</c>）。ビューが SetResourceReference でテーマ追従させる。</summary>
    public string GlyphBrushKey { get; init; } = "SymNamespace";
    public string KindTitle { get; init; } = "";
    public string Name { get; init; } = "";

    /// <summary>
    /// 名前に埋め込まれていた型情報（<c>" : string"</c>／<c>"(int line) : void"</c> 等）。
    /// 名前＝通常色／現在行はアクセント色、型情報＝型の色、と役割ごとに描き分けるために分けて持つ。
    /// </summary>
    public string TypeInfo { get; init; } = "";
    public bool HasTypeInfo => TypeInfo.Length > 0;

    public string Signature { get; init; } = "";
    public bool HasSignature => Signature.Length > 0;

    /// <summary>current ハイライトの一致キー（1 始まり・<c>Range.Start</c> 由来）。<see cref="CodeOutlineViewModel.SetCurrent"/> で使う。</summary>
    public int DataLine1 { get; init; }

    /// <summary>クリックでジャンプする行（1 始まり・<c>SelectionRange.Start</c>＝名前の行。宣言に着地する）。</summary>
    public int JumpLine1 { get; init; }

    /// <summary>クリックでジャンプする列（0 始まり・<c>SelectionRange.Start.Character</c>＝名前の先頭）。</summary>
    public int JumpColumn0 { get; init; }

    public ObservableCollection<CodeOutlineItem> Children { get; } = new();
    public bool HasChildren => Children.Count > 0;

    /// <summary>キャレットを含む最深メンバー（左バー＋淡い背景で強調）。</summary>
    [ObservableProperty] private bool _isCurrent;

    /// <summary>折りたたみ状態（既定は展開）。TwoWay バインドで保持する。</summary>
    [ObservableProperty] private bool _isExpanded = true;
}

/// <summary>②呼び出し解析の 1 セクション（呼び出し元／呼び出し先／使用箇所）。</summary>
/// <param name="TotalCount">総件数（上限前）。</param>
/// <param name="Overflow">上限超過で畳んだ件数（0 なら畳みなし）。</param>
public sealed record CodeCallSection(string Title, int TotalCount, IReadOnlyList<CodeCallRow> Rows, int Overflow)
{
    public bool HasOverflow => Overflow > 0;
    public string OverflowText => $"… 他 {Overflow} 件";
    public bool HasRows => Rows.Count > 0;
}

/// <summary>②呼び出し解析の 1 行。</summary>
/// <param name="Symbol">シンボル名（呼び出し元/先。使用箇所は空）。</param>
/// <param name="Path">ジャンプ先ローカルパス（null＝変換できず＝ジャンプ不可）。</param>
/// <param name="Column0">ジャンプ先列（0 始まり）。対象が行頭にない場合もシンボル位置へ着地させる。</param>
public sealed record CodeCallRow(string Symbol, string FileName, int Line1, string? Path, int Column0 = 0)
{
    public bool HasSymbol => Symbol.Length > 0;
    /// <summary>「Foo.cs:42」の表示ラベル。</summary>
    public string Location => $"{FileName}:{Line1}";
    public bool CanJump => !string.IsNullOrEmpty(Path);
}
