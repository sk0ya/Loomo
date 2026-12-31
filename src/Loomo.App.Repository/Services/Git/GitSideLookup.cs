namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Git の一覧に添える印（PR・ビルド）を、リポジトリごとに間を空けて引く。一覧は保存のたびに読み直されるので、
/// そのつど gh などを起こさない。引けなくても（未ログイン・ネットワーク）黙って印を出さない——添え物なので一覧を止めない。
/// </summary>
internal sealed class GitSideLookup
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(2);

    private string? _root;
    private DateTime _fetchedUtc;
    private bool _loading;

    /// <param name="fetch">リポジトリの根から引く口。引けないリポジトリなら null（印を消す）。</param>
    /// <param name="show">引けた結果を見せる。null なら印を消す。</param>
    public async Task RefreshAsync<T>(GitService git, Func<string, Task<T>>? fetch, Action<T?> show) where T : class
    {
        var root = git.RootPath;
        if (fetch is null || string.IsNullOrEmpty(root))
        {
            show(null);
            _root = root;
            return;
        }
        var sameRoot = string.Equals(root, _root, StringComparison.OrdinalIgnoreCase);
        if (_loading || (sameRoot && DateTime.UtcNow - _fetchedUtc < Interval)) return;
        if (!sameRoot) show(null);
        (_root, _loading, _fetchedUtc) = (root, true, DateTime.UtcNow);
        try
        {
            var found = await fetch(root);
            // 待っている間に対象のリポジトリが替わっていたら捨てる（前のリポジトリの印を今の一覧に付けない）。
            if (string.Equals(git.RootPath, root, StringComparison.OrdinalIgnoreCase)) show(found);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Debug.WriteLine($"[Git] 添える印の取得に失敗: {ex.Message}");
        }
        finally { _loading = false; }
    }
}
