using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace sk0ya.Loomo.App.Services;

/// <summary>Windows エクスプローラーと同じアイコン（ファイル一覧用。ツリーは線画の <c>FileIcons</c>）。
/// <para>種類のアイコンは拡張子ごとに 1 度だけ、実ファイルに触れずに引く（<see cref="ShellTypeNames"/> と同じ約束）。
/// 引けない環境では null を返し、呼び出し側が線画へ落とす。</para></summary>
public static class ShellIcons
{
    private const uint AttributeNormal = 0x80, AttributeDirectory = 0x10;
    private const uint IconFlag = 0x100, SystemIndexFlag = 0x4000, UseAttributesFlag = 0x10;
    private const int ExtraLarge = 2, Jumbo = 4;

    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>一覧の行に添える大きさ。</summary>
    public static ImageSource? ForFile(string name) => Cache.GetOrAdd("s" + Path.GetExtension(name), _ => Small("file" + Path.GetExtension(name), AttributeNormal, UseAttributesFlag));
    public static ImageSource? Folder => Cache.GetOrAdd("s/", _ => Small("folder", AttributeDirectory, UseAttributesFlag));

    /// <summary>中・大アイコンの表示で使う大きさ。</summary>
    public static ImageSource? LargeForFile(string name) => Cache.GetOrAdd("l" + Path.GetExtension(name), _ => Large("file" + Path.GetExtension(name), AttributeNormal));
    public static ImageSource? LargeFolder => Cache.GetOrAdd("l/", _ => Large("folder", AttributeDirectory));

    /// <summary>その場所だけのアイコン（ダウンロード・ドライブなど）。実際の場所に触れるので、画面のスレッドでは呼ばない。</summary>
    public static ImageSource? ForPlace(string path) => Cache.GetOrAdd("p" + path, _ => Small(path, 0, 0));

    private static ImageSource? Small(string path, uint attributes, uint flags) => Try(() =>
    {
        var info = default(FileInfoData);
        return SHGetFileInfo(path, attributes, ref info, (uint)Marshal.SizeOf<FileInfoData>(), IconFlag | flags) == IntPtr.Zero ? null : Take(info.Icon);
    });

    private static ImageSource? Large(string name, uint attributes) => Try(() =>
    {
        var info = default(FileInfoData);
        if (SHGetFileInfo(name, attributes, ref info, (uint)Marshal.SizeOf<FileInfoData>(), SystemIndexFlag | UseAttributesFlag) == IntPtr.Zero)
            return null;
        var jumbo = FromList(Jumbo, info.Index);
        // 大きい絵を持たない種類は、256px の左上に 48px の絵が置かれて返る。
        return jumbo is null || OnlyCorner(jumbo) ? FromList(ExtraLarge, info.Index) : jumbo;
    });

    private static BitmapSource? FromList(int size, int index)
    {
        var id = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");   // IImageList
        if (SHGetImageList(size, ref id, out var list) != 0 || list == IntPtr.Zero)
            return null;
        try
        {
            return Take(ImageList_GetIcon(list, index, 1));   // 1 = 透明
        }
        finally
        {
            Marshal.Release(list);
        }
    }

    private static bool OnlyCorner(BitmapSource image)
    {
        if (image.PixelWidth <= 64)
            return false;
        var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, image.PixelWidth * 4, 0);
        for (var y = 0; y < image.PixelHeight; y++)
            for (var x = y < 64 ? 64 : 0; x < image.PixelWidth; x++)
                if (pixels[(y * image.PixelWidth + x) * 4 + 3] != 0)
                    return false;
        return true;
    }

    private static BitmapSource? Take(IntPtr icon)
    {
        if (icon == IntPtr.Zero)
            return null;
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        finally
        {
            DestroyIcon(icon);
        }
    }

    private static ImageSource? Try(Func<ImageSource?> load)
    {
        try
        {
            return load();
        }
        catch (Exception ex) when (ex is ExternalException or DllNotFoundException or EntryPointNotFoundException or ArgumentException)
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfoData
    {
        public IntPtr Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref FileInfoData info, uint size, uint flags);

    [DllImport("shell32.dll")]
    private static extern int SHGetImageList(int size, ref Guid id, out IntPtr list);

    [DllImport("comctl32.dll")]
    private static extern IntPtr ImageList_GetIcon(IntPtr list, int index, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
