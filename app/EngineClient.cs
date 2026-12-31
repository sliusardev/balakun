using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Balakun;

public class EngineException(string message) : Exception(message);

/// <summary>Запускає рушій на Python і спілкується з ним рядками JSON.</summary>
public sealed class EngineClient : IDisposable
{
    record Pending(TaskCompletionSource<JsonElement> Done, Action<int, int>? Progress, Process Owner);

    readonly ConcurrentDictionary<int, Pending> pending = new();
    readonly SemaphoreSlim starting = new(1, 1);
    Process? process;
    int lastId;

    /// <summary>Розпаковує рушій із програми. Кожна версія має власну теку.</summary>
    static string Unpack()
    {
        var asm = typeof(EngineClient).Assembly;
        using var zip = asm.GetManifestResourceStream("engine.zip") ?? throw new EngineException("Програму зібрано без рушія.");
        var version = Convert.ToHexString(SHA256.HashData(zip))[..12].ToLowerInvariant();
        var root = Path.Combine(Paths.Home, "engine");
        var target = Path.Combine(root, version);
        if (File.Exists(Path.Combine(target, "python", "python.exe")) && File.Exists(Path.Combine(target, "run.py"))) return target;
        Directory.CreateDirectory(root);
        Discard(target);  // розпаковане пошкоджено, наприклад антивірусом
        var temp = target + ".tmp" + Environment.ProcessId;
        zip.Position = 0;
        ZipFile.ExtractToDirectory(zip, temp);
        try { Directory.Move(temp, target); }
        catch (IOException) when (Directory.Exists(target)) { Directory.Delete(temp, true); }
        foreach (var old in Directory.GetDirectories(root).Where(d => d != target)) Discard(old);
        return target;
    }

    /// <summary>Видаляє теку рушія. Ту, якою користується інше вікно програми, Windows перейменувати не дасть, і вона лишиться цілою.</summary>
    static void Discard(string folder)
    {
        var trash = folder + ".old" + Environment.ProcessId;
        try { Directory.Move(folder, trash); Directory.Delete(trash, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    async Task Ensure()
    {
        await starting.WaitAsync();
        try
        {
            if (process is { HasExited: false }) return;
            process?.Dispose();
            var folder = await Task.Run(Unpack);
            var info = new ProcessStartInfo(Path.Combine(folder, "python", "python.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var a in new[] { "-I", "-B", "-X", "utf8", Path.Combine(folder, "run.py") }) info.ArgumentList.Add(a);
            var p = Process.Start(info) ?? throw new EngineException("Рушій не запустився.");
            process = p;
            var errors = Task.Run(async () =>
            {
                while (await p.StandardError.ReadLineAsync() is { } line)
                    try { await File.AppendAllTextAsync(Paths.Log, line + "\n"); } catch (IOException) { }
            });
            _ = Task.Run(() => Listen(p));
            try { await Send(new() { ["cmd"] = "load", ["models"] = Paths.Models }, null, default); }
            catch (EngineException)
            {
                try { p.Kill(); } catch (InvalidOperationException) { }
                process = null;
                throw;
            }
        }
        finally { starting.Release(); }
    }

    async Task Listen(Process p)
    {
        while (await p.StandardOutput.ReadLineAsync() is { } line)
        {
            JsonElement msg;
            try { msg = JsonDocument.Parse(line).RootElement; }
            catch (JsonException) { continue; }  // чужий рядок не має зупинити зв'язок
            var id = msg.GetProperty("id").GetInt32();
            if (msg.TryGetProperty("progress", out var pr))
            {
                if (pending.TryGetValue(id, out var waiting)) waiting.Progress?.Invoke(pr[0].GetInt32(), pr[1].GetInt32());
                continue;
            }
            if (!pending.TryRemove(id, out var job)) continue;
            if (msg.GetProperty("ok").GetBoolean()) job.Done.TrySetResult(msg);
            else if (msg.TryGetProperty("cancelled", out _)) job.Done.TrySetCanceled();
            else job.Done.TrySetException(new EngineException(msg.GetProperty("error").GetString() ?? "Помилка рушія"));
        }
        foreach (var (id, waiting) in pending)
            if (waiting.Owner == p && pending.TryRemove(id, out var job))
                job.Done.TrySetException(new EngineException("Рушій несподівано зупинився. Спробуйте ще раз."));
    }

    async Task<JsonElement> Send(Dictionary<string, object> msg, Action<int, int>? progress, CancellationToken cancel)
    {
        int id = Interlocked.Increment(ref lastId);
        msg["id"] = id;
        var done = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id] = new(done, progress, process!);
        if (!Write(msg) && pending.TryRemove(id, out _)) throw new EngineException("Рушій несподівано зупинився. Спробуйте ще раз.");
        using var stop = cancel.Register(() => Write(new() { ["cmd"] = "cancel", ["target"] = id, ["id"] = 0 }));
        return await done.Task;
    }

    bool Write(Dictionary<string, object> msg)
    {
        var input = process!.StandardInput;
        lock (this)
        {
            try { input.WriteLine(JsonSerializer.Serialize(msg)); input.Flush(); return true; }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { return false; }
        }
    }

    async Task<JsonElement> Call(Dictionary<string, object> msg, Action<int, int>? progress = null, CancellationToken cancel = default)
    {
        await Ensure();
        return await Send(msg, progress, cancel);
    }

    public Task WarmUp() => Call(new() { ["cmd"] = "warm" });

    public async Task<(string Text, List<(int Start, int End)> Doubts)> Mark(string text, IReadOnlyCollection<string> words, IReadOnlyCollection<string> roles, Action<int, int> progress, CancellationToken cancel)
    {
        var r = await Call(new() { ["cmd"] = "mark", ["text"] = text, ["words"] = words, ["roles"] = roles }, progress, cancel);
        return (r.GetProperty("text").GetString()!,
            r.GetProperty("doubts").EnumerateArray().Select(d => (d[0].GetInt32(), d[1].GetInt32())).ToList());
    }

    public async Task<List<Part>> Speak(Speech s, string output, Action<int, int>? progress = null, CancellationToken cancel = default)
    {
        var msg = new Dictionary<string, object>
        {
            ["cmd"] = "speak", ["text"] = s.Text, ["voice"] = s.Voice.Name, ["vector"] = s.Voice.Vector ?? "", ["speed"] = s.Speed,
            ["sentence_pause"] = s.SentencePause, ["paragraph_pause"] = s.ParagraphPause, ["out"] = output,
            ["roles"] = s.Roles.Select(r => new { name = r.Key, voice = r.Value.Name, vector = r.Value.Vector ?? "" }).ToList(),
            ["words"] = s.Words, ["manners"] = s.Manners,
        };
        if (s.Music is not null) msg["music"] = new { file = s.Music, below = s.MusicBelow };
        if (s.Cache is not null) msg["cache"] = s.Cache;
        return (await Call(msg, progress, cancel)).GetProperty("parts").EnumerateArray()
            .Select(p => new Part(p[0].GetInt32(), p[1].GetInt32(), p[2].GetDouble(), p[3].GetDouble(), p[4].GetString()!)).ToList();
    }

    /// <summary>Чи має слово кілька наголосів із різним значенням. Такі слова не запам'ятовуємо.</summary>
    public async Task<bool> IsAmbiguous(string word) =>
        (await Call(new() { ["cmd"] = "word", ["text"] = word })).GetProperty("ambiguous").GetBoolean();

    /// <summary>Голос із запису: 256 чисел у base64.</summary>
    public async Task<string> Clone(string recording) =>
        (await Call(new() { ["cmd"] = "clone", ["src"] = recording })).GetProperty("vector").GetString()!;

    public Task Export(string source, string output) => Call(new() { ["cmd"] = "export", ["src"] = source, ["out"] = output });

    public void Dispose()
    {
        try
        {
            process?.StandardInput.Close();  // рушій завершується сам, коли вхід закрито
            if (process is not null && !process.WaitForExit(500)) process.Kill();
        }
        catch (Exception e) when (e is InvalidOperationException or IOException) { }
        process?.Dispose();
    }
}
