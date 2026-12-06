using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Markdown;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// DiffSessionViewModel の「画像・PDF の変更を前後に並べる」パート（§24.116・VS Code 1.149 の PDF の比較）。
/// テキストとして読めないので「テキスト／描画」の切り替えは出さず、選んだら最初から並べる。器は Markdown の描画表示（§24.10）と
/// 同じ（<see cref="MarkdownRenderHtml"/> と <c>preview.loomo</c> の対応づけ）——WebView2 は初めて並べるときに作る。
/// <para>前と後の版は一時フォルダーへ写す（git の版は <c>cat-file --filters</c> でバイトのまま、作業ツリーはファイルを写す）。
/// 一時フォルダーはこの Loomo のプロセスごとに 1 つで、対応づけを張り替えないよう同じフォルダーの下に読込ごとの番号の
/// フォルダーを作り、2 つ前より古いものは消す（一時フォルダーは Diff ごと）。前の起動が残したものは、初めて並べるときに片づける。</para>
/// </summary>
public sealed partial class DiffSessionViewModel
{
    private static readonly string BinaryCompareRoot =
        Path.Combine(Path.GetTempPath(), "Loomo", "diff-binary");
    private static readonly string BinaryCompareProcessFolder =
        Path.Combine(BinaryCompareRoot, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
    private static int _binaryCompareSwept;

    /// <summary>この Diff の一時フォルダー（切り離した Diff は別の VM＝別のフォルダー。互いの表示中のファイルを消さない）。</summary>
    private readonly string _binaryCompareFolder =
        Path.Combine(BinaryCompareProcessFolder, Guid.NewGuid().ToString("N")[..8]);
    private int _binaryCompareSequence;

    /// <summary>選んでいる項目を前後に並べて見せているか（画像・PDF で、通しの表示・コンフリクト解消の表示でない）。</summary>
    public bool IsBinaryCompareActive => UseBinaryCompare(SelectedFile) && !Conflict.IsConflictMode;

    /// <summary>この読込で前後に並べるか。<b>選択中ではなく読込対象の項目</b>で決める（Markdown の描画と同じ理由）。
    /// アドホック比較（素材の全文 2 つ）はテキストなので対象にしない。</summary>
    private bool UseBinaryCompare(DiffFileItem? item)
        => !IsContinuous && item is { IsCompare: false } && BinaryComparePage.KindOf(item.FullPath) != BinaryPreviewKind.None
           && (item.Entry is not null || item.CompareBaseFile is not null || (item.CommitFile is not null && _commitRange is not null));

    private async Task<MarkdownDiffRender> BuildBinaryCompareAsync(DiffFileItem item)
    {
        var kind = BinaryComparePage.KindOf(item.FullPath);
        var sequence = Interlocked.Increment(ref _binaryCompareSequence);
        var root = _binaryCompareFolder;
        var folder = Path.Combine(root, sequence.ToString(CultureInfo.InvariantCulture));
        var name = Path.GetFileName(item.FullPath);
        try
        {
            await Task.Run(() =>
            {
                SweepOldBinaryCompareFolders(root, sequence);
                Directory.CreateDirectory(Path.Combine(folder, "l"));
                Directory.CreateDirectory(Path.Combine(folder, "r"));
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new MarkdownDiffRender(null, $"並べるための一時フォルダーを作れませんでした：{ex.Message}");
        }

        BinaryCompareSide left, right;
        if (item.CommitFile is { } commitFile && _commitRange is { } range)
        {
            var git = _git.ForItem(item);
            var shortTo = ShortHash(range.To);
            var leftTitle = range.From is { } from ? $"前：{ShortHash(from)}" : $"前：{shortTo} の親";
            left = commitFile.Status == 'A'
                ? new BinaryCompareSide(leftTitle, null, AddedMessage, Absent: true)
                : await FromRevisionAsync(git, range.From ?? range.To + "^", commitFile.OrigPath ?? commitFile.Path, "l", leftTitle, AddedMessage);
            right = commitFile.Status == 'D'
                ? new BinaryCompareSide($"後：{shortTo}", null, DeletedMessage, Absent: true)
                : await FromRevisionAsync(git, range.To, commitFile.Path, "r", $"後：{shortTo}", DeletedMessage);
        }
        else if (item.CompareBaseFile is { } compare)
        {
            var leftTitle = $"前：{compare.BaseRef}";
            left = compare.Change.Status == 'A'
                ? new BinaryCompareSide(leftTitle, null, AddedMessage, Absent: true)
                : await FromRevisionAsync(_git, compare.BaseRef, compare.Change.OrigPath ?? compare.Change.Path, "l", leftTitle, AddedMessage);
            right = await FromWorkingTreeAsync();
        }
        else
        {
            var entry = item.Entry!;
            const string leftTitle = "前：HEAD";
            left = entry.IndexStatus is 'A' or '?' || entry.WorkStatus == '?'
                ? new BinaryCompareSide(leftTitle, null, AddedMessage, Absent: true)
                : await FromRevisionAsync(_git.ForItem(item), "HEAD", entry.OrigPath ?? entry.Path, "l", leftTitle, AddedMessage);
            right = await FromWorkingTreeAsync();
        }

        var html = BinaryComparePage.Build(kind, left, right, CurrentBinaryComparePalette());
        // 対応づけるのはプロセスごとのフォルダー（読込ごとに張り替えない）。ページは番号のフォルダーを指す。
        return new MarkdownDiffRender(html, "", root);

        string Url(string side) => $"https://{MarkdownRenderer.PreviewVirtualHost}/{sequence}/{side}/{Uri.EscapeDataString(name)}";

        async Task<BinaryCompareSide> FromRevisionAsync(
            GitService git, string revision, string path, string side, string title, string missing)
        {
            var output = Path.Combine(folder, side, name);
            var result = await git.WriteFileAtRevisionAsync(revision, path, output, BinaryComparePage.MaxBytes);
            if (result.Success)
                return new BinaryCompareSide(title, Url(side), Bytes: SizeOf(output));
            if (result.Error == GitService.ObjectTooLargeMessage)
                return new BinaryCompareSide(title, null, TooLargeMessage);
            // 版に無い（根のコミットの親・名前の変わる前に無かった）ときも git は失敗で答える。理由は 1 行だけ見せる。
            var reason = result.Message.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
            return IsMissingInRevision(reason)
                ? new BinaryCompareSide(title, null, missing, Absent: true)
                : new BinaryCompareSide(title, null, $"この版を取り出せませんでした（{reason}）");
        }

        async Task<BinaryCompareSide> FromWorkingTreeAsync()
        {
            const string title = "後：作業ツリー";
            var source = item.FullPath;
            return await Task.Run(() =>
            {
                try
                {
                    var info = new FileInfo(source);
                    if (!info.Exists)
                        return new BinaryCompareSide(title, null, DeletedMessage, Absent: true);
                    if (info.Length > BinaryComparePage.MaxBytes)
                        return new BinaryCompareSide(title, null, TooLargeMessage, info.Length);
                    File.Copy(source, Path.Combine(folder, "r", name), overwrite: true);
                    return new BinaryCompareSide(title, Url("r"), Bytes: info.Length);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return new BinaryCompareSide(title, null, $"読めませんでした（{ex.Message}）");
                }
            });
        }
    }

    private const string AddedMessage = "この版にはありません（追加されたファイル）";
    private const string DeletedMessage = "この版にはありません（削除されたファイル）";
    private static readonly string TooLargeMessage =
        $"大きすぎるので並べません（{BinaryComparePage.FormatBytes(BinaryComparePage.MaxBytes)} まで）。一覧の行をダブルクリックすると EditorSupport で開けます";

    private static bool IsMissingInRevision(string? reason)
        => reason is not null
           && (reason.Contains("does not exist in", StringComparison.OrdinalIgnoreCase)
               || reason.Contains("exists on disk, but not in", StringComparison.OrdinalIgnoreCase)
               || reason.Contains("invalid object name", StringComparison.OrdinalIgnoreCase)
               || reason.Contains("Not a valid object name", StringComparison.OrdinalIgnoreCase));

    private static string ShortHash(string revision)
        => revision.Length == 40 && revision.All(Uri.IsHexDigit) ? revision[..7] : revision;

    private static long? SizeOf(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (IOException) { return null; }
    }

    /// <summary>この Diff の番号のフォルダーのうち 2 つ前より古いもの（いま出ている 1 つ前は残す）と、
    /// プロセスで初回だけは前の起動が残したフォルダーを消す。消せないもの（WebView2 が掴んでいる等）は次の機会に。</summary>
    private static void SweepOldBinaryCompareFolders(string root, int current)
    {
        if (Interlocked.Exchange(ref _binaryCompareSwept, 1) == 0 && Directory.Exists(BinaryCompareRoot))
            foreach (var other in Directory.EnumerateDirectories(BinaryCompareRoot))
                if (!string.Equals(other, BinaryCompareProcessFolder, StringComparison.OrdinalIgnoreCase))
                    TryDeleteDirectory(other);
        if (!Directory.Exists(root))
            return;
        foreach (var old in Directory.EnumerateDirectories(root))
            if (int.TryParse(Path.GetFileName(old), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                && number < current - 1)
                TryDeleteDirectory(old);
    }

    private static void TryDeleteDirectory(string path)
    {
        try { Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>今のテーマの色と本文の文字の大きさをページへ写す（WebView2 の中ではテーマの資源を引けない）。</summary>
    private static BinaryComparePalette CurrentBinaryComparePalette()
    {
        static string Color(string key, string fallback)
            => Application.Current?.TryFindResource(key) is SolidColorBrush { Color: var c }
                ? $"#{c.R:X2}{c.G:X2}{c.B:X2}"
                : fallback;
        var font = Application.Current?.TryFindResource("Fs13") is double size ? size : 13;
        return new BinaryComparePalette(
            Color("BgAlt", "#1e1e1e"), Color("Fg", "#d4d4d4"), Color("FgDim", "#9a9a9a"), Color("Border", "#3c3c3c"), font);
    }
}
