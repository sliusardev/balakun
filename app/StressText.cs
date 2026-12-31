using System.Text;

namespace Balakun;

/// <summary>Слова, склади та знаки наголосу в тексті.</summary>
public static class StressText
{
    public const char Acute = '\u0301';
    const string Vowels = "аеєиіїоуюяАЕЄИІЇОУЮЯ";

    public static bool IsVowel(char c) => Vowels.Contains(c);
    public static string Strip(string s) => s.Replace(Acute.ToString(), "");

    static bool IsWordChar(string s, int i) =>
        char.IsLetter(s[i]) || s[i] == Acute ||
        ("'’ʼ".Contains(s[i]) && i > 0 && i + 1 < s.Length && char.IsLetter(s[i + 1]) && (char.IsLetter(s[i - 1]) || s[i - 1] == Acute));

    /// <summary>Межі слова навколо позиції або null, якщо там не слово.</summary>
    public static (int Start, int End)? WordAt(string text, int index)
    {
        if (index < 0 || index >= text.Length || !IsWordChar(text, index)) return null;
        int s = index, e = index + 1;
        while (s > 0 && IsWordChar(text, s - 1)) s--;
        while (e < text.Length && IsWordChar(text, e)) e++;
        return (s, e);
    }

    /// <summary>Усі варіанти наголосу: по одному на кожну голосну.</summary>
    public static List<string> Variants(string word)
    {
        var plain = Strip(word);
        var list = new List<string>();
        for (int i = 0; i < plain.Length; i++)
            if (IsVowel(plain[i])) list.Add(plain.Insert(i + 1, Acute.ToString()));
        return list;
    }

    /// <summary>Назва тексту в історії: його перший непорожній рядок.</summary>
    public static string Title(string text)
    {
        var line = Strip(text).Split('\n').Select(l => l.Trim(' ', '\r', '\t', '#', '*', '—', '-')).FirstOrDefault(l => l.Length > 0) ?? "Без назви";
        return line.Length <= 60 ? line : line[..60].TrimEnd() + "…";
    }

    /// <summary>Зсуває позначки після правки тексту. Слово, яке змінили, більше не спірне.</summary>
    public static List<(int Start, int End)> Shift(IEnumerable<(int Start, int End)> spans, int offset, int removed, int added)
    {
        var result = new List<(int, int)>();
        foreach (var (s, e) in spans)
        {
            if (e < offset || (e == offset && removed > 0)) result.Add((s, e));
            else if (s > offset + removed || (s == offset + removed && removed > 0)) result.Add((s + added - removed, e + added - removed));
        }
        return result;
    }

    public static string SafeFileName(string title)
    {
        var bad = System.IO.Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        foreach (var c in title) if (!bad.Contains(c) && c != '…') sb.Append(c);
        var name = sb.ToString().Trim(' ', '.');
        return name.Length == 0 ? "озвучка" : name;
    }
}
