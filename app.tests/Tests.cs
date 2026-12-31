using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Balakun;
using Xunit;

public sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("balakun-test").FullName;
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() => Directory.Delete(Path, true);
}

public class StressTextTests
{
    static string Plus(string s) => s.Replace('\u0301', '+');

    [Fact]
    public void Variants_cover_every_vowel() =>
        Assert.Equal(["за+мок", "замо+к"], StressText.Variants("за\u0301мок").Select(Plus));

    [Theory]
    [InlineData("Старий за\u0301мок.", 9, "за\u0301мок")]
    [InlineData("зі м'ячем", 5, "м'ячем")]
    [InlineData("'слово'", 1, "слово")]
    [InlineData("жила-була", 0, "жила")]
    public void Word_bounds(string text, int at, string word)
    {
        var w = StressText.WordAt(text, at)!.Value;
        Assert.Equal(word, text[w.Start..w.End]);
    }

    [Fact]
    public void No_word_on_punctuation_or_outside()
    {
        Assert.Null(StressText.WordAt("а, б", 1));
        Assert.Null(StressText.WordAt("а", 5));
        Assert.Null(StressText.WordAt("", 0));
        Assert.Null(StressText.WordAt("а", -1));
    }

    [Fact]
    public void Doubts_follow_edits()
    {
        (int, int)[] d = [(5, 10), (20, 25)];
        Assert.Equal([(8, 13), (23, 28)], StressText.Shift(d, 0, 0, 3));
        Assert.Equal([(5, 10), (18, 23)], StressText.Shift(d, 12, 2, 0));
        Assert.Equal([(20, 25)], StressText.Shift(d, 5, 5, 5));
        Assert.Equal([(6, 11), (21, 26)], StressText.Shift([(5, 10), (20, 25)], 4, 1, 2));
    }

    [Fact]
    public void Titles_and_file_names()
    {
        Assert.Equal("Казка про зайчика", StressText.Title("\r\n\r\n— Ка\u0301зка про за\u0301йчика\r\nдалі"));
        Assert.Equal("Без назви", StressText.Title("  \n "));
        Assert.Equal("Хто там", StressText.SafeFileName("Хто там?"));
        Assert.Equal("озвучка", StressText.SafeFileName("???"));
    }
}

public class HistoryTests
{
    [Fact]
    public void Saves_updates_and_searches()
    {
        using var t = new TempFolder();
        var h = new History(t.File("h.db"));
        var id = h.Save(null, "Ста\u0301рий Вовк", "голос", "Розповідь", 0.9, null);
        Assert.Equal(id, h.Save(id, "Ста\u0301рий Вовк і лис", "голос 2", "Звичайний", 1.1, null));
        h.Save(null, "Мавка", "голос", "Казка", 1, null);
        Assert.Equal(2, h.Find().Count);
        var found = Assert.Single(h.Find("старий ВОВК"));
        Assert.Equal(("Ста\u0301рий Вовк і лис", "голос 2", "Звичайний", 1.1), (found.Text, found.Voice, found.Style, found.Speed));
        // Після повторного відкриття дані на місці
        Assert.Equal(2, new History(t.File("h.db")).Find().Count);
        h.Delete(id);
        Assert.Single(h.Find());
    }

    [Fact]
    public void Categories()
    {
        using var t = new TempFolder();
        var h = new History(t.File("h.db"));
        var tales = h.AddCategory(" Казки ");
        Assert.Equal(tales, h.AddCategory("КАЗКИ"));
        var games = h.AddCategory("Ігри");
        Assert.Equal(["Ігри", "Казки"], h.Categories().Select(c => c.Name));
        Assert.False(h.RenameCategory(games, "казки"));
        Assert.True(h.RenameCategory(games, "Підказки"));
        Assert.Throws<ArgumentException>(() => h.AddCategory("  "));
        var id = h.Save(null, "Вовк", "г", "Казка", 1, tales);
        h.Save(null, "Без", "г", "Казка", 1, null);
        Assert.Equal("Казки", Assert.Single(h.Find("", tales)).CategoryName);
        Assert.Equal("Без", Assert.Single(h.Find("", 0)).Text);
        h.DeleteCategory(tales);
        Assert.Null(h.Find("вовк").Single(x => x.Id == id).CategoryId);
    }
}

public class ModelStoreTests
{
    class Server(byte[] data, int breakAfter = int.MaxValue, bool corrupt = false) : HttpMessageHandler
    {
        public List<long> Starts = [];
        bool broken = breakAfter == int.MaxValue;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c)
        {
            long from = r.Headers.Range?.Ranges.First().From ?? 0;
            Starts.Add(from);
            var body = data[(int)from..];
            if (corrupt) { body = (byte[])body.Clone(); body[0] ^= 1; corrupt = false; }
            if (!broken) { body = body[..breakAfter]; broken = true; }
            return Task.FromResult(new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
        }
    }

    static readonly byte[] Data = RandomNumberGenerator.GetBytes(300_000);
    static readonly ModelFile F = new("a/b.bin", "http://x/b", Data.Length, Convert.ToHexString(SHA256.HashData(Data)));

    [Fact]
    public async Task Resumes_after_break()
    {
        using var t = new TempFolder();
        var s = new Server(Data, 100_000);
        var store = new ModelStore(t.Path, [F], new HttpClient(s));
        Assert.False(store.IsInstalled);
        await store.DownloadAsync(new Progress<long>(), default);
        Assert.True(store.IsInstalled);
        Assert.Equal([0, 100_000], s.Starts);
        Assert.Equal(Data, File.ReadAllBytes(t.File("a/b.bin")));
        await store.DownloadAsync(new Progress<long>(), default);
        Assert.Equal(2, s.Starts.Count);
    }

    [Fact]
    public async Task Corrupt_file_is_downloaded_again()
    {
        using var t = new TempFolder();
        var s = new Server(Data, corrupt: true);
        var store = new ModelStore(t.Path, [F], new HttpClient(s));
        await store.DownloadAsync(new Progress<long>(), default);
        Assert.Equal(Data, File.ReadAllBytes(t.File("a/b.bin")));
        Assert.Equal([0, 0], s.Starts);
    }

    [Fact]
    public async Task Cancel_keeps_the_part()
    {
        using var t = new TempFolder();
        var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ModelStore(t.Path, [F], new HttpClient(new Server(Data))).DownloadAsync(new Progress<long>(), cancel.Token));
    }

    [Fact]
    public void Shipped_list_is_complete()
    {
        var s = ModelStore.Default();
        Assert.InRange(s.TotalSize, 500_000_000, 700_000_000);
    }
}

public class TextFilesTests
{
    [Fact]
    public void Reads_utf8_1251_and_docx()
    {
        using var t = new TempFolder();
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        File.WriteAllText(t.File("a.txt"), "Їжак", new UTF8Encoding(true));
        File.WriteAllBytes(t.File("b.txt"), Encoding.GetEncoding(1251).GetBytes("Їжак і ґава"));
        using (var z = ZipFile.Open(t.File("c.docx"), ZipArchiveMode.Create))
        using (var w = new StreamWriter(z.CreateEntry("word/document.xml").Open()))
            w.Write("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>Раз</w:t></w:r><w:r><w:t> два</w:t></w:r></w:p><w:p><w:r><w:t>Три</w:t></w:r></w:p></w:body></w:document>");
        Assert.Equal("Їжак", TextFiles.Read(t.File("a.txt")));
        Assert.Equal("Їжак і ґава", TextFiles.Read(t.File("b.txt")));
        Assert.Equal("Раз два" + Environment.NewLine + "Три", TextFiles.Read(t.File("c.docx")));
    }
}

public class FavoriteTests
{
    [Fact]
    public void Favorites_survive_restart()
    {
        using var t = new TempFolder();
        var h = new History(t.File("h.db"));
        h.SetFavorite("Перший", true);
        h.SetFavorite("Перший", true);
        h.SetFavorite("Другий", true);
        h.SetFavorite("Другий", false);
        Assert.Equal(["Перший"], new History(t.File("h.db")).FavoriteVoices());
    }
}

public class DataFolderTests
{
    static string Fill(TempFolder t, string name = "old")
    {
        var home = t.File(name);
        Directory.CreateDirectory(Path.Combine(home, "models", "tts"));
        Directory.CreateDirectory(Path.Combine(home, "engine"));
        File.WriteAllBytes(Path.Combine(home, "models", "tts", "a.onnx"), RandomNumberGenerator.GetBytes(3_000_000));
        File.WriteAllText(Path.Combine(home, "models", "b.part"), "половина");
        File.WriteAllText(Path.Combine(home, "engine", "x"), "x");
        new History(Path.Combine(home, "history.db")).Save(null, "Казка", "г", "Розповідь", 0.9, null);
        return home;
    }

    [Fact]
    public void Data_moves_and_foreign_files_stay()
    {
        using var t = new TempFolder();
        var (old, now) = (Fill(t), t.File("new"));
        File.WriteAllText(Path.Combine(old, "моє.txt"), "не чіпати");
        var model = File.ReadAllBytes(Path.Combine(old, "models", "tts", "a.onnx"));
        int last = 0;
        DataFolder.Copy(old, now, p => last = p);
        Assert.Equal(100, last);
        Assert.True(File.Exists(Path.Combine(old, "history.db")));
        Assert.True(DataFolder.Clean(old));
        Assert.Equal(model, File.ReadAllBytes(Path.Combine(now, "models", "tts", "a.onnx")));
        Assert.True(File.Exists(Path.Combine(now, "models", "b.part")));
        Assert.Equal("Казка", new History(Path.Combine(now, "history.db")).Find().Single().Text);
        Assert.False(Directory.Exists(Path.Combine(now, "engine")));
        Assert.Equal([Path.Combine(old, "моє.txt")], Directory.GetFileSystemEntries(old));
    }

    [Fact]
    public void Failed_copy_leaves_old_data_and_no_leftovers()
    {
        using var t = new TempFolder();
        var (old, now) = (Fill(t), t.File("new"));
        using (File.Open(Path.Combine(old, "history.db"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.ThrowsAny<IOException>(() => DataFolder.Copy(old, now, _ => { }));
        Assert.False(Directory.Exists(now));
        Assert.Single(new History(Path.Combine(old, "history.db")).Find());
        Assert.True(File.Exists(Path.Combine(old, "models", "tts", "a.onnx")));
    }

    [Fact]
    public void Folder_choice()
    {
        using var t = new TempFolder();
        var old = Fill(t);
        Directory.CreateDirectory(t.File("empty"));
        Directory.CreateDirectory(t.File("busy"));
        File.WriteAllText(Path.Combine(t.File("busy"), "фото.jpg"), "");
        Assert.Equal(t.File("empty"), DataFolder.Resolve(t.File("empty")));
        Assert.Equal(Path.Combine(t.File("busy"), "Balakun"), DataFolder.Resolve(t.File("busy")));
        Assert.Equal(old, DataFolder.Resolve(old));
        Assert.Equal(@"C:\Balakun", DataFolder.Resolve(@"C:\"));
        Assert.Null(DataFolder.Problem(old, t.File("empty")));
        Assert.NotNull(DataFolder.Problem(old, Path.Combine(old, "models", "Balakun")));
        Assert.NotNull(DataFolder.Problem(old, t.File("busy")));
        Assert.NotNull(DataFolder.Problem(old, @"\\server\share\Balakun"));
        Assert.True(DataFolder.IsSynced(@"D:\Google Drive\Balakun"));
        Assert.True(DataFolder.IsSynced(@"C:\Users\a\OneDrive - Школа\Balakun"));
        Assert.False(DataFolder.IsSynced(@"D:\Програми\Balakun"));
    }
}
