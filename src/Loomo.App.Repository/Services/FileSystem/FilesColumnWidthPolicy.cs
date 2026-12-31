using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>ファイル一覧の自動列幅を、実測値と利用可能幅から決める。</summary>
internal static class FilesColumnWidthPolicy
{
    private const double NameShare = 0.4;
    private const double NarrowTypeWidth = 72;
    private const double RoomyNameWidth = 260;
    private const double NameGap = 24;

    public static Dictionary<FilesColumnKey, double> ComputeAutoWidths(
        IReadOnlyDictionary<FilesColumnKey, double> contentWidths,
        IReadOnlyList<FilesColumnSetting> columns,
        double availableWidth)
    {
        var widths = new Dictionary<FilesColumnKey, double>(contentWidths);
        if (availableWidth <= 0 || !columns.Any(column => column.Key == FilesColumnKey.Name && column.IsVisible))
            return widths;

        var otherVisibleWidths = columns
            .Where(column => column.IsVisible && column.Key != FilesColumnKey.Name)
            .Sum(column => widths[column.Key]);
        var name = availableWidth - otherVisibleWidths;

        // 並べて狭いときは、名前より先に「種類」を詰める（種類はアイコンと拡張子でも分かる）。
        var shortage = Math.Min(contentWidths[FilesColumnKey.Name], availableWidth * NameShare) - name;
        if (shortage > 0 && columns.Any(column => column.Key == FilesColumnKey.Type && column.IsVisible))
        {
            var given = Math.Clamp(widths[FilesColumnKey.Type] - NarrowTypeWidth, 0, shortage);
            widths[FilesColumnKey.Type] -= given;
            name += given;
            if (given < shortage)   // それでも足りなければ、読めない幅で残さず引っ込める
            {
                name += widths[FilesColumnKey.Type];
                widths[FilesColumnKey.Type] = 0;
            }
        }

        // 広いときは余りを右に残す。名前で埋めると、日時やサイズが名前から離れて同じ行をたどりにくい。
        widths[FilesColumnKey.Name] = Math.Min(name, Math.Max(contentWidths[FilesColumnKey.Name] + NameGap, RoomyNameWidth));
        return widths;
    }
}
