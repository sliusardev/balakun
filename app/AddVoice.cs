using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Balakun;

/// <summary>Власний голос: запис із мікрофона або файлу, назва, готово.</summary>
public class AddVoiceWindow : Dialog
{
    // Різні інтонації в одному записі: рівна розповідь, питання, оклик, лагідність, перелік
    static readonly (string How, string Text)[] ToRead =
    [
        ("Спокійно", "Уночі випав сніг, і в нашому місті стало зовсім тихо."),
        ("Запитай", "А ти чуєш, як він рипить під ногами?"),
        ("Радісно", "Ого, яка краса! Ходімо швидше надвір!"),
        ("Лагідно", "Не поспішай, сонечко, я на тебе почекаю."),
        ("Перелічи", "Візьми шапку, рукавички, шарф і застебни верхній ґудзик."),
        ("Серйозно", "Потяг до Києва вирушає о сьомій двадцять із третьої колії."),
        ("Замріяно", "Шкода лише, що зима колись минає…"),
    ];
    static readonly TimeSpan Longest = TimeSpan.FromSeconds(45);
    // Ці формати рушій читає сам, решту розкодовує Windows
    static readonly string[] Direct = [".wav", ".mp3", ".flac", ".ogg"];

    readonly MainWindow main;
    readonly ModelStore store = ModelStore.Clone();
    readonly Player player = new();
    readonly CancellationTokenSource closing = new();
    readonly TextBlock status, message;
    readonly TextBox name;
    readonly CheckBox consent;
    readonly Button record, choose, listen, create;
    // Перевірка підставляє сюди готовий звук замість мікрофона
    internal Func<int> MicrophoneCount = () => WaveInEvent.DeviceCount;
    internal Func<IWaveIn> NewMicrophone = () => new WaveInEvent { BufferMilliseconds = 100 };
    IWaveIn? microphone;
    WaveFileWriter? writer;
    string? recording;
    int number;
    bool busy;

    public AddVoiceWindow(MainWindow main) : base("Додати свій голос", 540)
    {
        this.main = main;
        if (main.IsVisible) Owner = main;

        Text("1. Запис голосу").FontWeight = FontWeights.SemiBold;
        Text("Потрібно від 15 до 30 секунд чистого мовлення без музики, шуму й інших голосів. Як звучить запис, так звучатиме й голос.", true, 4);
        record = Button("Записати з мікрофона", ToggleRecord);
        choose = Button("Вибрати файл", ChooseFile);
        listen = Button("Прослухати", Listen);
        listen.IsEnabled = false;
        Row(10, record, choose, listen);
        status = Text("", false, 8);
        status.Foreground = Res("Accent");
        Text("Для мікрофона: прочитайте вголос, щоразу з іншою інтонацією. Сірі підказки читати не треба.", true, 8).FontSize = 12;
        var lines = new Grid();
        lines.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        lines.ColumnDefinitions.Add(new());
        foreach (var (how, text) in ToRead)
        {
            int row = lines.RowDefinitions.Count;
            lines.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var hint = new TextBlock { Text = how, FontSize = 12, Foreground = Res("Muted"), Margin = new(0, 5, 14, 3) };
            var line = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new(0, 3, 0, 3) };
            Grid.SetRow(hint, row);
            Grid.SetRow(line, row);
            Grid.SetColumn(line, 1);
            lines.Children.Add(hint);
            lines.Children.Add(line);
        }
        Body.Children.Add(new Border
        {
            Background = Res("Card"), BorderBrush = Res("Line"), BorderThickness = new(1), CornerRadius = new(8), Padding = new(12, 9, 12, 9), Margin = new(0, 4, 0, 0),
            Child = lines,
        });

        Text("2. Назва голосу", top: 18).FontWeight = FontWeights.SemiBold;
        name = Field("Назва голосу");
        name.Margin = new(0, 6, 0, 0);
        name.MaxLength = 40;
        name.TextChanged += (_, _) => Refresh();
        Body.Children.Add(name);
        consent = new CheckBox
        {
            Margin = new(0, 16, 0, 0), VerticalContentAlignment = VerticalAlignment.Top,
            Content = new TextBlock { Text = "Це мій голос, або його власник дозволив так його використовувати", TextWrapping = TextWrapping.Wrap },
        };
        consent.Click += (_, _) => Refresh();
        Body.Children.Add(consent);

        create = Button(store.IsInstalled ? "Створити голос" : $"Завантажити {store.TotalSize / 1_000_000} МБ і створити голос", Create);
        create.Style = (Style)Application.Current.FindResource("Primary");
        Row(18, create, Button("Закрити", Close));
        message = Text(store.IsInstalled ? "" : "Для власного голосу потрібна ще одна частина моделі. Вона завантажується один раз.", true, 10);
        Refresh();
    }

    void Refresh()
    {
        bool recordingNow = microphone is not null;
        record.Content = recordingNow ? "Зупинити запис" : "Записати з мікрофона";
        record.IsEnabled = !busy;
        choose.IsEnabled = name.IsEnabled = consent.IsEnabled = !busy && !recordingNow;
        listen.IsEnabled = !busy && !recordingNow && recording is not null;
        create.IsEnabled = !busy && !recordingNow && recording is not null && name.Text.Trim().Length > 0 && consent.IsChecked == true;
    }

    void Say(string text, bool bad = false)
    {
        message.Text = text;
        message.Foreground = bad ? new SolidColorBrush(Color.FromRgb(0xA3, 0x34, 0x2B)) : Res("Muted");
    }

    string NewFile() => Path.Combine(Paths.Temp, $"recording-{++number}.wav");

    void ToggleRecord()
    {
        if (microphone is not null) { microphone.StopRecording(); return; }
        player.Close();
        Say("");
        if (MicrophoneCount() == 0) { Say("Мікрофон не знайдено. Під'єднайте його або виберіть готовий файл.", true); return; }
        var file = NewFile();
        try
        {
            var mic = NewMicrophone();
            mic.WaveFormat = new(44100, 16, 1);
            var output = new WaveFileWriter(file, mic.WaveFormat);
            // Звук приходить в окремому потоці, а вікно можна чіпати лише з його власного.
            // Буфер мікрофон використовує знову, тож беремо копію
            mic.DataAvailable += (_, a) =>
            {
                var data = a.Buffer.AsSpan(0, a.BytesRecorded).ToArray();
                Dispatcher.BeginInvoke(() => Record(mic, data));
            };
            mic.RecordingStopped += (_, a) => Dispatcher.BeginInvoke(() => Recorded(mic, file, a.Exception));
            writer = output;
            microphone = mic;
            mic.StartRecording();
            status.Text = "Записую…";
        }
        catch (Exception e) when (e is NAudio.MmException or IOException or InvalidOperationException)
        {
            writer?.Dispose();
            writer = null;
            microphone?.Dispose();
            microphone = null;
            Say("Не вдалося ввімкнути мікрофон. Перевірте, чи Windows дозволяє його програмам: Параметри, Конфіденційність, Мікрофон.", true);
        }
        Refresh();
    }

    void Record(IWaveIn mic, byte[] data)
    {
        if (writer is null || mic != microphone) return;
        writer.Write(data, 0, data.Length);
        int peak = 0;
        for (int i = 0; i + 1 < data.Length; i += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(data, i)));
        status.Text = $"Записую: {writer.TotalTime.TotalSeconds:0} с   {new string('▮', Math.Min(12, peak / 1500))}";
        if (writer.TotalTime > Longest) mic.StopRecording();
    }

    void Recorded(IWaveIn mic, string file, Exception? error)
    {
        if (mic != microphone) return;
        var length = writer?.TotalTime ?? default;
        writer?.Dispose();
        writer = null;
        microphone = null;
        mic.Dispose();
        if (error is not null)
        {
            Errors.Text(error);  // подробиці до журналу
            status.Text = "";
            Say("Запис перервався. Перевірте, чи мікрофон під'єднано, і спробуйте ще раз.", true);
        }
        else { recording = file; status.Text = $"Записано {length.TotalSeconds:0} с. Прослухайте, чи добре чути."; }
        Refresh();
    }

    void ChooseFile()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = "Запис голосу", Filter = "Аудіо й відео|*.wav;*.mp3;*.m4a;*.aac;*.ogg;*.flac;*.wma;*.mp4;*.mov;*.3gp|Усі файли|*.*" };
        if (d.ShowDialog(this) == true) _ = UseFile(d.FileName);
    }

    internal async Task UseFile(string path)
    {
        player.Close();
        Say("");
        busy = true;
        Refresh();
        try
        {
            var file = path;
            if (!Direct.Contains(Path.GetExtension(path).ToLowerInvariant()))
            {
                file = NewFile();
                await Task.Run(() =>
                {
                    using var reader = new MediaFoundationReader(path);
                    WaveFileWriter.CreateWaveFile16(file, new OffsetSampleProvider(reader.ToSampleProvider()) { Take = TimeSpan.FromMinutes(5) });
                });
            }
            recording = file;
            status.Text = "Вибрано: " + Path.GetFileName(path);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Say("Windows не змогла прочитати цей файл. Спробуйте WAV, MP3 або M4A.", true);
        }
        busy = false;
        Refresh();
    }

    void Listen()
    {
        try
        {
            player.Open(recording!);
            player.Play();
        }
        catch (IOException e) { Say(Errors.Text(e), true); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or FormatException or InvalidOperationException)
        {
            Say("Windows не вміє програвати цей файл, але голос із нього створити можна.");
        }
    }

    async void Create() => await CreateVoice();

    internal async Task CreateVoice()
    {
        var title = name.Text.Trim();
        if (main.HasVoice(title)) { Say("Голос із такою назвою вже є. Виберіть іншу.", true); return; }
        player.Stop();
        busy = true;
        Refresh();
        try
        {
            if (!store.IsInstalled)
            {
                Say("З'єднуюся…");
                var progress = new Progress<long>(n => { if (busy && !store.IsInstalled) Say($"Завантажую: {100 * n / store.TotalSize}%"); });
                await Task.Run(() => store.DownloadAsync(progress, closing.Token));
                create.Content = "Створити голос";
            }
            Say("Створюю голос…");
            var vector = await main.CloneVoice(recording!);
            if (closing.IsCancellationRequested) return;
            main.AddVoice(title, vector);
            busy = false;
            Close();
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception e) when (e is EngineException or IOException or InvalidDataException or UnauthorizedAccessException) { Say(Errors.Text(e), true); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { Say("Не вдалося завантажити. Перевірте інтернет і спробуйте ще раз, завантаження продовжиться.", true); }
        finally { busy = false; Refresh(); }
    }

    protected override void OnClosed(EventArgs e)
    {
        closing.Cancel();
        player.Close();
        microphone?.StopRecording();
        base.OnClosed(e);
    }
}
