using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using NAudio.Wave;
using Path = System.IO.Path;

namespace Balakun;

// Ролі, власні наголоси, окремі речення, розділи й музика
public partial class MainWindow
{
    const string NoMusic = "", OwnMusic = "*";
    static readonly TimeSpan Latency = TimeSpan.FromMilliseconds(200);  // стільки звуку ще чекає в буфері

    Dictionary<string, string> roleVoices = [];
    Dictionary<string, Dictionary<string, double>> manners = [];
    string? music;
    List<Part> parts = [];
    Part? shown;
    double? stopAt;
    bool askedRoles;

    // --- налаштування тексту ----------------------------------------------------------

    Extra ExtraNow => new(new(roleVoices.OrderBy(r => r.Key)), new(manners.OrderBy(m => m.Key)), music, music is null ? 6 : MusicLevel.Value);

    void UseExtra(string? json)
    {
        var e = Extra.Read(json);
        roleVoices = e.Roles;
        manners = e.Manners;
        askedRoles = false;
        ForgetParts();
        MusicLevel.Value = e.MusicLevel;
        ShowMusic(e.Music);
        ShowRoles();
    }

    void ForgetParts()
    {
        parts = [];
        shown = null;
        ResayPopup.IsOpen = false;
        DrawHighlight();
        UpdateResay();
    }

    Voice VoiceOrNarrator(string? name) => voices.FirstOrDefault(v => v.Name == name) ?? SelectedVoice;

    /// <summary>Текст разом з усім, що вибрано у вікні.</summary>
    Speech SpeechFor(string text) => new(text, SelectedVoice, Speed.Value, Pauses.Sentence, Pauses.Paragraph)
    {
        Roles = roleVoices.ToDictionary(r => r.Key, r => VoiceOrNarrator(r.Value)),
        Words = history.Stresses(),
        Manners = manners,
        Music = music is null ? null : Track.PathOf(music),
        MusicBelow = 32 - 2 * MusicLevel.Value,
    };

    // --- ролі -----------------------------------------------------------------------------

    internal List<Voice> AllVoices => [.. voices.OrderByDescending(v => v.Vector is not null).ThenByDescending(v => v.Favorite)];
    internal List<Roles.Found> FoundRoles => Roles.Find(Editor.Text);
    internal string? RoleVoice(string key) => roleVoices.GetValueOrDefault(key);
    internal string SelectedText => Editor.SelectedText;
    internal double SpeedNow => Speed.Value;

    /// <summary>null: це не роль. Порожній рядок: роль, яку читає оповідач.</summary>
    internal void SetRole(string key, string? voice)
    {
        if (voice is null) roleVoices.Remove(key); else roleVoices[key] = voice;
        ShowRoles();
        UpdateSaveState();
    }

    void ShowRoles()
    {
        int n = Editor.Text.Length == 0 ? 0 : FoundRoles.Count(r => r.Marked || roleVoices.ContainsKey(r.Key));
        RolesButton.Content = n > 0 ? $"Ролі ({n})" : "Ролі";
    }

    internal void MarkRole(string name)
    {
        if (Editor.SelectionLength == 0) return;
        var key = Roles.Key(name);
        Editor.SelectedText = Roles.Mark(Editor.SelectedText, name);
        roleVoices.TryAdd(key, "");
        ShowRoles();
        UpdateSaveState();
    }

    /// <summary>Дає різні голоси тим, хто їх ще не має: чергує жіночі, чоловічі та юнацькі.</summary>
    internal void AssignVoices()
    {
        var used = roleVoices.Values.Append(SelectedVoice.Name).ToHashSet();
        var groups = voices.Where(v => v.Vector is null).GroupBy(v => v.Group).Select(g => g.OrderByDescending(v => v.Favorite).ToList()).ToList();
        var free = Enumerable.Range(0, groups.Max(g => g.Count)).SelectMany(i => groups.Where(g => i < g.Count).Select(g => g[i])).Where(v => !used.Contains(v.Name)).ToList();
        int next = 0;
        var found = FoundRoles;
        bool dialogue = Roles.LooksLikeDialogue(found);
        foreach (var r in found.Where(r => (r.Marked || roleVoices.ContainsKey(r.Key) || dialogue && r.Name.Split(' ').Length <= 3) && string.IsNullOrEmpty(RoleVoice(r.Key))))
            if (next < free.Count) roleVoices[r.Key] = free[next++].Name;
        ShowRoles();
        UpdateSaveState();
    }

    void Roles_Click(object sender, RoutedEventArgs e)
    {
        if (work is not null) return;
        askedRoles = true;
        new RolesWindow(this).ShowDialog();
    }

    /// <summary>Чи можна озвучувати. Один раз питає про імена перед репліками, бо їх інакше буде прочитано вголос.</summary>
    bool RolesSettled()
    {
        var found = FoundRoles;
        if (askedRoles || roleVoices.Count > 0 || !Roles.LooksLikeDialogue(found)) return true;
        askedRoles = true;
        var names = string.Join(", ", found.Where(f => f.Marked || f.Name.Split(' ').Length <= 3).Take(6).Select(f => f.Name));
        int answer = Ask.Choose(this, $"Схоже, у тексті говорять різні герої: {names}. Дати їм окремі голоси?\n\nЯкщо ні, усе прочитає один голос, разом з іменами.", "Вибрати голоси", "Один голос");
        if (answer == 0) { AssignVoices(); new RolesWindow(this).ShowDialog(); }
        return answer != -1;
    }

    // --- власні наголоси -----------------------------------------------------------------

    void Dictionary_Click(object sender, RoutedEventArgs e) => new DictionaryWindow(history) { Owner = this }.ShowDialog();

    /// <summary>Запам'ятовує виправлений наголос для всіх текстів і ставить його в решті таких слів цього тексту.</summary>
    internal async Task Remember(string stressed)
    {
        var plain = StressText.Strip(stressed);
        try
        {
            if (Stresses.HasMeanings(plain) || await engine.IsAmbiguous(plain))
            {
                UpdateHint($"Наголос змінено лише тут, бо «{plain}» буває різним. Щоб він діяв усюди, додайте слово в «Мої наголоси».");
                return;
            }
        }
        catch (Exception e) when (e is EngineException or IOException or UnauthorizedAccessException or Win32Exception) { return; }
        history.SetStress(stressed);
        int same = 0;
        if (work is null)
        {
            var (caret, scroll) = (Editor.CaretIndex, Editor.VerticalOffset);
            Editor.BeginChange();
            foreach (var (start, end, word) in Stresses.Places(Editor.Text, stressed))
            {
                Editor.Select(start, end - start);
                Editor.SelectedText = word;
                if (start < caret) caret += word.Length - (end - start);
                same++;
            }
            Editor.EndChange();
            if (same > 0) { Editor.Select(Math.Min(caret, Editor.Text.Length), 0); Editor.ScrollToVerticalOffset(scroll); }
        }
        UpdateHint($"Запам'ятав: «{Stresses.Normal(stressed)}» читатиметься так у всіх текстах." + (same > 0 ? $" Тут виправлено ще {same}." : ""));
    }

    // --- озвучення й окремі речення -----------------------------------------------------------

    /// <summary>Озвучує текст із поля. Незмінені речення рушій бере готовими.</summary>
    async Task Say(Action<int, int> progress, CancellationToken token)
    {
        TrimCache();
        var file = Path.Combine(Paths.Temp, $"voice-{++audioNumber}.wav");
        var speech = SpeechFor(Editor.Text) with { Cache = Sentences };
        List<Part> said;
        try { said = await engine.Speak(speech, file, progress, token); }
        catch { try { File.Delete(file); } catch (IOException) { } throw; }
        player.Close();
        if (audioFile is not null) try { File.Delete(audioFile); } catch (IOException) { }
        audioFile = file;
        audioTitle = StressText.Title(speech.Text);
        parts = said;
        shown = null;
        player.Open(file);
        Position.Maximum = Math.Max(0.1, player.Duration.TotalSeconds);
        ShowTime();
    }

    static string Sentences => Path.Combine(Paths.Temp, "sentences");

    /// <summary>Готові речення займають місце на диску, тож найдавніші прибираємо.</summary>
    static void TrimCache()
    {
        if (!Directory.Exists(Sentences)) return;
        var files = new DirectoryInfo(Sentences).GetFiles().OrderByDescending(f => f.LastWriteTimeUtc).ToList();
        long total = 0;
        foreach (var f in files)
            if ((total += f.Length) > 600_000_000) try { f.Delete(); } catch (IOException) { }
    }

    Part? PartAt(int index) => parts.FirstOrDefault(p => index >= p.Start && index <= p.End);

    void Editor_SelectionChanged(object sender, RoutedEventArgs e) => UpdateResay();

    void UpdateResay()
    {
        if (ResayButton is null) return;
        ResayButton.Visibility = work is null && audioFile is not null && PartAt(Editor.SelectionStart) is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    static readonly (string Name, string Key, double Step, double Low, double High)[] Ways =
    [
        ("Жвавіше", "lively", 1.3, 0.35, 2), ("Спокійніше", "lively", 1 / 1.3, 0.35, 2),
        ("Повільніше", "speed", 0.88, 0.6, 1.5), ("Швидше", "speed", 1 / 0.88, 0.6, 1.5),
        ("Вищим голосом", "pitch", 1.07, 0.8, 1.25), ("Нижчим голосом", "pitch", 1 / 1.07, 0.8, 1.25),
    ];

    void Resay_Click(object sender, RoutedEventArgs e)
    {
        if (work is not null || PartAt(Editor.SelectionStart) is not { } part) return;
        if (playing) Play_Click(this, new());
        ShowResay(part);
        Dispatcher.BeginInvoke(() => ResayPopup.IsOpen = true, DispatcherPriority.Input);
    }

    void ShowResay(Part part)
    {
        shown = part;
        DrawHighlight();
        ResayText.Text = StressText.Strip(Editor.Text[part.Start..Math.Min(part.End, Editor.Text.Length)]);
        ResayOptions.Children.Clear();
        void Option(string name, Action click)
        {
            var b = new Button { Content = name, Margin = new(0, 0, 6, 6) };
            b.Click += (_, _) => click();
            ResayOptions.Children.Add(b);
        }
        if (part.Edited) Option("Прочитати з виправленнями", () => _ = Resay(part, _ => { }));
        else Option("Слухати", () => PlayPart(part));
        foreach (var w in Ways)
            Option(w.Name, () => _ = Resay(part, m => m[w.Key] = Math.Clamp(m.GetValueOrDefault(w.Key, 1) * w.Step, w.Low, w.High)));
        var now = manners.GetValueOrDefault(part.Key);
        if (now is not null) Option("Як спочатку", () => _ = Resay(part, m => m.Clear()));
        ResayState.Text = now is null ? "Решта тексту лишиться без змін." : "Це речення вже змінено. Можна натискати кілька разів, щоб підсилити.";
    }

    /// <summary>Переозвучує одне речення і програє лише його.</summary>
    internal async Task Resay(Part part, Action<Dictionary<string, double>> change)
    {
        if (work is not null) return;
        StopPlayer();
        ResayPopup.IsOpen = false;
        int at = part.Start;
        await Busy("Переозвучую речення", async (progress, token) =>
        {
            // Після правок у речення новий ключ, тож спершу дізнаємося його
            if (part.Edited) { await Say(progress, token); part = PartAt(at) ?? throw new EngineException("Цього речення в тексті вже немає."); }
            var before = manners.GetValueOrDefault(part.Key);
            var manner = before is null ? [] : new Dictionary<string, double>(before);
            change(manner);
            foreach (var k in manner.Where(m => Math.Abs(m.Value - 1) < 0.01).Select(m => m.Key).ToList()) manner.Remove(k);
            if (manner.Count > 0) manners[part.Key] = manner; else manners.Remove(part.Key);
            try { await Say(progress, token); }
            catch { if (before is null) manners.Remove(part.Key); else manners[part.Key] = before; throw; }
            if (currentId is not null) SaveCurrent();
            part = PartAt(at) ?? part;
            PlayPart(part);
        });
        UpdateResay();
        if (PartAt(at) is { } now && ResayButton.IsVisible) { ShowResay(now); ResayPopup.IsOpen = true; }
    }

    void PlayPart(Part part)
    {
        if (audioFile is null) return;
        sample.Stop();
        try
        {
            player.Position = TimeSpan.FromSeconds(part.From);
            stopAt = part.To + 0.15;
            shown = part;
            player.Play();
            SetPlaying(true);
        }
        catch (IOException x) { SetPlaying(false); ShowProblem(x); }
    }

    /// <summary>Щотаку годинника: показує речення, яке звучить, і зупиняє там, де просили.</summary>
    void FollowPlayer()
    {
        if (playing && stopAt is { } end && player.Position.TotalSeconds >= end)
        {
            player.Pause();
            stopAt = null;
            SetPlaying(false);
        }
        var now = (player.Position - (playing ? Latency : default)).TotalSeconds;
        var part = player.Position == default ? null : parts.LastOrDefault(p => p.From <= now + 0.05);
        if (part == shown || ResayPopup.IsOpen && !playing) return;
        shown = part;
        if (part is not null && playing && part.End <= Editor.Text.Length)
        {
            int line = Editor.GetLineIndexFromCharacterIndex(part.Start), last = Editor.GetLineIndexFromCharacterIndex(part.End);
            if (line >= 0 && (line < Editor.GetFirstVisibleLineIndex() || last > Editor.GetLastVisibleLineIndex())) Editor.ScrollToLine(line);
        }
        DrawHighlight();
    }

    void DrawHighlight()
    {
        Highlight.Children.Clear();
        if (shown is null || !Editor.IsLoaded || shown.End > Editor.Text.Length) return;
        int first = Editor.GetFirstVisibleLineIndex(), last = Editor.GetLastVisibleLineIndex();
        if (first < 0 || last < 0) return;
        for (int i = Math.Max(first, Editor.GetLineIndexFromCharacterIndex(shown.Start)); i <= last; i++)
        {
            int from = Editor.GetCharacterIndexFromLineIndex(i);
            if (from >= shown.End) break;
            int to = Math.Min(shown.End, from + Editor.GetLineLength(i));
            from = Math.Max(from, shown.Start);
            while (to > from && char.IsWhiteSpace(Editor.Text[to - 1])) to--;
            if (to <= from) continue;
            Rect a = Editor.GetRectFromCharacterIndex(from), b = Editor.GetRectFromCharacterIndex(to - 1, true);
            if (a.IsEmpty || b.IsEmpty || b.Right <= a.Left) continue;
            var box = new Rectangle { Width = b.Right - a.Left + 6, Height = a.Height + 2, RadiusX = 4, RadiusY = 4, Fill = (Brush)FindResource("AccentSoft") };
            Canvas.SetLeft(box, a.Left - 3);
            Canvas.SetTop(box, a.Top - 1);
            Highlight.Children.Add(box);
        }
    }

    // --- розділи ------------------------------------------------------------------------------

    void Chapters_Click(object sender, RoutedEventArgs e)
    {
        if (work is not null) return;
        if (!HasText) { UpdateHint("Спершу додайте текст."); Editor.Focus(); return; }
        if (!RolesSettled()) return;
        StopPlayer();
        if (currentId is null || Changed) SaveCurrent();
        new ChaptersWindow(this, Editor.Text).ShowDialog();
    }

    internal async Task VoiceChapter(string text, string file, Action<int, int> progress, CancellationToken token)
    {
        if (!text.Any(char.IsLetterOrDigit)) return;
        var temp = Path.Combine(Paths.Temp, $"chapter-{Guid.NewGuid():N}.wav");
        var ready = file + ".part.mp3";
        try
        {
            await engine.Speak(SpeechFor(text), temp, progress, token);
            // Недописаний файл не має виглядати готовим розділом
            await engine.Export(temp, ready);
            File.Move(ready, file, true);
        }
        finally { foreach (var f in new[] { temp, ready }) try { File.Delete(f); } catch (IOException) { } }
    }

    // --- музика ---------------------------------------------------------------------------------

    record MusicOption(string Id, string Title);

    void ShowMusic(string? id)
    {
        music = id;
        bool before = loading;
        loading = true;
        var options = new List<MusicOption> { new(NoMusic, "Без музики") };
        options.AddRange(Track.All.Select(t => new MusicOption(t.Id, t.Title)));
        if (id is not null && Path.IsPathRooted(id)) options.Add(new(id, Path.GetFileName(id)));
        options.Add(new(OwnMusic, "Вибрати свій файл…"));
        MusicChoice.ItemsSource = options;
        MusicChoice.SelectedItem = options.FirstOrDefault(o => o.Id == (id ?? NoMusic)) ?? options[0];
        if (MusicChoice.SelectedIndex == 0) music = null;
        MusicVolume.Visibility = MusicSample.Visibility = music is null ? Visibility.Collapsed : Visibility.Visible;
        loading = before;
        UpdateSaveState();
    }

    async void Music_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loading || MusicChoice.SelectedItem is not MusicOption o) return;
        sample.Stop();
        if (o.Id != OwnMusic) { ShowMusic(o.Id == NoMusic ? null : o.Id); return; }
        var dialog = new OpenFileDialog { Title = "Музика тлом", Filter = "Музика|*.mp3;*.wav;*.ogg;*.flac;*.m4a;*.aac;*.wma|Усі файли|*.*" };
        if (dialog.ShowDialog(this) != true) { ShowMusic(music); return; }
        await UseMusic(dialog.FileName);
    }

    /// <summary>Перевіряє власний файл і вибирає його. Чого рушій не читає, те перетворює Windows.</summary>
    internal async Task UseMusic(string path)
    {
        try
        {
            if (Path.GetExtension(path).ToLowerInvariant() is not (".mp3" or ".wav" or ".ogg" or ".flac"))
            {
                var folder = Path.Combine(Paths.Home, "music");
                Directory.CreateDirectory(folder);
                var wav = Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + ".wav");
                await Task.Run(() =>
                {
                    using var reader = new MediaFoundationReader(path);
                    WaveFileWriter.CreateWaveFile(wav, reader);
                });
                path = wav;
            }
            await engine.Export(path, Path.Combine(Paths.Temp, "music-check.wav"));
            ShowMusic(path);
        }
        catch (Exception x) when (x is EngineException or IOException or UnauthorizedAccessException or Win32Exception or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            ShowMusic(music);
            Ask.Tell(this, "Не вдалося прочитати цей файл. Спробуйте музику у форматі MP3 або WAV.");
        }
    }

    void MusicLevel_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateSaveState();

    async void MusicSample_Click(object sender, RoutedEventArgs e)
    {
        if (music is null) return;
        if (sample.IsPlaying) { sample.Stop(); return; }
        MusicSample.IsEnabled = false;
        try
        {
            var wav = Path.Combine(Paths.Temp, "music-sample.wav");
            sample.Close();
            await engine.Export(Track.PathOf(music), wav);
            if (playing) Play_Click(this, new());
            sample.Open(wav);
            sample.Play();
        }
        catch (Exception x) when (x is EngineException or IOException or UnauthorizedAccessException or Win32Exception) { ShowProblem(x); }
        MusicSample.IsEnabled = true;
    }
}
