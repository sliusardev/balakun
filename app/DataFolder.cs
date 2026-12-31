using System.IO;
using System.Security.Cryptography;

namespace Balakun;

/// <summary>Вибір і перенесення папки, де лежать модель та збережені тексти.</summary>
public static class DataFolder
{
    // Лише те, що створила сама програма. Чужі файли поруч не чіпаємо. База йде останньою:
    // доки її немає, папка не вважається готовою
    static readonly string[] Copied = ["models", "previews", "history.db"];
    static readonly string[] Disposable = ["engine", "balakun.log"];

    public static bool HasData(string folder) => File.Exists(Path.Combine(folder, "history.db"));

    /// <summary>Порожню папку або папку Балакуна беремо як є, а в зайнятій створюємо свою.</summary>
    public static string Resolve(string chosen)
    {
        chosen = Path.GetFullPath(chosen);
        bool own = HasData(chosen) || (Directory.Exists(chosen) && !Directory.EnumerateFileSystemEntries(chosen).Any()
            && Path.GetPathRoot(chosen) != chosen);
        return Path.TrimEndingDirectorySeparator(own ? chosen : Path.Combine(chosen, "Balakun"));
    }

    static bool Inside(string path, string folder) =>
        (Path.TrimEndingDirectorySeparator(path) + "\\").StartsWith(Path.TrimEndingDirectorySeparator(folder) + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Чому сюди не можна, або null, коли можна.</summary>
    public static string? Problem(string from, string to)
    {
        if (to.StartsWith(@"\\")) return "Виберіть папку на диску цього комп'ютера, а не в мережі.";
        if (Inside(to, from) || Inside(from, to)) return "Виберіть папку поза тією, де дані лежать зараз.";
        if (!HasData(to) && Directory.Exists(to) && Directory.EnumerateFileSystemEntries(to).Any())
            return $"Папка {to} не порожня. Виберіть іншу.";
        return null;
    }

    /// <summary>Синхронізація може пошкодити базу, доки програма в неї пише.</summary>
    public static bool IsSynced(string path)
    {
        string[] known = ["OneDrive", "OneDriveConsumer", "OneDriveCommercial"];
        if (known.Select(Environment.GetEnvironmentVariable).Any(p => p is { Length: > 0 } && Inside(path, p))) return true;
        string[] names = ["OneDrive", "Google Drive", "GoogleDrive", "My Drive", "Мій диск", "Dropbox", "iCloudDrive", "iCloud Drive"];
        return path.Split('\\', '/').Any(part => names.Any(n => part.Equals(n, StringComparison.OrdinalIgnoreCase) || part.StartsWith(n + " ", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Копіює дані й звіряє кожен файл. Старі файли не чіпає, а після помилки прибирає лише свої копії.</summary>
    public static void Copy(string from, string to, Action<int> percent)
    {
        var files = Copied.Select(n => Path.Combine(from, n)).SelectMany(p =>
            Directory.Exists(p) ? Directory.GetFiles(p, "*", SearchOption.AllDirectories) : File.Exists(p) ? [p] : []).ToList();
        long total = Math.Max(1, files.Sum(f => new FileInfo(f).Length)), done = 0;
        bool existed = Directory.Exists(to);
        try
        {
            Directory.CreateDirectory(to);
            var free = new DriveInfo(Path.GetPathRoot(to)!).AvailableFreeSpace;
            var need = total + 400_000_000;  // запас на рушій, який розпакується на новому місці
            if (free < need) throw new IOException($"Замало місця на диску: потрібно {need / 1_000_000} МБ, вільно {free / 1_000_000} МБ.");
            foreach (var file in files)
            {
                var target = Path.Combine(to, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var source = CopyFile(file, target, n => percent((int)(100 * (done + n) / total)));
                using var check = File.OpenRead(target);
                if (!SHA256.HashData(check).SequenceEqual(source)) throw new IOException($"Файл {Path.GetFileName(file)} скопіювався з помилкою.");
                done += new FileInfo(file).Length;
            }
        }
        catch
        {
            foreach (var name in Copied) Remove(Path.Combine(to, name));
            if (!existed) RemoveIfEmpty(to);
            throw;
        }
    }

    static byte[] CopyFile(string from, string to, Action<long> progress)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var input = File.OpenRead(from);
        using var output = new FileStream(to, FileMode.CreateNew, FileAccess.Write);
        var buffer = new byte[1 << 20];
        long done = 0;
        for (int n; (n = input.Read(buffer)) > 0;)
        {
            output.Write(buffer, 0, n);
            hash.AppendData(buffer, 0, n);
            progress(done += n);
        }
        output.Flush(true);
        return hash.GetHashAndReset();
    }

    /// <summary>Прибирає старі файли програми після перенесення. Повертає false, якщо щось лишилося.</summary>
    public static bool Clean(string folder)
    {
        bool all = true;
        foreach (var name in Copied.Concat(Disposable)) all &= Remove(Path.Combine(folder, name));
        RemoveIfEmpty(folder);
        return all;
    }

    static bool Remove(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
            else File.Delete(path);
            return true;
        }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    static void RemoveIfEmpty(string folder)
    {
        try { if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
