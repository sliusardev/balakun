using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Balakun;

/// <summary>Озвучене речення: місце в тексті, час у записі та ключ, за яким рушій пам'ятає його манеру.</summary>
public class Part(int start, int end, double from, double to, string key)
{
    public int Start = start, End = end;
    public readonly double From = from, To = to;
    public readonly string Key = key;
    /// <summary>Речення змінили після озвучення.</summary>
    public bool Edited;

    /// <summary>Зсуває речення разом із правками тексту.</summary>
    public static void Shift(List<Part> parts, int offset, int removed, int added)
    {
        foreach (var p in parts)
        {
            if (offset >= p.End) continue;
            if (offset + removed <= p.Start) { p.Start += added - removed; p.End += added - removed; continue; }
            p.Edited = true;
            int end = Math.Max(p.End, offset + removed) + added - removed;
            p.Start = Math.Min(p.Start, offset);
            p.End = Math.Max(p.Start, end);
        }
        parts.RemoveAll(p => p.End <= p.Start);
    }
}

/// <summary>Усе, що треба рушію, щоб озвучити текст.</summary>
public record Speech(string Text, Voice Voice, double Speed = 1, double SentencePause = 0.15, double ParagraphPause = 0.5)
{
    public Dictionary<string, Voice> Roles { get; init; } = [];
    public IReadOnlyCollection<string> Words { get; init; } = [];
    public Dictionary<string, Dictionary<string, double>> Manners { get; init; } = [];
    public string? Music { get; init; }
    /// <summary>На скільки децибелів музика тихіша за голос.</summary>
    public double MusicBelow { get; init; } = 20;
    public string? Cache { get; init; }
}

/// <summary>Налаштування тексту, які зберігаються разом із ним: ролі, манера речень, музика.</summary>
public record Extra(Dictionary<string, string> Roles, Dictionary<string, Dictionary<string, double>> Manners, string? Music, double MusicLevel)
{
    static readonly JsonSerializerOptions Options = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public static Extra Empty => new([], [], null, 6);
    public string? Write() => Roles.Count == 0 && Manners.Count == 0 && Music is null ? null : JsonSerializer.Serialize(this, Options);

    public static Extra Read(string? json)
    {
        if (string.IsNullOrEmpty(json)) return Empty;
        try
        {
            var e = JsonSerializer.Deserialize<Extra>(json, Options) ?? Empty;
            return e with { Roles = e.Roles ?? [], Manners = e.Manners ?? [] };
        }
        catch (JsonException) { return Empty; }
    }
}

/// <summary>Хто говорить у тексті: рядки «Вовк: ...» і позначені місця «{Вовк: ...}».</summary>
public static partial class Roles
{
    public record Found(string Key, string Name, int Count, bool Marked);

    [GeneratedRegex(@"\{\s*([^{}:\n\r]{1,40}?)\s*:([^{}\n\r]*)\}")] private static partial Regex Inline();
    [GeneratedRegex(@"^[^\S\n\r]*(?:[-\u2013\u2014][^\S\n\r]*)?(\p{L}[^{}:.!?\n\r]{0,39}?)[^\S\n\r]*:(?=\s)", RegexOptions.Multiline)] private static partial Regex Prefix();

    public static string Key(string name) => Regex.Replace(StressText.Strip(name).Replace("*", "").Trim(), @"\s+", " ").ToLowerInvariant();

    /// <summary>Усі ймовірні ролі в порядку появи. Marked: роль позначено дужками, тож це точно не звичайні слова.</summary>
    public static List<Found> Find(string text)
    {
        return Prefix().Matches(text).Select(m => (m.Index, Name: m.Groups[1].Value, Marked: false))
            .Concat(Inline().Matches(text).Select(m => (m.Index, Name: m.Groups[1].Value, Marked: true)))
            .OrderBy(m => m.Index).GroupBy(m => Key(m.Name)).Where(g => g.Key.Length > 0)
            .Select(g => new Found(g.Key, StressText.Strip(g.First().Name).Trim(), g.Count(), g.Any(m => m.Marked))).ToList();
    }

    /// <summary>Чи схоже, що в тексті діалог із підписаними репліками, а не просто двокрапки.</summary>
    public static bool LooksLikeDialogue(List<Found> found) => found.Count(f => f.Count >= 2 && f.Name.Split(' ').Length <= 3) >= 1 && found.Sum(f => f.Count) >= 3;

    /// <summary>Позначає виділене місце роллю. Кожен рядок окремо, бо роль не переходить на новий рядок.</summary>
    public static string Mark(string selected, string name)
    {
        name = Regex.Replace(name, @"[{}:\r\n]", "").Trim();
        return Regex.Replace(Regex.Replace(selected, @"\{[^{}:\n\r]{1,40}:\s*|[{}]", ""), @"[^\r\n]+", line =>
        {
            var s = line.Value;
            if (!s.Any(char.IsLetterOrDigit)) return s;
            var left = s[..^s.TrimStart(' ', '\t', '—', '–', '-').Length];
            return left + "{" + name + ": " + s[left.Length..].TrimEnd() + "}" + s[s.TrimEnd().Length..];
        });
    }
}

public record Chapter(string Title, string Text);

/// <summary>Ділить книжку на розділи.</summary>
public static partial class Chapters
{
    const int Longest = 40_000, Portion = 14_000;

    [GeneratedRegex(@"^\s*(?:#{1,3}\s+\S.*|(?:розділ|глава|частина|казка|оповідання|урок|пролог|епілог|передмова|післямова|вступ)(?!\p{L})[^!?…]{0,80})$", RegexOptions.IgnoreCase)]
    private static partial Regex Heading();

    public static bool IsHeading(string line) => line.Length <= 120 && Heading().IsMatch(StressText.Strip(line).TrimEnd());

    public static List<Chapter> Split(string text)
    {
        var chapters = new List<(string? Title, List<string> Lines)> { (null, []) };
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            if (IsHeading(line))
            {
                var last = chapters[^1];
                // «Частина перша» і одразу «Розділ 1»: заголовки читаємо разом
                if (last.Title is not null && !last.Lines.Skip(1).Any(l => l.Any(char.IsLetterOrDigit)))
                    chapters[^1] = (last.Title + ". " + Name(line), [.. last.Lines, line]);
                else chapters.Add((Name(line), [line]));
            }
            else chapters[^1].Lines.Add(line);
        }
        chapters.RemoveAll(c => !c.Lines.Any(l => l.Any(char.IsLetterOrDigit)));
        bool headed = chapters.Any(c => c.Title is not null);
        var result = new List<Chapter>();
        foreach (var (title, lines) in chapters)
        {
            var whole = string.Join("\n", lines).Trim();
            var portions = whole.Length <= (headed ? Longest : Portion * 3 / 2) ? [whole] : Portions(lines);
            for (int i = 0; i < portions.Count; i++)
                result.Add(new(title is null ? (headed ? "Початок" : portions.Count == 1 ? StressText.Title(whole) : $"Частина {i + 1}")
                    : portions.Count == 1 ? title : $"{title}, частина {i + 1}", portions[i]));
        }
        return result;
    }

    static string Name(string line) => StressText.Title(line.Trim().TrimEnd('.', ':'));

    static List<string> Portions(List<string> lines)
    {
        var list = new List<string>();
        var current = new System.Text.StringBuilder();
        foreach (var line in lines.SelectMany(Pieces))
        {
            if (current.Length > 0 && current.Length + line.Length > Portion && current.Length > Portion / 3)
            {
                list.Add(current.ToString().Trim());
                current.Clear();
            }
            current.Append(line).Append('\n');
        }
        // Коротенький хвіст не вартий окремого файлу
        var tail = current.ToString().Trim();
        if (tail.Length > 0) { if (list.Count > 0 && tail.Length < Portion / 5) list[^1] += "\n" + tail; else list.Add(tail); }
        return list;
    }

    // Абзац на пів книжки теж ділимо, але лише між реченнями
    static IEnumerable<string> Pieces(string line) =>
        line.Length <= Portion ? [line] : Regex.Split(line, @"(?<=[.!?…]\s)").Chunk(40).Select(c => string.Concat(c));

    public static string FileName(int number, int count, string title) =>
        $"{number.ToString().PadLeft(Math.Max(2, count.ToString().Length), '0')} {StressText.SafeFileName(title)}";
}

/// <summary>Вбудовані наголоси та слова, наголос яких залежить від значення.</summary>
public static class Stresses
{
    static IEnumerable<string> Lines(string resource)
    {
        using var r = new StreamReader(typeof(Stresses).Assembly.GetManifestResourceStream(resource)!);
        return r.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').ToList();
    }

    public static readonly List<string> BuiltIn = Lines("stresses.txt").Select(l => l.Split(':')[0]).ToList();

    static readonly Dictionary<string, Dictionary<string, string>> meanings = Lines("meanings.txt").Select(l => l.Split('|').Select(v => v.Split('=')).ToDictionary(v => v[0], v => v[1]))
        .ToDictionary(d => StressText.Strip(d.Keys.First()));

    public static string Normal(string word) => word.ToLowerInvariant().Replace('’', '\'').Replace('ʼ', '\'');
    public static bool HasMeanings(string word) => meanings.ContainsKey(StressText.Strip(Normal(word)));
    /// <summary>Що означає слово з таким наголосом, або null.</summary>
    public static string? Meaning(string variant) => meanings.GetValueOrDefault(StressText.Strip(Normal(variant)))?.GetValueOrDefault(Normal(variant));

    /// <summary>Ставить запам'ятований наголос у всіх таких самих словах тексту. Повертає заміни від кінця до початку.</summary>
    public static List<(int Start, int End, string Word)> Places(string text, string variant)
    {
        var (plain, at) = (StressText.Strip(Normal(variant)), variant.IndexOf(StressText.Acute));
        var list = new List<(int, int, string)>();
        for (int i = 0; i < text.Length; i++)
        {
            if (StressText.WordAt(text, i) is not var (s, e)) continue;
            var word = StressText.Strip(text[s..e]);
            if (Normal(word) == plain && text[s..e] != word.Insert(at, StressText.Acute.ToString())) list.Add((s, e, word.Insert(at, StressText.Acute.ToString())));
            i = e;
        }
        list.Reverse();
        return list;
    }
}

/// <summary>Музика, що йде разом із програмою.</summary>
public record Track(string Id, string Title, string Author, string Performer, string License, string Source)
{
    public static readonly List<Track> All = Load();

    static List<Track> Load()
    {
        using var s = typeof(Track).Assembly.GetManifestResourceStream("music.json")!;
        return JsonSerializer.Deserialize<List<Track>>(s, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    /// <summary>Файл музики на диску. Id вбудованої або шлях до власного файлу.</summary>
    public static string PathOf(string music)
    {
        if (Path.IsPathRooted(music))
            return File.Exists(music) ? music : throw new IOException($"Не знайдено файл із музикою: {music}. Виберіть інший або вимкніть музику.");
        var file = Path.Combine(Paths.Temp, music + ".mp3");
        if (File.Exists(file)) return file;
        using var s = typeof(Track).Assembly.GetManifestResourceStream("music." + music + ".mp3") ?? throw new IOException("Цієї музики в програмі вже немає. Виберіть іншу.");
        using (var f = File.Create(file + ".tmp")) s.CopyTo(f);
        File.Move(file + ".tmp", file, true);
        return file;
    }
}
