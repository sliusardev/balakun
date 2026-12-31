using System.IO;

namespace Balakun;

/// <summary>Де програма тримає модель, збережені тексти та рушій.</summary>
public static class Paths
{
    static readonly string Standard = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Balakun");
    // Тут записано папку, яку вибрала людина. Сам файл завжди лежить на стандартному місці
    static readonly string Pointer = Path.Combine(Standard, "folder.txt");

    /// <summary>false, коли папку задано ззовні: змінною BALAKUN_HOME або текою BalakunData поруч.</summary>
    public static bool CanChange { get; private set; }
    public static string Home { get; private set; } = FindHome();
    public static string Models => Path.Combine(Home, "models");
    public static string Database => Path.Combine(Home, "history.db");
    public static string Previews => Path.Combine(Home, "previews");
    public static string Log => Path.Combine(Home, "balakun.log");
    public static string Temp { get; } = Path.Combine(Path.GetTempPath(), "Balakun-" + Environment.ProcessId);

    /// <summary>Вибрану папку не знайдено, наприклад від'єднано диск.</summary>
    public static bool IsMissing => CanChange && Home != Standard && !Directory.Exists(Home);

    static string FindHome()
    {
        if (Environment.GetEnvironmentVariable("BALAKUN_HOME") is { Length: > 0 } custom) return custom;
        // Тека BalakunData поруч із програмою робить її переносною, наприклад на флешці
        var portable = Path.Combine(AppContext.BaseDirectory, "BalakunData");
        if (Directory.Exists(portable)) return portable;
        CanChange = true;
        try { if (File.ReadAllText(Pointer).Trim() is { Length: > 0 } chosen) return chosen; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Standard;
    }

    /// <summary>Запам'ятовує нову папку. null повертає стандартну.</summary>
    public static void Use(string? folder)
    {
        folder ??= Standard;
        if (folder.Equals(Standard, StringComparison.OrdinalIgnoreCase)) File.Delete(Pointer);
        else
        {
            Directory.CreateDirectory(Standard);
            File.WriteAllText(Pointer + ".tmp", folder);
            File.Move(Pointer + ".tmp", Pointer, true);
        }
        Home = folder;
    }
}
