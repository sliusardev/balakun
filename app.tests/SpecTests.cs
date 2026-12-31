using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

/// <summary>Специфікація docs/spec.md має відповідати коду.</summary>
public class SpecTests
{
    static readonly string Root = FindRoot();
    static readonly string Spec = Read("docs/spec.md");

    static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(d!.FullName, "docs", "spec.md"))) d = d.Parent;
        return d.FullName;
    }

    static string Read(string file) => File.ReadAllText(Path.Combine(Root, file)).ReplaceLineEndings("\n");
    /// <summary>Рядки таблиці: клітинки без пробілів і лапок.</summary>
    static List<string[]> Rows(string header) => Spec[Spec.IndexOf(header)..].Split("\n\n")[0].Split('\n').Skip(2)
        .Select(l => l.Trim('|', ' ').Split('|').Select(c => c.Trim(' ', '`')).ToArray()).ToList();

    [Fact]
    public void Version() => Assert.Contains($"версії **{Regex.Match(Read("app/Balakun.csproj"), "<Version>(.+?)<").Groups[1].Value}**", Spec);

    [Fact]
    public void Menu_and_keys()
    {
        XNamespace ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var code = XDocument.Parse(Read("app/MainWindow.xaml")).Descendants(ui + "Menu").Elements(ui + "MenuItem")
            .SelectMany(m => m.Elements(ui + "MenuItem").Select(i => $"{((string)m.Attribute("Header")!).TrimStart('_')}/{(string)i.Attribute("Header")!}/{(string?)i.Attribute("InputGestureText")}"));
        Assert.Equal(code, Rows("| Меню |").Select(r => $"{r[0]}/{r[1]}/{r.ElementAtOrDefault(2)}"));
    }

    [Fact]
    public void Engine_commands()
    {
        var code = Regex.Matches(Read("engine/balakun/__main__.py"), "(?:cmd|msg\\[\"cmd\"\\]) == \"(\\w+)\"").Select(m => m.Groups[1].Value);
        Assert.Equal(code.Order(), Rows("| Команда |").Select(r => r[0]).Order());
    }

    [Fact]
    public void Database()
    {
        var source = Read("app/History.cs");
        var code = Regex.Matches(source, @"CREATE TABLE IF NOT EXISTS (\w+)\((.*?)\);", RegexOptions.Singleline).ToDictionary(m => m.Groups[1].Value,
            m => Regex.Matches(m.Groups[2].Value, @"(?:^|,)\s*(\w+) (?:INTEGER|TEXT|REAL)").Select(c => c.Groups[1].Value).ToHashSet());
        foreach (Match m in Regex.Matches(source, @"ALTER TABLE (\w+) ADD COLUMN (\w+)")) code[m.Groups[1].Value].Add(m.Groups[2].Value);
        var spec = Rows("| Таблиця |").ToDictionary(r => r[0], r => Regex.Matches("`" + r[1] + "`", @"`(\w+)`").Select(c => c.Groups[1].Value).ToHashSet());
        Assert.Equal(code.Keys.Order(), spec.Keys.Order());
        foreach (var (table, columns) in code) Assert.Equal(columns.Order(), spec[table].Order());
    }
}
