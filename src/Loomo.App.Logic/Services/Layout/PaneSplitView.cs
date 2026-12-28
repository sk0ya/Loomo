using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using sk0ya.Loomo.App.Layout;

namespace sk0ya.Loomo.App.Services;
/// <summary>ペイン内分割のビューポート管理。1つのペイン
/// （Editor / Terminal）の ContentHost 内を複数ビューポートへ分割する。木のノード型は <see cref="ViewNode"/>、
/// 木の構造操作は <see cref="ViewportTree"/>。分割操作の入口（Ctrl+W v/s/q）は <c>ShellWindow.ViewportSplit.cs</c>。</summary>
    /// <summary>
    /// 1つのペイン（Editor / Terminal）の <c>ContentHost</c>（Grid）内を複数ビューポートへ分割管理する。
    /// 各ビューポートは既存タブの1つを表示する（コントロールは1タブ＝1インスタンスのため）。表示していない
    /// コントロールは <see cref="_parking"/>（非表示）へ退避し破棄しない。トップレベルのペイン木とは独立。
    /// </summary>
internal sealed partial class PaneSplitView
    {
        internal const double SplitterThickness = 6;
        internal const double MinViewportWidth = 160;
        internal const double MinViewportHeight = 80;
        private readonly Grid _host;
        private readonly Func<Guid, FrameworkElement?> _resolve;        // タブID → コントロール
        private readonly Func<IEnumerable<FrameworkElement>> _allControls;
        private readonly Func<Brush> _border;
        private readonly Func<Brush> _accent;
        private readonly Action<FrameworkElement> _focusControl;
        private readonly Action _onChanged;
        private readonly Grid _parking = new() { Visibility = Visibility.Collapsed };

        private ViewNode? _root;
        private bool _treeChanged;   // 木を変えたが、まだ組み直していない（差し替えだけでは画面が追いつかない）
        private bool _returningFocus;
        private ViewLeaf? _focusedLeaf;
        private ViewLeaf? _previousLeaf;   // Ctrl+W p（:wincmd p）の戻り先
        private ViewLeaf? _focused
        {
            get => _focusedLeaf;
            set
            {
                if (!ReferenceEquals(value, _focusedLeaf) && _focusedLeaf is not null)
                    _previousLeaf = _focusedLeaf;
                _focusedLeaf = value;
            }
        }

        public PaneSplitView(
            Grid host,
            Func<Guid, FrameworkElement?> resolve,
            Func<IEnumerable<FrameworkElement>> allControls,
            Func<Brush> border,
            Func<Brush> accent,
            Action<FrameworkElement> focusControl,
            Action onChanged)
        {
            _host = host;
            _resolve = resolve;
            _allControls = allControls;
            _border = border;
            _accent = accent;
            _focusControl = focusControl;
            _onChanged = onChanged;
        }

        /// <summary>立っているタブが変わりうる組み直しのあと（切り替え・分割・畳む・復元）。</summary>
        public event Action? Rebuilt;

        public int LeafCount => Leaves().Count();
        public Guid? FocusedTabId => _focused?.TabId;
        public Guid? FocusedViewportId => _focused?.Id;
        public bool IsShown(Guid tabId) => Leaves().Any(l => l.TabId == tabId);

        /// <summary>指定 Id のビューポートがまだ存在するか（覚えておいた戻り先の生存確認に使う）。</summary>
        public bool HasViewport(Guid viewportId) => viewportId != default && FindLeafById(viewportId) is not null;

        /// <summary>現在の分割・比率・表示タブ・フォーカス葉を永続化用へ写す。</summary>
        public ViewportNodeSnapshot? Capture()
        {
            CaptureSizes();
            var plain = CaptureNode(_tile is null ? _root : _plain?.Root, _tile is null ? _focused : _plain?.Focused);
            if (!HasTiles)
                return plain;
            plain ??= new ViewportNodeSnapshot();
            CaptureTiles(plain);
            return plain;
        }

        /// <summary>有効なタブだけで分割木を復元する。壊れた/旧スナップショットは false で通常の1枚表示へ戻す。</summary>
        public bool Restore(ViewportNodeSnapshot? snapshot, IEnumerable<Guid> validTabIds)
        {
            var valid = validTabIds.ToHashSet();
            var restored = RestoreSurface(snapshot, valid);
            if (restored is not null)
                Show(restored, null);
            if (!RestoreTiles(snapshot, valid) && restored is null)
                return false;
            Rebuild();
            return true;
        }

        /// <summary>木を捨ててコンテンツホストを空にする（ワークスペース切替時）。コントロールは破棄しない。</summary>
        public void Reset()
        {
            _root = null;
            _focused = null;
            _tile = null;
            _tileShared = false;
            _plain = null;
            _successor = null;
            _tiles.Clear();
            _host.Children.Clear();
            _host.RowDefinitions.Clear();
            _host.ColumnDefinitions.Clear();
        }

        /// <summary>指定タブを表示する。タイル表示の組に入っていれば組ごと映し、入っていなければふだんの面へ戻す（§24.131）。
        /// その面で既に表示中ならそのビューポートへフォーカス、無ければフォーカス中ビューポートへ割り当てる。</summary>
        public void Activate(Guid tabId, bool focusControl = true)
        {
            var switched = SwitchSurfaceFor(tabId, out var from);
            if (_root is null)
            {
                var leaf = new ViewLeaf { TabId = tabId };
                _root = leaf;
                _focused = leaf;
            }
            else if (FindLeafByTab(tabId) is { } shown)
            {
                _focused = shown;
            }
            else
            {
                _focused ??= Leaves().FirstOrDefault();
                if (_focused is null)
                {
                    var leaf = new ViewLeaf { TabId = tabId };
                    _root = leaf;
                    _focused = leaf;
                }
                else
                {
                    _focused.TabId = tabId;
                }
            }
            if (!TryShowInPlace())
                Rebuild();
            if (switched)
                TileSwitched?.Invoke(from, _tile);
            if (focusControl)
                FocusFocused();
        }

        /// <summary>選んでいるビューポートの中身だけを差し替える。隣のビューポートは載せ直さない——載せ直すとエディタが
        /// <c>Loaded</c> で自分に焦点を取り、押したタブではなく隣が選ばれてしまう（§24.131）。</summary>
        private bool TryShowInPlace()
        {
            if (_treeChanged || _focused is not { } leaf || leaf.Container.Parent is null
                || !ReferenceEquals(_parking.Parent, _host) || _resolve(leaf.TabId) is not { } control)
                return false;
            if (!ReferenceEquals(leaf.Container.Child, control))
            {
                ViewportTree.Detach(control);
                leaf.Container.Child = null;
                control.Visibility = Visibility.Visible;
                leaf.Container.Child = control;
                ParkHidden();
            }
            UpdateFocusBorders();
            Rebuilt?.Invoke();
            return true;
        }

        /// <summary>もう映っているタブなら、組み直さずにそのビューポートを現在地にする（ページや端末を付け替えない）。</summary>
        public bool MarkFocused(Guid tabId)
        {
            if (_treeChanged || FindLeafByTab(tabId) is not { } leaf || leaf.Container.Child is null || leaf.Container.Parent is null
                || !ReferenceEquals(leaf.Container.Child, _resolve(tabId)))
                return false;
            _focused = leaf;
            UpdateFocusBorders();
            return true;
        }

        /// <summary>まだ映していないコントロールを、見えないまま器の中に置く（窓に載っていないと WebView2 は動き出せない）。</summary>
        public void Park(FrameworkElement control)
        {
            if (!ReferenceEquals(_parking.Parent, _host))
            {
                ViewportTree.Detach(_parking);
                _host.Children.Add(_parking);
            }
            control.Visibility = Visibility.Collapsed;
            _parking.Children.Add(control);
        }

        /// <summary>フォーカス中ビューポートの隣へ新しいビューポート（newTabId 表示）を挿入し、そこへフォーカスする。</summary>
        public void SplitFocused(SplitKind orientation, Guid newTabId)
        {
            CaptureSizes();
            var target = _focused ?? Leaves().FirstOrDefault();
            var leaf = new ViewLeaf { TabId = newTabId };
            if (target is null || _root is null)
            {
                _root = leaf;
            }
            else
            {
                _root = ViewportTree.Insert(_root, target, leaf, orientation);
                _root = ViewportTree.Normalize(_root);
            }
            _focused = leaf;
            Rebuild();
            FocusFocused();
        }

        /// <summary>フォーカス中ビューポートを畳む（2枚以上のときのみ）。タブ自体は閉じない。</summary>
        public bool CloseFocused()
        {
            if (LeafCount <= 1 || _focused is null)
                return false;
            CaptureSizes();
            _root = ViewportTree.Remove(_root, _focused);
            _root = ViewportTree.Normalize(_root);
            _focused = Leaves().FirstOrDefault();
            DissolveIfLone();
            Rebuild();
            FocusFocused();
            return true;
        }

        // ── Vim の窓の操作（:only :resize Ctrl+W = x r p t b） ─────────────────────

        /// <summary>:only — フォーカス中のビューポートだけを残す。分割が無ければ false。</summary>
        public bool CloseOthers()
        {
            if (LeafCount <= 1 || _focused is null)
                return false;
            if (_tileShared)
            {
                _focused.Weight = 1;
                _root = _focused;
                _previousLeaf = null;
                Rebuild();
            }
            else
                Untile(_focused.TabId);
            FocusFocused();
            return true;
        }

        /// <summary>Ctrl+W = — すべての分割を同じ大きさに。</summary>
        public void Equalize()
        {
            void Reset(ViewNode? node)
            {
                if (node is null) return;
                node.Weight = 1;
                if (node is ViewSplit split)
                    foreach (var child in split.Children) Reset(child);
            }
            Reset(_root);
            Rebuild();
            _onChanged();
        }

        /// <summary>Ctrl+W p — 直前にフォーカスしていたビューポートへ。</summary>
        public bool FocusPreviousViewport()
        {
            if (_previousLeaf is not { } previous || !Leaves().Contains(previous))
                return false;
            FocusViewport(previous.Id);
            return true;
        }

        /// <summary>Ctrl+W t / b — 最初・最後のビューポートへ。</summary>
        public bool FocusEdgeViewport(bool first)
        {
            var leaf = first ? Leaves().FirstOrDefault() : Leaves().LastOrDefault();
            if (leaf is null || LeafCount <= 1)
                return false;
            FocusViewport(leaf.Id);
            return true;
        }

        /// <summary>Ctrl+W x — 同じ分割の次のビューポートと中身を入れ替える（カーソルは元のタブについていく）。</summary>
        public bool ExchangeWithNext()
        {
            if (_focused is not { } leaf || FindParent(_root, leaf) is not { } parent)
                return false;
            var leaves = parent.Children.OfType<ViewLeaf>().ToList();
            int index = leaves.IndexOf(leaf);
            if (leaves.Count < 2 || index < 0)
                return false;
            var other = leaves[(index + 1) % leaves.Count];
            (leaf.TabId, other.TabId) = (other.TabId, leaf.TabId);
            _focused = other;
            Rebuild();
            FocusFocused();
            return true;
        }

        /// <summary>Ctrl+W r / R — 同じ分割の中身を 1 つずつ回す（direction = 1 で下・右へ）。</summary>
        public bool Rotate(int direction)
        {
            if (_focused is not { } leaf || FindParent(_root, leaf) is not { } parent)
                return false;
            var leaves = parent.Children.OfType<ViewLeaf>().ToList();
            if (leaves.Count < 2)
                return false;
            var tabs = leaves.Select(l => l.TabId).ToList();
            int n = leaves.Count;
            for (int i = 0; i < n; i++)
                leaves[((i + direction) % n + n) % n].TabId = tabs[i];
            _focused = leaves[((leaves.IndexOf(leaf) + direction) % n + n) % n];
            Rebuild();
            FocusFocused();
            return true;
        }

        /// <summary>
        /// :resize / :vertical resize / Ctrl+W + - &lt; &gt; _ | — フォーカス中のビューポートの高さ（幅）を変える。
        /// <paramref name="absolute"/> が 0 なら最大に。大きさは px（呼び出し側が行・桁から換算する）。
        /// </summary>
        public bool Resize(SplitKind orientation, double delta, double? absolute)
        {
            if (_focused is not { } leaf)
                return false;
            CaptureSizes();
            // フォーカス中の葉を含み、向きの合う一番近い分割と、その中の枝
            ViewSplit? split = null;
            ViewNode branch = leaf;
            for (ViewNode node = leaf; FindParent(_root, node) is { } parent; node = parent)
            {
                if (parent.Orientation == orientation)
                {
                    split = parent;
                    branch = node;
                    break;
                }
            }
            if (split is null || split.Children.Count < 2)
                return false;
            const double minimum = 48;
            double total = split.Children.Sum(c => c.Weight);
            double others = total - branch.Weight;
            double target = absolute is { } abs
                ? (abs <= 0 ? total : abs)
                : branch.Weight + delta;
            target = Math.Clamp(target, minimum, total - minimum * (split.Children.Count - 1));
            double rest = total - target;
            foreach (var child in split.Children)
                child.Weight = ReferenceEquals(child, branch)
                    ? target
                    : Math.Max(minimum, others <= 0 ? rest / (split.Children.Count - 1) : child.Weight / others * rest);
            Rebuild();
            _onChanged();
            return true;
        }

        private static ViewSplit? FindParent(ViewNode? root, ViewNode target)
        {
            if (root is not ViewSplit split)
                return null;
            foreach (var child in split.Children)
            {
                if (ReferenceEquals(child, target))
                    return split;
                if (FindParent(child, target) is { } found)
                    return found;
            }
            return null;
        }

        /// <summary>タブが閉じられたとき：それを表示していたビューポートを畳む（最後の1枚なら残す）。しまってある面からも抜く。</summary>
        public void RemoveTab(Guid tabId)
        {
            _successor = null;
            var tile = TileOf(tabId);
            var shared = tile is not null && (tile == _tile ? _tileShared : _tiles[tile.Value].Shared);
            RemoveFromStashed(tabId);
            if (FindLeafByTab(tabId) is { } leaf)
                RemoveShown(leaf);
            if (shared)
                SharedTileShrunk?.Invoke(tile!.Value);
        }

        private void RemoveShown(ViewLeaf leaf)
        {
            var inTile = _tile is not null;
            if (LeafCount > 1)
            {
                _root = ViewportTree.Remove(_root, leaf);
                _root = ViewportTree.Normalize(_root);
                _treeChanged = true;
                if (_focused == leaf)
                    _focused = Leaves().FirstOrDefault();
                DissolveIfLone();
            }
            else if (inTile)
                ShowPlainSurface(null);   // この組のタブは、もうこのペインに無い
            if (inTile)
                _successor = FocusedTabId;
        }

        /// <summary>表示中タブが有効IDの集合に無いビューポートを、未使用の有効タブへ振り直す。</summary>
        public void RepairTabs(IEnumerable<Guid> validTabIds)
        {
            _treeChanged = true;
            if (_tile is not null)
                return;   // 組に、組の外のタブを割り当てない（閉じたタブは RemoveTab が抜いてある）
            var valid = validTabIds.ToHashSet();
            var used = new HashSet<Guid>();
            foreach (var leaf in Leaves())
            {
                if (!valid.Contains(leaf.TabId))
                {
                    var replacement = valid.FirstOrDefault(v => !used.Contains(v));
                    if (replacement != default || valid.Contains(default))
                        leaf.TabId = replacement;
                }
                used.Add(leaf.TabId);
            }
        }

        /// <summary>指定ビューポートをフォーカスして中身のコントロールへキーボードフォーカスを移す。</summary>
        public void FocusViewport(Guid viewportId)
        {
            if (FindLeafById(viewportId) is not { } leaf)
                return;
            _focused = leaf;
            UpdateFocusBorders();
            if (_resolve(leaf.TabId) is { } control)
                _focusControl(control);
        }

        /// <summary>キーボードフォーカスを得た要素から、それを内包するビューポートをフォーカス扱いにする（再フォーカスはしない）。</summary>
        /// <param name="byPointer">人が押して移った焦点か。違うなら、選んでいるビューポートを変えずに焦点を戻す——
        /// 載せ直したエディタは <c>Loaded</c> で自分に焦点を取るので、それを「移った」と数えない。</param>
        public Guid? SetFocusedFromElement(DependencyObject element, bool byPointer = true)
        {
            foreach (var leaf in Leaves())
            {
                for (DependencyObject? cur = element; cur is not null; cur = VisualTreeHelper.GetParent(cur))
                {
                    if (ReferenceEquals(cur, leaf.Container))
                    {
                        if (!byPointer && _focused is { } chosen && !ReferenceEquals(chosen, leaf) && Leaves().Contains(chosen))
                        {
                            ReturnFocus();
                            return chosen.Id;
                        }
                        _focused = leaf;
                        UpdateFocusBorders();
                        return leaf.Id;
                    }
                }
            }
            return null;
        }

        private void ReturnFocus()
        {
            if (_returningFocus)
                return;
            _returningFocus = true;
            _host.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                _returningFocus = false;
                // まだこのペインの別のビューポートに居るときだけ。ほかの所へ移っていたら追わない。
                if (_focused is { } chosen && Keyboard.FocusedElement is DependencyObject now
                    && Leaves().Any(leaf => !ReferenceEquals(leaf, chosen) && IsWithin(now, leaf.Container)))
                    FocusFocused();
            });
        }

        private static bool IsWithin(DependencyObject element, DependencyObject ancestor)
        {
            for (DependencyObject? cur = element; cur is Visual; cur = VisualTreeHelper.GetParent(cur))
                if (ReferenceEquals(cur, ancestor))
                    return true;
            return false;
        }

        /// <summary>フォーカス中ビューポートのコントロールへキーボードフォーカスを移す。</summary>
        public void FocusFocused()
        {
            if (_focused is { } leaf && _resolve(leaf.TabId) is { } control)
                _focusControl(control);
        }

        /// <summary>フォーカス中ビューポートから指定方向の最寄りビューポートへ移る。移れたときだけ true。</summary>
        public bool FocusInDirection(DropZone direction, Visual relativeTo)
        {
            if (_focused is null || LeafCount <= 1)
                return false;

            var rects = ViewportRects(relativeTo).ToList();
            var fromEntry = rects.FirstOrDefault(r => r.Id == _focused.Id);
            if (fromEntry.Id == default)
                return false;

            var from = fromEntry.Rect;
            var fromCenter = new Point(from.X + from.Width / 2, from.Y + from.Height / 2);
            Guid bestId = default;
            var bestScore = double.MaxValue;

            foreach (var (id, rect) in rects)
            {
                if (id == _focused.Id)
                    continue;

                const double tolerance = 1.0;
                var inDirection = direction switch
                {
                    DropZone.Left => rect.X + rect.Width <= from.X + tolerance,
                    DropZone.Right => rect.X >= from.X + from.Width - tolerance,
                    DropZone.Above => rect.Y + rect.Height <= from.Y + tolerance,
                    _ => rect.Y >= from.Y + from.Height - tolerance,
                };
                if (!inDirection)
                    continue;

                var center = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
                var (axis, perpendicular) = direction is DropZone.Left or DropZone.Right
                    ? (Math.Abs(center.X - fromCenter.X), Math.Abs(center.Y - fromCenter.Y))
                    : (Math.Abs(center.Y - fromCenter.Y), Math.Abs(center.X - fromCenter.X));
                var score = axis + perpendicular * 2;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestId = id;
                }
            }

            if (bestId == default)
                return false;

            FocusViewport(bestId);
            return true;
        }

        /// <summary>各ビューポートの矩形（relativeTo 座標系）を列挙する。</summary>
        public IEnumerable<(Guid Id, Rect Rect)> ViewportRects(Visual relativeTo)
        {
            foreach (var leaf in Leaves())
            {
                var c = leaf.Container;
                if (!c.IsVisible || c.ActualWidth <= 0 || c.ActualHeight <= 0)
                    continue;
                var topLeft = c.TransformToVisual(relativeTo).Transform(new Point(0, 0));
                yield return (leaf.Id, new Rect(topLeft, new Size(c.ActualWidth, c.ActualHeight)));
            }
        }

        // ----- レンダリング -----

        public void Rebuild()
        {
            if (_root is null)
            {
                _host.Children.Clear();
                return;
            }
            _root = ViewportTree.Normalize(_root);
            _treeChanged = false;

            // 組み直すのは見せるコントロールとビューポートの枠だけ。退避中のコントロールは parking に置いたまま動かさない：
            // 外して付け直すと全タブに Unloaded / Loaded が走り（ターミナルならプロファイル探しと描画キャッシュの作り直し）、
            // タブ切替の重さがタブの数に比例する（Claude Code のタブを並べると切替が重い・2026-12-09）。
            var shown = new HashSet<FrameworkElement>();
            foreach (var leaf in Leaves())
            {
                if (_resolve(leaf.TabId) is { } control)
                    shown.Add(control);
            }
            foreach (var el in shown)
                ViewportTree.Detach(el);
            foreach (var leaf in Leaves())
            {
                leaf.Container.Child = null;
                ViewportTree.Detach(leaf.Container);
            }
            for (var i = _host.Children.Count - 1; i >= 0; i--)
            {
                if (!ReferenceEquals(_host.Children[i], _parking))
                    _host.Children.RemoveAt(i);
            }
            _host.RowDefinitions.Clear();
            _host.ColumnDefinitions.Clear();

            var visual = Build(_root!);
            _host.Children.Insert(0, visual);

            // 各ビューポートに表示コントロールを差し込み、残りで parking に居ないものだけ退避する。
            foreach (var leaf in Leaves())
            {
                if (_resolve(leaf.TabId) is { } control)
                {
                    control.Visibility = Visibility.Visible;
                    leaf.Container.Child = control;
                }
            }
            ParkHidden();
            if (!ReferenceEquals(_parking.Parent, _host))
            {
                ViewportTree.Detach(_parking);
                _host.Children.Add(_parking);
            }

            UpdateFocusBorders();
            Rebuilt?.Invoke();
        }

        /// <summary>映していないコントロールで、まだ退避していないものを退避する。閉じたタブのものは降ろす。</summary>
        private void ParkHidden()
        {
            var shown = Leaves().Select(leaf => leaf.Container.Child).ToHashSet();
            var all = _allControls().ToHashSet();
            for (var i = _parking.Children.Count - 1; i >= 0; i--)
            {
                // 閉じたタブのコントロールは parking から降ろす（以前は毎回 Clear していた）。
                if (_parking.Children[i] is FrameworkElement parked && !all.Contains(parked))
                    _parking.Children.RemoveAt(i);
            }
            foreach (var el in all)
            {
                if (shown.Contains(el) || ReferenceEquals(el.Parent, _parking))
                    continue;
                ViewportTree.Detach(el);
                el.Visibility = Visibility.Collapsed;
                _parking.Children.Add(el);
            }
        }

        private FrameworkElement Build(ViewNode node)
        {
            if (node is ViewLeaf leaf)
                return leaf.Container;

            var split = (ViewSplit)node;
            split.Host = null;
            foreach (var c in split.Children)
                c.TrackIndex = -1;
            if (split.Children.Count == 1)
                return Build(split.Children[0]);

            var grid = new Grid();
            split.Host = grid;
            var cols = split.Orientation == SplitKind.Columns;
            var min = cols ? MinViewportWidth : MinViewportHeight;

            for (var i = 0; i < split.Children.Count; i++)
            {
                if (i > 0)
                {
                    AddTrack(grid, cols, new GridLength(SplitterThickness));
                    var splitter = NewSplitter(cols);
                    SetTrack(splitter, cols, i * 2 - 1);
                    grid.Children.Add(splitter);
                }
                var child = split.Children[i];
                AddTrack(grid, cols, new GridLength(child.Weight <= 0 ? 1 : child.Weight, GridUnitType.Star), min);
                child.TrackIndex = i * 2;
                var visual = Build(child);
                SetTrack(visual, cols, i * 2);
                grid.Children.Add(visual);
            }
            return grid;
        }

        private GridSplitter NewSplitter(bool cols)
        {
            var splitter = new GridSplitter
            {
                Width = cols ? SplitterThickness : double.NaN,
                Height = cols ? double.NaN : SplitterThickness,
                ResizeDirection = cols ? GridResizeDirection.Columns : GridResizeDirection.Rows,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Background = _border(),
                Cursor = cols ? Cursors.SizeWE : Cursors.SizeNS,
                ToolTip = "ドラッグでリサイズ"
            };
            splitter.MouseEnter += (_, _) => splitter.Background = _accent();
            splitter.MouseLeave += (_, _) => splitter.Background = _border();
            splitter.DragCompleted += (_, _) => { CaptureSizes(); _onChanged(); };
            return splitter;
        }

        private void UpdateFocusBorders()
        {
            var multi = LeafCount > 1;
            foreach (var leaf in Leaves())
            {
                var on = multi && ReferenceEquals(leaf, _focused);
                leaf.Container.BorderThickness = new Thickness(on ? 1 : 0);
                leaf.Container.BorderBrush = on ? _accent() : null;
            }
        }

        // ----- 木の参照（構造操作は ViewportTree） -----

        private IEnumerable<ViewLeaf> Leaves() => ViewportTree.Leaves(_root);

        private ViewLeaf? FindLeafByTab(Guid tabId) => Leaves().FirstOrDefault(l => l.TabId == tabId);
        private ViewLeaf? FindLeafById(Guid id) => Leaves().FirstOrDefault(l => l.Id == id);

        private static ViewportNodeSnapshot? CaptureNode(ViewNode? node, ViewLeaf? focused) => node switch
        {
            ViewLeaf leaf => new ViewportNodeSnapshot {
                Weight = leaf.Weight, TabId = leaf.TabId, IsFocused = ReferenceEquals(leaf, focused)
            },
            ViewSplit split => new ViewportNodeSnapshot {
                Weight = split.Weight,
                Orientation = split.Orientation.ToString(),
                Children = split.Children.Select(child => CaptureNode(child, focused)).Where(n => n is not null).Select(n => n!).ToList()
            },
            _ => null
        };

        private static ViewNode? RestoreNode(ViewportNodeSnapshot? snapshot, HashSet<Guid> valid)
        {
            if (snapshot is null)
                return null;
            if (snapshot.TabId is { } tabId)
                return valid.Contains(tabId)
                    ? new ViewLeaf { TabId = tabId, Weight = snapshot.Weight, RestoreFocused = snapshot.IsFocused }
                    : null;
            if (!Enum.TryParse<SplitKind>(snapshot.Orientation, out var orientation))
                return null;
            var split = new ViewSplit { Orientation = orientation, Weight = snapshot.Weight };
            foreach (var child in snapshot.Children)
                if (RestoreNode(child, valid) is { } restored)
                    split.Children.Add(restored);
            return split;
        }

        private static void AddTrack(Grid grid, bool columns, GridLength length, double min = 0)
        {
            if (columns)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = length, MinWidth = min });
            else
                grid.RowDefinitions.Add(new RowDefinition { Height = length, MinHeight = min });
        }

        private static void SetTrack(UIElement element, bool columns, int index)
        {
            if (columns)
                Grid.SetColumn(element, index);
            else
                Grid.SetRow(element, index);
        }

        private void CaptureSizes(ViewNode? node = null)
        {
            node ??= _root;
            if (node is not ViewSplit split)
                return;
            if (split.Host is { } grid)
            {
                var cols = split.Orientation == SplitKind.Columns;
                foreach (var child in split.Children)
                {
                    var index = child.TrackIndex;
                    if (index < 0)
                        continue;
                    if (cols && index < grid.ColumnDefinitions.Count)
                    {
                        var w = grid.ColumnDefinitions[index].ActualWidth;
                        if (w > 0) child.Weight = w;
                    }
                    else if (!cols && index < grid.RowDefinitions.Count)
                    {
                        var h = grid.RowDefinitions[index].ActualHeight;
                        if (h > 0) child.Weight = h;
                    }
                }
            }
            foreach (var child in split.Children)
                CaptureSizes(child);
        }
}
