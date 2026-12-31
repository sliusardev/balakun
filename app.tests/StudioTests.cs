using System.IO.Compression;
using System.Text;
using Balakun;
using Xunit;

public class StudioTests
{
    static string Acute(string s) => s.Replace('+', '\u0301');

    [Fact]
    public void Roles_are_found()
    {
        var found = Roles.Find("Вовк: Хто там?\r\n— Ми\u0301шка: Я!\r\nвовк: Пусти!\r\nМи сіли. {Дід Панас: Ану!} — гукнув дід.\r\nО 7:30 прийшли.");
        Assert.Equal(["вовк", "мишка", "дід панас"], found.Select(f => f.Key));
        Assert.Equal([2, 1, 1], found.Select(f => f.Count));
        Assert.Equal([false, false, true], found.Select(f => f.Marked));
        Assert.True(Roles.LooksLikeDialogue(found));
        Assert.False(Roles.LooksLikeDialogue(Roles.Find("Він сказав одне: досить.\nУвага: мокро.")));
    }

    [Theory]
    [InlineData("Хто там?", "{Вовк: Хто там?}")]
    [InlineData("— Хто там? ", "— {Вовк: Хто там?} ")]
    [InlineData("{Лис: Хто там?}", "{Вовк: Хто там?}")]
    [InlineData("Раз.\r\n\r\nДва.", "{Вовк: Раз.}\r\n\r\n{Вовк: Два.}")]
    public void Selection_becomes_a_role(string selected, string expected) => Assert.Equal(expected, Roles.Mark(selected, "Вовк"));

    [Fact]
    public void Parts_follow_edits()
    {
        List<Part> Three() => [new(0, 5, 0, 1, "а"), new(6, 10, 1, 2, "б"), new(11, 15, 2, 3, "в")];
        var p = Three();
        Part.Shift(p, 7, 0, 3);
        Assert.Equal([(0, 5, false), (6, 13, true), (14, 18, false)], p.Select(x => (x.Start, x.End, x.Edited)));
        p = Three();
        Part.Shift(p, 0, 15, 0);
        Assert.Empty(p);
        p = Three();
        Part.Shift(p, 15, 0, 9);
        Assert.Equal(15, p[2].End);
        Assert.False(p[2].Edited);
    }

    [Fact]
    public void Book_splits_by_headings()
    {
        var c = Chapters.Split("Моя книжка\n\nЧастина перша\nРозділ 1\nБув собі дід.\n\nРозділ 2. Ліс\nРозділили хліб.\n# Кінець\nВсе.");
        Assert.Equal(["Початок", "Частина перша. Розділ 1", "Розділ 2. Ліс", "Кінець"], c.Select(x => x.Title));
        Assert.EndsWith("Був собі дід.", c[1].Text);
        Assert.Contains("Розділили хліб.", c[2].Text);
        Assert.Single(Chapters.Split("Короткий текст."));
        Assert.Equal("03 Ліс і поле", Chapters.FileName(3, 12, "Ліс і поле?"));
    }

    [Fact]
    public void Long_text_without_headings_is_cut_between_sentences_and_nothing_is_lost()
    {
        var text = string.Concat(Enumerable.Range(0, 3000).Select(i => $"Речення номер {i} тут. " + (i % 700 == 0 ? "\n" : "")));
        var c = Chapters.Split(text);
        Assert.True(c.Count > 3);
        Assert.All(c, x => Assert.InRange(x.Text.Length, 2000, 20_000));
        Assert.All(c, x => Assert.EndsWith("тут.", x.Text));
        string Words(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(Words(text), Words(string.Join("\n", c.Select(x => x.Text))));
    }

    [Fact]
    public void Remembered_stress_goes_to_every_same_word()
    {
        var text = Acute("Яринка і яри+нка, а Яри+нку ні. Ярин.");
        foreach (var (s, e, w) in Stresses.Places(text, Acute("яри+нка"))) text = text[..s] + w + text[e..];
        Assert.Equal(Acute("Яри+нка і яри+нка, а Яри+нку ні. Ярин."), text);
    }

    [Fact]
    public void Built_in_words_and_meanings_are_loaded()
    {
        Assert.True(Stresses.BuiltIn.Count > 200);
        Assert.Contains(Acute("ви+падок"), Stresses.BuiltIn);
        Assert.All(Stresses.BuiltIn, w => Assert.Contains('\u0301', w));
        Assert.True(Stresses.HasMeanings("Замок"));
        Assert.Equal("на дверях", Stresses.Meaning(Acute("Замо+к")));
        Assert.Null(Stresses.Meaning("слово"));
    }

    [Fact]
    public void Music_has_files_and_licenses()
    {
        var names = typeof(Track).Assembly.GetManifestResourceNames();
        Assert.True(Track.All.Count >= 8);
        Assert.All(Track.All, t => { Assert.Contains($"music.{t.Id}.mp3", names); Assert.StartsWith("https://commons.wikimedia.org/", t.Source); Assert.NotEmpty(t.License); });
    }

    [Fact]
    public void Own_stresses_and_text_settings_are_saved()
    {
        using var t = new TempFolder();
        var h = new History(t.File("h.db"));
        h.SetStress(Acute("Яри+нка"));
        h.SetStress(Acute("ярин+ка").Replace("н\u0301", "н"));  // без знака не псує базу
        h.SetStress(Acute("ма+вка"));
        h.SetStress(Acute("мавка+"));
        Assert.Contains(Acute("мавка+"), h.Stresses());
        Assert.DoesNotContain(Acute("ма+вка"), h.Stresses());
        h.DeleteStress(Acute("мавка+"));
        Assert.DoesNotContain(Acute("мавка+"), h.Stresses());

        var extra = Extra.Empty with { Roles = new() { ["вовк"] = "голос" }, Manners = new() { ["Хто там?"] = new() { ["lively"] = 1.3 } }, Music = "bizet", MusicLevel = 4 };
        h.Save(null, "Текст", "г", "Розповідь", 1, null, extra.Write());
        var back = Extra.Read(h.Find().Single().Extra);
        Assert.Equal(("голос", 1.3, "bizet", 4.0), (back.Roles["вовк"], back.Manners["Хто там?"]["lively"], back.Music, back.MusicLevel));
        Assert.Null(Extra.Empty.Write());
        Assert.Equal(6, Extra.Read("зіпсоване").MusicLevel);
    }

    [Fact]
    public void Old_database_is_upgraded()
    {
        using var t = new TempFolder();
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={t.File("h.db")};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE categories(id INTEGER PRIMARY KEY, name TEXT NOT NULL, key TEXT NOT NULL UNIQUE);
                CREATE TABLE texts(id INTEGER PRIMARY KEY, title TEXT NOT NULL, text TEXT NOT NULL, voice TEXT NOT NULL, style TEXT NOT NULL, speed REAL NOT NULL,
                    category_id INTEGER REFERENCES categories(id) ON DELETE SET NULL, created TEXT NOT NULL, updated TEXT NOT NULL);
                INSERT INTO texts VALUES(1, 'Старий', 'Старий текст', 'г', 'Казка', 0.9, NULL, '2026-12-30T00:00:00Z', '2026-12-30T00:00:00Z');
                """;
            cmd.ExecuteNonQuery();
        }
        _ = new History(t.File("h.db"));
        var s = new History(t.File("h.db")).Find().Single();
        Assert.Equal(("Старий текст", "Розповідь", null), (s.Text, s.Style, s.Extra));
    }

    [Fact]
    public void Word_headings_become_chapters()
    {
        using var t = new TempFolder();
        using (var zip = ZipFile.Open(t.File("a.docx"), ZipArchiveMode.Create))
        using (var w = new StreamWriter(zip.CreateEntry("word/document.xml").Open(), Encoding.UTF8))
            w.Write("""<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:pPr><w:pStyle w:val="Heading1"/></w:pPr><w:r><w:t>Ліс</w:t></w:r></w:p><w:p><w:r><w:t>Ішов дід.</w:t></w:r></w:p></w:body></w:document>""");
        var text = TextFiles.Read(t.File("a.docx"));
        Assert.Equal("# Ліс\nІшов дід.", text.ReplaceLineEndings("\n"));
        Assert.Equal("Ліс", Chapters.Split(text).Single().Title);
    }
}
