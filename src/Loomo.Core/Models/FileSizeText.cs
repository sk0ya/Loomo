namespace sk0ya.Loomo.Core.Models;

/// <summary>バイト数を「512 B」「1.5 KB」「3 MB」「1.2 GB」で書く。</summary>
public static class FileSizeText
{
    public static string Of(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024d:0.#} KB",
        < 1024 * 1024 * 1024 => $"{bytes / (1024d * 1024):0.#} MB",
        _ => $"{bytes / (1024d * 1024 * 1024):0.#} GB",
    };
}
