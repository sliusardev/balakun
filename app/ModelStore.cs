using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Balakun;

public record ModelFile(string Path, string Url, long Size, string Sha256);

/// <summary>Файли моделі: перевірка, завантаження з продовженням після обриву.</summary>
public class ModelStore(string folder, IReadOnlyList<ModelFile> files, HttpClient? client = null)
{
    static readonly HttpClient Shared = new() { Timeout = Timeout.InfiniteTimeSpan };
    readonly HttpClient http = client ?? Shared;

    public long TotalSize => files.Sum(f => f.Size);

    public static ModelStore Default() => FromList("models.json");

    /// <summary>Частина для власного голосу. Її завантажують, лише коли вона потрібна.</summary>
    public static ModelStore Clone() => FromList("clone-model.json");

    static ModelStore FromList(string name)
    {
        using var s = typeof(ModelStore).Assembly.GetManifestResourceStream(name)!;
        var list = JsonSerializer.Deserialize<List<ModelFile>>(s, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        return new ModelStore(Paths.Models, list);
    }

    string Full(ModelFile f) => Path.Combine(folder, f.Path.Replace('/', Path.DirectorySeparatorChar));

    // Файл отримує своє ім'я лише після перевірки суми, тож розміру тут досить
    bool Ready(ModelFile f) => new FileInfo(Full(f)) is { Exists: true } i && i.Length == f.Size;

    public bool IsInstalled => files.All(Ready);

    public async Task DownloadAsync(IProgress<long> progress, CancellationToken cancel)
    {
        Directory.CreateDirectory(folder);
        long done = files.Where(Ready).Sum(f => f.Size);
        long partial = files.Where(f => !Ready(f)).Sum(f => new FileInfo(Full(f) + ".part") is { Exists: true } p ? p.Length : 0);
        var free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace;
        var need = TotalSize - done - partial;
        if (free < need + 200_000_000)
            throw new IOException($"Замало місця на диску: потрібно {(need + 200_000_000) / 1_000_000} МБ, вільно {free / 1_000_000} МБ.");

        foreach (var file in files.Where(f => !Ready(f)).ToList())
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    await DownloadFile(file, n => progress.Report(done + n), cancel);
                    break;
                }
                catch (Exception e) when (attempt < 4 && !cancel.IsCancellationRequested
                    && e is (HttpRequestException or IOException or InvalidDataException or OperationCanceledException))
                {
                    await Task.Delay(TimeSpan.FromSeconds(attempt * 2), cancel);
                }
            }
            done += file.Size;
            progress.Report(done);
        }
    }

    async Task DownloadFile(ModelFile file, Action<long> report, CancellationToken cancel)
    {
        var target = Full(file);
        var part = target + ".part";
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        long have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have > file.Size) { File.Delete(part); have = 0; }

        if (have < file.Size)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, file.Url);
            if (have > 0) request.Headers.Range = new RangeHeaderValue(have, null);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
            response.EnsureSuccessStatusCode();
            if (response.StatusCode != HttpStatusCode.PartialContent) have = 0;
            await using var input = await response.Content.ReadAsStreamAsync(cancel);
            await using var output = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write);
            var buffer = new byte[1 << 17];
            while (true)
            {
                // Мережа, що замовкла на хвилину, рахується обривом
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                idle.CancelAfter(TimeSpan.FromSeconds(60));
                int n = await input.ReadAsync(buffer, idle.Token);
                if (n == 0) break;
                await output.WriteAsync(buffer.AsMemory(0, n), cancel);
                have += n;
                report(have);
            }
        }
        if (have < file.Size) throw new IOException("З'єднання обірвалося.");

        await using (var check = File.OpenRead(part))
        {
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(check, cancel));
            if (!hash.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                check.Close();
                File.Delete(part);
                throw new InvalidDataException("Файл моделі завантажився з помилкою.");
            }
        }
        File.Move(part, target, true);
    }
}
