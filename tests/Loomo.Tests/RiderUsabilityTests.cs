using System.IO;
using System.Linq;
using Editor.Core.Lsp;
using sk0ya.Loomo.App.Input;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>§36（Rider 相当の使い勝手）の純ロジック：言語共通キーの関門・逆コンパイルタブ・ローカル履歴。</summary>
public class RiderUsabilityTests
{
    // ── 言語共通キー ────────────────────────────────────────────────────────

    [Fact]
    public void LanguageNeutralCommands_AreTheLspGenericOnes()
    {
        Assert.True(LspEditorCommandCatalog.Contains(LspEditorCommandCatalog.GoToDefinition));
        Assert.True(LspEditorCommandCatalog.Contains(LspEditorCommandCatalog.FindReferences));
        Assert.True(LspEditorCommandCatalog.Contains(LspEditorCommandCatalog.Rename));
        // 撤去した C# の IDE の操作は、もう一覧に無い（古いキー割り当てが残っていても何も起きない）。
        Assert.False(LspEditorCommandCatalog.Contains("editor.csharp.extractMethod"));
        Assert.False(LspEditorCommandCatalog.Contains("editor.csharp.organizeUsings"));
    }

    [Fact]
    public void GoToDeclaration_YieldsCtrlBToVim()
    {
        Assert.False(LspEditorCommandCatalog.AcceptsInEditor(LspEditorCommandCatalog.GoToDeclaration, vimEnabled: true));
        Assert.True(LspEditorCommandCatalog.AcceptsInEditor(LspEditorCommandCatalog.GoToDeclaration, vimEnabled: false));
        Assert.True(LspEditorCommandCatalog.AcceptsInEditor(LspEditorCommandCatalog.GoToDefinition, vimEnabled: true));
    }

    // ── 逆コンパイルタブ ────────────────────────────────────────────────────

    [Fact]
    public void MetadataAsSource_IsRecognizedOnlyUnderTempFolder()
    {
        var temp = Path.Combine(Path.GetTempPath(), "LoomoTestTemp");
        Assert.True(MetadataSourceFiles.IsMetadataAsSource(
            Path.Combine(temp, "MetadataAsSource", "abc", "Console.cs"), temp));
        Assert.False(MetadataSourceFiles.IsMetadataAsSource(Path.Combine(temp, "Other", "Console.cs"), temp));
        Assert.False(MetadataSourceFiles.IsMetadataAsSource(@"C:\work\MetadataAsSource\x.cs", temp));
        Assert.False(MetadataSourceFiles.IsMetadataAsSource(null, temp));
    }

    // ── ローカル履歴 ────────────────────────────────────────────────────────

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "loomo-history-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void LocalHistory_RecordsOpenedAndSaved_NewestFirst_AndSkipsDuplicates()
    {
        var root = TempDir();
        var file = Path.Combine(TempDir(), "a.cs");
        File.WriteAllText(file, "v1");
        var now = new DateTime(2026, 10, 11, 1, 0, 0, DateTimeKind.Utc);
        var store = new LocalHistoryStore(root, () => now, synchronous: true);

        store.RecordOpened(file);
        now = now.AddMinutes(1);
        store.RecordContent(file, "v1", LocalHistoryKind.Saved);   // 同じ中身は積まない
        now = now.AddMinutes(1);
        store.RecordContent(file, "v2", LocalHistoryKind.Saved);

        var entries = store.GetEntries(file);
        Assert.Equal([LocalHistoryKind.Saved, LocalHistoryKind.Opened], entries.Select(e => e.Kind));
        Assert.Equal("v2", store.ReadContent(entries[0]));
        Assert.Equal("v1", store.ReadContent(entries[1]));
    }

    [Fact]
    public void LocalHistory_PrunesOldVersionsButKeepsTheNewest()
    {
        var root = TempDir();
        var file = Path.Combine(TempDir(), "b.cs");
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var store = new LocalHistoryStore(root, () => now, synchronous: true);

        store.RecordContent(file, "old", LocalHistoryKind.Saved);
        now = now.AddDays(30);
        store.RecordContent(file, "new", LocalHistoryKind.Saved);

        var entries = store.GetEntries(file);
        Assert.Equal("new", store.ReadContent(Assert.Single(entries)));
    }

    [Fact]
    public void LocalHistory_LabeledVersionsSurvivePruning_AndKeepTheirName()
    {
        var root = TempDir();
        var file = Path.Combine(TempDir(), "c.cs");
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var store = new LocalHistoryStore(root, () => now, synchronous: true);

        store.RecordContent(file, "v1", LocalHistoryKind.Saved);
        now = now.AddMinutes(1);
        store.RecordLabeled(file, "v1", "リファクタリング前\n2 行目");   // 直前と同じ中身でも積む
        now = now.AddDays(30);
        store.RecordContent(file, "v2", LocalHistoryKind.Saved);

        var entries = store.GetEntries(file);
        Assert.Equal([LocalHistoryKind.Saved, LocalHistoryKind.Labeled], entries.Select(e => e.Kind));
        Assert.Equal("リファクタリング前 2 行目", entries[1].Label);
        Assert.Equal("「リファクタリング前 2 行目」", entries[1].KindLabel);
        Assert.Equal("v1", store.ReadContent(entries[1]));
    }

    [Fact]
    public void LocalHistory_ListsDeletedFiles_AndIgnoresMetadataSources()
    {
        var root = TempDir();
        var folder = TempDir();
        var gone = Path.Combine(folder, "gone.cs");
        var store = new LocalHistoryStore(root, synchronous: true);
        store.RecordContent(gone, "content", LocalHistoryKind.Saved);
        store.RecordContent(Path.Combine(Path.GetTempPath(), "MetadataAsSource", "x", "Console.cs"), "decompiled", LocalHistoryKind.Saved);

        var deleted = Assert.Single(store.GetDeletedFiles());
        Assert.Equal(Path.GetFullPath(gone), deleted.FilePath);
        Assert.DoesNotContain(store.GetRecent(), e => e.FilePath.Contains("MetadataAsSource"));
    }

    [Fact]
    public void LocalHistory_TreatsCrlfAndLfAsTheSameContent()
    {
        var root = TempDir();
        var file = Path.Combine(TempDir(), "crlf.cs");
        File.WriteAllText(file, "a\r\nb\r\n");
        var store = new LocalHistoryStore(root, synchronous: true);
        store.RecordOpened(file);
        store.RecordContent(file, "a\nb\n", LocalHistoryKind.Saved);   // エディタの本文は LF
        Assert.Single(store.GetEntries(file));
    }

    [Fact]
    public void LocalHistory_KeepsRecordingAfterACorruptNewestVersion()
    {
        var root = TempDir();
        var file = Path.Combine(TempDir(), "corrupt.cs");
        var now = new DateTime(2026, 10, 11, 0, 0, 0, DateTimeKind.Utc);
        var store = new LocalHistoryStore(root, () => now, synchronous: true);
        store.RecordContent(file, "v1", LocalHistoryKind.Saved);
        File.WriteAllBytes(store.GetEntries(file)[0].StoragePath, [1, 2, 3]);   // 書き込み途中で落ちた gzip

        now = now.AddMinutes(1);
        store.RecordContent(file, "v2", LocalHistoryKind.Saved);

        Assert.Equal("v2", store.ReadContent(Assert.Single(store.GetEntries(file))));
    }

    [Fact]
    public void LocalHistory_NameRoundTrips()
    {
        Assert.True(LocalHistoryStore.TryParseName("20261011T010203004Z_Saved.gz", out var at, out var kind));
        Assert.Equal(new DateTime(2026, 10, 11, 1, 2, 3, 4, DateTimeKind.Utc), at);
        Assert.Equal(LocalHistoryKind.Saved, kind);
        Assert.False(LocalHistoryStore.TryParseName("path.txt", out _, out _));
    }

    [Fact]
    public void LocalHistoryPresentation_WholeDocumentRangeCoversLastLine()
    {
        var range = LocalHistoryPresentation.WholeDocumentRange("a\nbc\n");
        Assert.Equal(new LspPosition(0, 0), range.Start);
        Assert.Equal(new LspPosition(2, 0), range.End);
        Assert.Equal(new LspPosition(1, 2), LocalHistoryPresentation.WholeDocumentRange("a\nbc").End);
    }

    [Fact]
    public void LocalHistoryPresentation_RelativeTime()
    {
        var now = new DateTime(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal("たった今", LocalHistoryPresentation.RelativeTime(now.AddSeconds(-10), now));
        Assert.Equal("5分前", LocalHistoryPresentation.RelativeTime(now.AddMinutes(-5), now));
    }
}
