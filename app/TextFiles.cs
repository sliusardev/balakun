using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Balakun;

public static class TextFiles
{
    public static string Read(string path)
    {
        if (Path.GetExtension(path).Equals(".docx", StringComparison.OrdinalIgnoreCase)) return ReadDocx(path);
        var text = ReadPlain(File.ReadAllBytes(path));
        return text.Contains('\0') ? throw new InvalidDataException("Це не текстовий файл. Підійдуть TXT, MD і DOCX.") : text;
    }

    static string ReadPlain(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true));
        try { return reader.ReadToEnd(); }
        catch (DecoderFallbackException)
        {
            // Старі українські тексти бувають у Windows-1251
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1251).GetString(bytes);
        }
    }

    static string ReadDocx(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("word/document.xml") ?? throw new InvalidDataException("Це не документ Word.");
        using var stream = entry.Open();
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        // Заголовок Word позначаємо «# », щоб програма впізнала в ньому розділ. Уголос цей знак не читається
        string Mark(XElement p) => p.Element(w + "pPr")?.Element(w + "pStyle")?.Attribute(w + "val")?.Value is { } style
            && (style.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) || style is "Title" or "1" or "2" or "3")
            && p.Descendants(w + "t").Any(t => t.Value.Trim().Length > 0) ? "# " : "";
        var lines = XDocument.Load(stream).Descendants(w + "p").Select(p => Mark(p) + string.Concat(p.Descendants().Where(x => x.Ancestors(w + "p").First() == p).Select(x =>
            x.Name == w + "t" ? x.Value : x.Name == w + "br" ? "\n" : x.Name == w + "tab" ? " " : "")));
        return string.Join(Environment.NewLine, lines).Trim();
    }
}
