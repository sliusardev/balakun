using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace Balakun;

public partial class MainWindow : Window
{
    const string DefaultVoice = "Жіноче сопрано · доросле · тепле";
    const string SampleText = "Привіт! Зараз я прочитаю тобі казку про маленького зайчика.";

    ModelStore store = ModelStore.Default();
    EngineClient engine = new();
    History history = new(Paths.Database);
    Task preparing = Task.CompletedTask;
    readonly Player player = new(), sample = new();
    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(100) };
    const string OwnGroup = "Власні";
    readonly System.Collections.ObjectModel.ObservableCollection<Voice> voices;

    List<(int Start, int End)> doubts = [];
    CancellationTokenSource? work, download;
    string? audioFile;
    string audioTitle = "";
    long? currentId;
    bool playing, movingSlider, loading, moving;
    int audioNumber, sampling;

    public MainWindow()
    {
        loading = true;
        InitializeComponent();
        Theme.Paint(this);
        using (var s = typeof(MainWindow).Assembly.GetManifestResourceStream("voices.json")!)
            voices = new(JsonSerializer.Deserialize<List<Voice>>(s, new JsonSerializerOptions(JsonSerializerDefaults.Web))!
                .OrderBy(v => v.Group switch { "Жіночі" => 0, "Чоловічі" => 1, _ => 2 }));
        LoadOwnVoices();
        var view = new ListCollectionView(voices);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Voice.Group)));
        VoiceList.ItemsSource = view;
        LoadFavorites();
        SelectVoice(DefaultVoice);

        player.Ended += () => { stopAt = null; SetPlaying(false); ShowTime(); };
        // У файлі піктограми кілька розмірів, беремо найбільший
        Logo.Source = System.Windows.Media.Imaging.BitmapDecoder.Create(new Uri("pack://application:,,,/Balakun;component/balakun.ico"),
            System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames.MaxBy(f => f.PixelWidth);
        clock.Tick += (_, _) => ShowTime();
        ShowMusic(null);
        loading = false;

        RefreshCategories();
        RefreshHistory();
        Style_Checked(this, new());
        UpdateHint();
        CheckModel();
    }

    // --- модель ---------------------------------------------------------------

    void CheckModel()
    {
        bool ready = store.IsInstalled;
        Setup.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
        Work.IsEnabled = ready;
        SetupText.Text = $"Її треба завантажити один раз, приблизно {store.TotalSize / 1_000_000} МБ. Далі програма працює без інтернету, а ваші тексти лишаються на цьому комп'ютері.";
        FolderText.Text = Paths.Home;
        FolderButton.Visibility = Paths.CanChange ? Visibility.Visible : Visibility.Collapsed;
        if (ready) preparing = Prepare();
    }

    async Task Prepare()
    {
        try { await engine.WarmUp(); }
        catch (Exception e) when (e is EngineException or IOException or UnauthorizedAccessException or Win32Exception) { ShowProblem(e); }
    }

    async void Download_Click(object sender, RoutedEventArgs e)
    {
        SetupError.Text = "";
        DownloadButton.Visibility = FolderRow.Visibility = Visibility.Collapsed;
        DownloadPanel.Visibility = Visibility.Visible;
        DownloadLabel.Text = "З'єднуюся…";
        download = new();
        var last = 0L;
        var progress = new Progress<long>(n =>
        {
            if (n < store.TotalSize && Math.Abs(n - last) < 500_000) return;
            last = n;
            DownloadProgress.Value = 100.0 * n / store.TotalSize;
            DownloadLabel.Text = $"{100 * n / store.TotalSize}%, {n / 1_000_000} з {store.TotalSize / 1_000_000} МБ";
        });
        try
        {
            var token = download.Token;
            await Task.Run(() => store.DownloadAsync(progress, token));
            CheckModel();
        }
        catch (OperationCanceledException) when (download.IsCancellationRequested)
        {
            SetupError.Text = "Завантаження зупинено. Наступного разу воно продовжиться з цього місця.";
        }
        catch (Exception x) when (x is IOException or System.Net.Http.HttpRequestException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException)
        {
            SetupError.Text = "Не вдалося завантажити модель. " + (x is IOException or InvalidDataException ? Errors.Text(x) : "Перевірте інтернет і натисніть кнопку ще раз.");
        }
        DownloadButton.Visibility = FolderRow.Visibility = Visibility.Visible;
        DownloadPanel.Visibility = Visibility.Collapsed;
    }

    void CancelDownload_Click(object sender, RoutedEventArgs e) => download?.Cancel();

    // --- папка з даними ----------------------------------------------------------

    /// <summary>Чому папку зараз не можна змінити, або null.</summary>
    string? BusyReason()
    {
        if (work is not null || sampling > 0 || moving) return "Зачекайте, доки програма закінчить роботу, і спробуйте ще раз.";
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var same = System.Diagnostics.Process.GetProcessesByName(me.ProcessName);
        foreach (var p in same) p.Dispose();
        return same.Length > 1 ? "Балакун відкрито двічі. Закрийте інше вікно програми і спробуйте ще раз." : null;
    }

    /// <summary>Питає нову папку і переносить туди дані. Повертає повідомлення для людини або null, якщо передумали.</summary>
    internal async Task<string?> ChangeFolder(Window owner, Action<string> status)
    {
        if (BusyReason() is { } reason) return reason;
        var dialog = new OpenFolderDialog { Title = "Де тримати модель і збережені тексти" };
        if (dialog.ShowDialog(owner) != true) return null;
        string target;
        try { target = DataFolder.Resolve(dialog.FolderName); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "Ця папка недоступна. Виберіть іншу."; }
        if (target.Equals(Path.TrimEndingDirectorySeparator(Paths.Home), StringComparison.OrdinalIgnoreCase)) return "Дані вже лежать у цій папці.";
        if (DataFolder.Problem(Paths.Home, target) is { } problem) return problem;
        if (DataFolder.IsSynced(target) && !Ask.Yes(owner, "Схоже, ця папка синхронізується з хмарою. Синхронізація може пошкодити збережені тексти. Усе одно вибрати її?", "Вибрати її")) return null;
        if (DataFolder.HasData(target) && !Ask.Yes(owner, $"У папці {target} уже є збережені тексти Балакуна. Перейти на них?\n\nПоточні тексти не зникнуть, вони лишаться в {Paths.Home}.", "Перейти")) return null;
        return await MoveTo(target, status);
    }

    internal async Task<string> MoveTo(string target, Action<string> status)
    {
        moving = true;
        var old = Paths.Home;
        bool adopt = DataFolder.HasData(target);
        try
        {
            if (Changed) SaveCurrent();
            status("Готуюся…");
            await preparing;
            StopPlayer();
            sample.Close();
            engine.Dispose();
            if (adopt) _ = new History(Path.Combine(target, "history.db")).Find();  // чи це справді наша база
            else
            {
                int last = -1;
                await Task.Run(() => DataFolder.Copy(old, target, p =>
                {
                    if (p == last) return;
                    last = p;
                    Dispatcher.BeginInvoke(() => status($"Переношу: {p}%"));
                }));
            }
            Paths.Use(target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            Reload();
            return "Папку не змінено, усі дані на старому місці. " + Errors.Text(e);
        }
        finally { moving = false; }
        if (adopt)
        {
            currentId = null;
            saved = null;
            doubts = [];
            Editor.Clear();
            UseExtra(null);
        }
        Reload();
        if (adopt) return "Готово. Відкрито тексти з вибраної папки.";
        return await Task.Run(() => DataFolder.Clean(old)) ? "Готово, усе перенесено." : $"Готово, усе перенесено. Частину старих файлів не вдалося прибрати, їх можна видалити самостійно: {old}";
    }

    void Reload()
    {
        store = ModelStore.Default();
        engine = new();
        history = new(Paths.Database);
        LoadOwnVoices();
        LoadFavorites();
        SelectVoice(SelectedVoice.Name);
        RefreshCategories();
        RefreshHistory();
        UpdateSaveState();
        CheckModel();
    }

    async void SetupFolder_Click(object sender, RoutedEventArgs e)
    {
        SetupError.Text = "";
        DownloadButton.IsEnabled = FolderButton.IsEnabled = false;
        var path = Paths.Home;
        var message = await ChangeFolder(this, s => FolderText.Text = s);
        FolderText.Text = Paths.Home;
        DownloadButton.IsEnabled = FolderButton.IsEnabled = true;
        if (path == Paths.Home && message is not null) SetupError.Text = message;
    }

    // --- озвучення --------------------------------------------------------------

    // Окреме поле, бо фільтр може сховати вибраний голос зі списку
    Voice SelectedVoice = null!;
    string StyleName => StyleTale.IsChecked == true ? "Розповідь" : "Звичайний";
    (double Sentence, double Paragraph) Pauses => StyleTale.IsChecked == true ? (0.35, 0.9) : (0.15, 0.5);

    void SelectVoice(string name)
    {
        SelectedVoice = voices.FirstOrDefault(v => v.Name == name) ?? voices.First(v => v.Name == DefaultVoice);
        if (!VoiceList.Items.Contains(SelectedVoice))
        {
            (SelectedVoice.Vector is null ? VoicesReady : VoicesOwn).IsChecked = true;
            VoiceKind.SelectedIndex = 0;
        }
        ShowSelectedVoice();
    }

    void ShowSelectedVoice()
    {
        VoiceChosen.Text = "Озвучує: " + SelectedVoice.Name.Replace(" · ", ", ");
        UpdateSaveState();
        if (!VoiceList.Items.Contains(SelectedVoice)) return;
        VoiceList.SelectedItem = SelectedVoice;
        VoiceList.ScrollIntoView(SelectedVoice);
    }

    void VoiceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (VoiceList.SelectedItem is not Voice voice || voice == SelectedVoice) return;
        SelectedVoice = voice;
        ShowSelectedVoice();
    }

    void LoadOwnVoices()
    {
        foreach (var v in voices.Where(v => v.Vector is not null).ToList()) voices.Remove(v);
        int i = 0;
        foreach (var (name, vector) in history.OwnVoices()) voices.Insert(i++, new(name, OwnGroup) { Vector = vector });
    }

    internal bool HasVoice(string name) => voices.Any(v => v.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));
    internal Task<string> CloneVoice(string recording) => engine.Clone(recording);

    /// <summary>Зберігає новий голос, вибирає його і дає послухати.</summary>
    internal void AddVoice(string name, string vector)
    {
        history.AddVoice(name, vector);
        var voice = new Voice(name, OwnGroup) { Vector = vector };
        voices.Insert(voices.Count(v => v.Vector is not null), voice);
        VoicesOwn.IsChecked = true;
        SelectVoice(name);
        FilterVoices();
        _ = PlaySample(voice);
    }

    void AddVoice_Click(object sender, RoutedEventArgs e)
    {
        if (work is not null) return;
        StopPlayer();
        new AddVoiceWindow(this).ShowDialog();
    }

    void DeleteVoice_Click(object sender, RoutedEventArgs e)
    {
        var voice = (Voice)((Button)sender).DataContext;
        if (Ask.Yes(this, $"Видалити голос «{voice.Name}»? Повернути його можна буде лише з нового запису.", "Видалити"))
            DeleteVoice(voice);
    }

    void DeleteVoice(Voice voice)
    {
        history.DeleteVoice(voice.Name);
        voices.Remove(voice);
        if (voice == SelectedVoice) SelectVoice(DefaultVoice);
        FilterVoices();
    }

    void LoadFavorites()
    {
        var names = history.FavoriteVoices();
        foreach (var v in voices) v.Favorite = names.Contains(v.Name);
        FilterVoices();
    }

    void Favorite_Click(object sender, RoutedEventArgs e)
    {
        var voice = (Voice)((Button)sender).DataContext;
        history.SetFavorite(voice.Name, !voice.Favorite);
        voice.Favorite = !voice.Favorite;
        // У списку вибраних голос без зірочки має одразу зникнути
        if (VoicesFavorite.IsChecked == true) FilterVoices();
    }

    void VoiceFilter_Changed(object sender, RoutedEventArgs e) => FilterVoices();

    void FilterVoices()
    {
        if (VoiceList?.ItemsSource is not ListCollectionView view) return;
        bool favorite = VoicesFavorite.IsChecked == true, own = VoicesOwn.IsChecked == true;
        var kind = VoiceKind.SelectedIndex > 0 ? (string)((ComboBoxItem)VoiceKind.SelectedItem).Content : null;
        view.Filter = o =>
        {
            var v = (Voice)o;
            return favorite ? v.Favorite : own ? v.Vector is not null : v.Vector is null && (kind is null || v.Group == kind);
        };
        VoiceKind.Visibility = favorite || own ? Visibility.Collapsed : Visibility.Visible;
        AddVoiceButton.Visibility = own ? Visibility.Visible : Visibility.Collapsed;
        FavoritesEmpty.Text = own ? "Тут будуть ваші голоси. Запишіть себе або додайте готовий запис." : "Поки порожньо. Натисніть зірочку біля голосу, і він з'явиться тут.";
        FavoritesEmpty.Visibility = VoiceList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (VoiceList.Items.Count > 0) VoiceList.ScrollIntoView(VoiceList.Items[0]);
        // Під час запуску голос ще не вибрано
        if (SelectedVoice is not null) ShowSelectedVoice();
    }

    async void Speak_Click(object sender, RoutedEventArgs e)
    {
        if (work is not null) { work.Cancel(); return; }
        if (!Editor.Text.Any(char.IsLetterOrDigit)) { UpdateHint("Спершу додайте текст."); Editor.Focus(); return; }
        if (!RolesSettled()) return;
        if (Editor.Text.Length > 60_000)
        {
            int answer = Ask.Choose(this, "Текст довгий, на годину звучання або більше. Краще озвучити його розділами: кожен буде окремим файлом, і готове не пропаде, якщо зупинити.", "Поділити на розділи", "Озвучити одним записом", "Скасувати");
            if (answer == 0) { Chapters_Click(this, new()); return; }
            if (answer != 1) return;
        }
        StopPlayer();
        if (currentId is null || Changed) SaveCurrent();
        await Busy("Озвучую", async (progress, token) =>
        {
            await Say(progress, token);
            PlayButton.IsEnabled = SaveButton.IsEnabled = Position.IsEnabled = true;
            player.Play();
            SetPlaying(true);
        });
    }

    async void Mark_Click(object sender, RoutedEventArgs e)
    {
        if (work is not null || Editor.Text.Trim().Length == 0) return;
        var source = Editor.Text;
        await Busy("Розставляю наголоси", async (progress, token) =>
        {
            var (text, found) = await engine.Mark(source, history.Stresses(), roleVoices.Keys, progress, token);
            // Заміна через виділення, щоб працювало Ctrl+Z
            Editor.SelectAll();
            Editor.SelectedText = text.Replace("\n", Environment.NewLine);
            Editor.Select(0, 0);
            Editor.ScrollToHome();
            doubts = found.Select(d => (ToEditor(text, d.Start), ToEditor(text, d.End))).ToList();
            DrawUnderlines();
            UpdateHint();
        });
    }

    // У полі кінець рядка займає два символи, а в рушія один
    static int ToEditor(string text, int index) => index + text.AsSpan(0, index).Count('\n') * (Environment.NewLine.Length - 1);

    async Task Busy(string label, Func<Action<int, int>, CancellationToken, Task> action)
    {
        work = new();
        SpeakButton.Content = "Скасувати";
        Tools.IsEnabled = TextCategory.IsEnabled = PlayButton.IsEnabled = SaveButton.IsEnabled = FileMenu.IsEnabled = DictionaryItem.IsEnabled = SaveTextButton.IsEnabled = false;
        Editor.IsReadOnly = true;
        PlayerBar.Visibility = Visibility.Collapsed;
        BusyBar.Visibility = Visibility.Visible;
        UpdateResay();
        BusyLabel.Text = label + "…";
        BusyProgress.IsIndeterminate = true;
        try
        {
            await action((done, total) => Dispatcher.BeginInvoke(() =>
            {
                BusyProgress.IsIndeterminate = false;
                BusyProgress.Maximum = total;
                BusyProgress.Value = done;
                BusyLabel.Text = $"{label}: {100 * done / Math.Max(1, total)}%";
            }), work.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is EngineException or IOException or UnauthorizedAccessException or Win32Exception) { ShowProblem(e); }
        finally
        {
            work = null;
            SpeakButton.Content = "Озвучити";
            Tools.IsEnabled = TextCategory.IsEnabled = FileMenu.IsEnabled = DictionaryItem.IsEnabled = true;
            UpdateSaveState();
            UpdateResay();
            PlayButton.IsEnabled = SaveButton.IsEnabled = Position.IsEnabled = audioFile is not null;
            Editor.IsReadOnly = false;
            PlayerBar.Visibility = Visibility.Visible;
            BusyBar.Visibility = Visibility.Collapsed;
        }
    }

    void ShowProblem(Exception e) => Ask.Tell(this, Errors.Text(e));

    async void Sample_Click(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        button.IsEnabled = false;
        await PlaySample((Voice)button.DataContext);
        button.IsEnabled = true;
    }

    internal async Task PlaySample(Voice voice)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(voice.Name + voice.Vector + SampleText)))[..16];
        var file = Path.Combine(Paths.Previews, key + ".wav");
        sampling++;
        try
        {
            Directory.CreateDirectory(Paths.Previews);
            if (!File.Exists(file))
            {
                if (work is not null) UpdateHint("Проба зазвучить, коли закінчиться озвучення.");
                var temp = Path.Combine(Paths.Temp, Guid.NewGuid() + ".wav");
                await engine.Speak(new(SampleText, voice), temp);
                File.Move(temp, file, true);
            }
            if (playing) Play_Click(this, new());
            sample.Open(file);
            sample.Play();
        }
        catch (Exception x) when (x is EngineException or IOException or UnauthorizedAccessException or Win32Exception) { ShowProblem(x); }
        finally { sampling--; }
    }

    async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (audioFile is null) return;
        var dialog = new SaveFileDialog { FileName = StressText.SafeFileName(audioTitle), Filter = "MP3 (*.mp3)|*.mp3|WAV без стиснення (*.wav)|*.wav", Title = "Зберегти аудіо" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            await engine.Export(audioFile, dialog.FileName);
            UpdateHint("Збережено: " + dialog.FileName);
        }
        catch (Exception x) when (x is EngineException or IOException or UnauthorizedAccessException or Win32Exception) { ShowProblem(x); }
    }

    // --- програвач ----------------------------------------------------------------

    void Play_Click(object sender, RoutedEventArgs e)
    {
        if (audioFile is null) return;
        sample.Stop();
        stopAt = null;
        try
        {
            if (playing) player.Pause(); else player.Play();
            SetPlaying(!playing);
        }
        catch (IOException x) { SetPlaying(false); ShowProblem(x); }
    }

    void StopPlayer() { stopAt = null; player.Stop(); sample.Stop(); SetPlaying(false); ShowTime(); }

    void SetPlaying(bool on)
    {
        playing = on;
        PlayButton.Content = on ? "Пауза" : "Слухати";
        clock.IsEnabled = on;
    }

    void ShowTime()
    {
        movingSlider = true;
        Position.Value = player.Position.TotalSeconds;
        movingSlider = false;
        TimeLabel.Text = $"{player.Position:m\\:ss} з {TimeSpan.FromSeconds(Position.Maximum):m\\:ss}";
        FollowPlayer();
    }

    void Position_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (movingSlider || audioFile is null) return;
        stopAt = null;
        player.Position = TimeSpan.FromSeconds(e.NewValue);
        ShowTime();
    }

    // --- стиль і швидкість -----------------------------------------------------------

    void Style_Checked(object sender, RoutedEventArgs e)
    {
        if (Speed is null || StyleHint is null || StyleTale is null) return;
        bool tale = StyleTale.IsChecked == true;
        StyleHint.Text = tale ? "Неспішно, з довшими паузами: казка, оповідання, спогади" : "Звичайний темп і паузи";
        if (!loading) Speed.Value = tale ? 0.9 : 1.0;
        UpdateSaveState();
    }

    void Speed_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SpeedLabel is not null) SpeedLabel.Text = e.NewValue.ToString("0.00");
        UpdateSaveState();
    }

    // --- текст і наголоси --------------------------------------------------------------

    void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Тексти (*.txt, *.md, *.docx)|*.txt;*.md;*.docx|Усі файли|*.*" };
        if (dialog.ShowDialog(this) == true) LoadFile(dialog.FileName);
    }

    void LoadFile(string path)
    {
        try
        {
            var text = TextFiles.Read(path);
            NewText();
            Editor.Text = text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException) { ShowProblem(new IOException("Не вдалося відкрити файл. " + (e is System.Xml.XmlException ? "Його вміст пошкоджено." : Errors.Text(e)))); }
    }

    void Editor_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    void Editor_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files || work is not null) return;
        e.Handled = true;
        LoadFile(files[0]);
    }

    void Editor_TextChanged(object sender, TextChangedEventArgs e)
    {
        foreach (var c in e.Changes)
        {
            doubts = StressText.Shift(doubts, c.Offset, c.RemovedLength, c.AddedLength);
            Part.Shift(parts, c.Offset, c.RemovedLength, c.AddedLength);
        }
        ResayPopup.IsOpen = false;
        if (shown is not null && !parts.Contains(shown)) shown = null;
        Placeholder.Visibility = Editor.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        StressPopup.IsOpen = false;
        Dispatcher.BeginInvoke(DrawUnderlines, DispatcherPriority.Loaded);
        UpdateHint();
        ShowRoles();
        UpdateResay();
        UpdateSaveState();
    }

    void Editor_ScrollChanged(object sender, ScrollChangedEventArgs e) => DrawUnderlines();
    void Editor_SizeChanged(object sender, SizeChangedEventArgs e) => DrawUnderlines();

    void DrawUnderlines()
    {
        DrawHighlight();
        Underlines.Children.Clear();
        if (doubts.Count == 0 || !Editor.IsLoaded) return;
        int first = Editor.GetFirstVisibleLineIndex(), last = Editor.GetLastVisibleLineIndex();
        if (first < 0 || last < 0) return;
        int from = Editor.GetCharacterIndexFromLineIndex(first);
        int to = Editor.GetCharacterIndexFromLineIndex(last) + Editor.GetLineLength(last);
        foreach (var (s, e) in doubts.Where(d => d.End > from && d.Start < to && d.End <= Editor.Text.Length))
        {
            Rect a = Editor.GetRectFromCharacterIndex(s), b = Editor.GetRectFromCharacterIndex(e - 1, true);
            if (a.IsEmpty || b.IsEmpty || b.Right <= a.Left) continue;
            Underlines.Children.Add(new Line
            {
                X1 = a.Left, X2 = b.Right, Y1 = a.Bottom - 1, Y2 = a.Bottom - 1,
                Stroke = new SolidColorBrush(Color.FromRgb(0xC9, 0x7A, 0x12)), StrokeThickness = 2, StrokeDashArray = [2, 1.5],
            });
        }
    }

    void Editor_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (Editor.SelectionLength > 0 || work is not null) return;
        ShowStress(Editor.GetCharacterIndexFromPoint(e.GetPosition(Editor), false));
    }

    /// <summary>Права кнопка миші ставить курсор на слово, щоб меню стосувалося саме його.</summary>
    void Editor_RightDown(object sender, MouseButtonEventArgs e)
    {
        int i = Editor.GetCharacterIndexFromPoint(e.GetPosition(Editor), true);
        if (i < 0 || i >= Editor.SelectionStart && i < Editor.SelectionStart + Editor.SelectionLength) return;
        Editor.Focus();
        Editor.Select(i, 0);
    }

    void Editor_MenuOpening(object sender, ContextMenuEventArgs e)
    {
        StressItem.IsEnabled = work is null && StressText.WordAt(Editor.Text, Editor.SelectionStart) is var (start, end) && StressText.Variants(Editor.Text[start..end]).Count > 1;
        ResayItem.IsEnabled = ResayButton.IsVisible;
    }

    void ChangeStress_Click(object sender, RoutedEventArgs e) => ShowStress(Editor.SelectionStart, true);

    internal void ShowStress(int i, bool asked = false)
    {
        if (StressText.WordAt(Editor.Text, i) is not var (start, end)) return;
        var word = Editor.Text[start..end];
        // Доки наголоси не розставлено, клацання лише ставить курсор
        if (!asked && !Editor.Text.Contains(StressText.Acute)) return;
        var variants = StressText.Variants(word);
        if (variants.Count < 2) return;
        StressOptions.Children.Clear();
        foreach (var variant in variants)
        {
            object content = variant;
            if (Stresses.Meaning(variant) is { } meaning)
            {
                var both = new StackPanel();
                both.Children.Add(new TextBlock { Text = variant });
                both.Children.Add(new TextBlock { Text = meaning, FontSize = 12, Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, MaxWidth = 170 });
                content = both;
            }
            var button = new Button { Content = content, FontSize = 17, Margin = new(0, 0, 6, 6), FontFamily = Editor.FontFamily };
            if (variant == word) { button.Background = (Brush)FindResource("AccentSoft"); button.BorderBrush = (Brush)FindResource("Accent"); }
            button.Click += (_, _) => SetStress(start, end, variant);
            StressOptions.Children.Add(button);
        }
        var r = Editor.GetRectFromCharacterIndex(start);
        StressPopup.HorizontalOffset = r.Left;
        StressPopup.VerticalOffset = r.Bottom + 6;
        // Відкриваємо після обробки клацання, інакше воно ж одразу закриє вікно
        Dispatcher.BeginInvoke(() => StressPopup.IsOpen = true, DispatcherPriority.Input);
    }

    void SetStress(int start, int end, string word)
    {
        StressPopup.IsOpen = false;
        bool changed = Editor.Text[start..end] != word;
        if (changed)
        {
            var scroll = Editor.VerticalOffset;
            Editor.Select(start, end - start);
            Editor.SelectedText = word;
            Editor.Select(start + word.Length, 0);
            Editor.ScrollToVerticalOffset(scroll);
        }
        else doubts.RemoveAll(d => d.Start < end && d.End > start);
        DrawUnderlines();
        UpdateHint();
        Editor.Focus();
        if (changed) _ = Remember(word);
    }

    void UpdateHint(string? message = null)
    {
        if (Hint is null) return;
        Hint.Text = message ?? (doubts.Count > 0
            ? $"Перевірте підкреслені слова ({doubts.Count}). Клацніть на слово, щоб змінити наголос."
            : Editor.Text.Contains(StressText.Acute) ? "Клацніть на слово, щоб змінити наголос."
            : "Наголоси ставляться самі. Щоб побачити й виправити їх, натисніть «Розставити наголоси».");
    }

    // --- збережені тексти й категорії --------------------------------------------------------------

    record Option(long? Id, string Name);

    long? CurrentCategory => (TextCategory.SelectedItem as Option)?.Id;

    // Що саме лежить у збережених. Дата збереження міняється, лише коли є зміни
    (string Text, string Voice, string Style, double Speed, string? Extra)? saved;
    DateTime savedAt;

    (string, string, string, double, string?) State => (Editor.Text, SelectedVoice.Name, StyleName, Speed.Value, ExtraNow.Write());
    bool HasText => Editor.Text.Any(char.IsLetterOrDigit);
    bool Changed => HasText && saved != State;

    void SaveCurrent()
    {
        currentId = history.Save(currentId, Editor.Text, SelectedVoice.Name, StyleName, Speed.Value, CurrentCategory, ExtraNow.Write());
        saved = State;
        savedAt = DateTime.Now;
        RefreshHistory();
        UpdateSaveState();
    }

    void UpdateSaveState()
    {
        if (loading || SaveState is null || SaveTextButton is null) return;
        bool can = currentId is null ? HasText : Changed;
        SaveTextButton.IsEnabled = can && work is null;
        SaveTextButton.Content = currentId is null ? "Додати до збережених" : "Зберегти зміни";
        SaveTextButton.Visibility = can ? Visibility.Visible : Visibility.Collapsed;
        SaveState.Text = !HasText ? "" : currentId is null ? "Не збережено" : can ? "Є незбережені зміни" : "Збережено " + SavedText.When(savedAt);
    }

    void SaveText_Click(object sender, RoutedEventArgs e) => SaveCurrent();

    void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && HistoryPage.IsVisible) { e.Handled = true; ShowHistory(false); }
        else if (ShortcutFor(e.Key, Keyboard.Modifiers) is { } run)
        {
            e.Handled = true;
            if (Work.IsVisible) run();
        }
    }

    /// <summary>Ті самі клавіші, що написано в меню.</summary>
    Action? ShortcutFor(Key key, ModifierKeys modifiers) => (key, modifiers) switch
    {
        (Key.N, ModifierKeys.Control) => () => { if (work is null) New_Click(this, new()); },
        (Key.O, ModifierKeys.Control) => () => { if (work is null) Open_Click(this, new()); },
        (Key.H, ModifierKeys.Control) => () => { if (work is null) ShowHistory(true); },
        (Key.S, ModifierKeys.Control) => () => { if (SaveTextButton.IsEnabled) SaveCurrent(); },
        (Key.S, ModifierKeys.Control | ModifierKeys.Shift) => () => { if (SaveButton.IsEnabled) Save_Click(this, new()); },
        (Key.D, ModifierKeys.Control) => () => { if (work is null) Dictionary_Click(this, new()); },
        (Key.OemComma, ModifierKeys.Control) => () => Settings_Click(this, new()),
        (Key.Enter, ModifierKeys.Control) => () => { if (work is null && SpeakButton.IsEnabled) Speak_Click(this, new()); },
        _ => null,
    };

    void FileMenu_Opened(object sender, RoutedEventArgs e)
    {
        SaveTextItem.Header = SaveTextButton.Content;
        SaveTextItem.IsEnabled = SaveTextButton.IsEnabled;
        SaveAudioItem.IsEnabled = SaveButton.IsEnabled;
        ChaptersItem.IsEnabled = HasText;
    }

    void New_Click(object sender, RoutedEventArgs e) { NewText(); Editor.Focus(); }

    void NewText()
    {
        // Незбережений текст не губимо: він теж іде до збережених
        if (Changed) SaveCurrent();
        currentId = null;
        saved = null;
        doubts = [];
        Editor.Clear();
        UseExtra(null);
        UpdateSaveState();
    }

    void RefreshCategories()
    {
        var (filter, text) = ((CategoryFilter.SelectedItem as Option)?.Id, CurrentCategory);
        var all = history.Categories().Select(c => new Option(c.Id, c.Name)).ToList();
        loading = true;
        CategoryFilter.ItemsSource = new[] { new Option(null, "Усі тексти"), new Option(0, "Без категорії") }.Concat(all).ToList();
        TextCategory.ItemsSource = new[] { new Option(null, "Без категорії") }.Concat(all).ToList();
        CategoryFilter.SelectedItem = CategoryFilter.Items.Cast<Option>().FirstOrDefault(o => o.Id == filter) ?? CategoryFilter.Items[0];
        TextCategory.SelectedItem = TextCategory.Items.Cast<Option>().FirstOrDefault(o => o.Id == text) ?? TextCategory.Items[0];
        loading = false;
    }

    void RefreshHistory()
    {
        var list = history.Find(Search.Text, (CategoryFilter.SelectedItem as Option)?.Id);
        loading = true;
        HistoryList.ItemsSource = list;
        HistoryList.SelectedItem = list.FirstOrDefault(t => t.Id == viewed?.Id);
        loading = false;
        HistoryEmpty.Text = list.Count > 0 ? "" : Search.Text.Length > 0 ? "Нічого не знайдено." : "Тут з'являться тексти, які ви озвучите або додасте кнопкою «Додати до збережених».";
    }

    void Filter_Changed(object sender, RoutedEventArgs e) { if (!loading) RefreshHistory(); }

    void OpenSaved(SavedText t)
    {
        if (t.Id != currentId)
        {
            if (Changed) SaveCurrent();
            currentId = null;
            doubts = [];
            Editor.Text = t.Text;
            UseExtra(t.Extra);
            SelectVoice(t.Voice);
            (t.Style == "Розповідь" ? StyleTale : StyleNormal).IsChecked = true;
            Speed.Value = t.Speed;
            loading = true;
            TextCategory.SelectedItem = TextCategory.Items.Cast<Option>().FirstOrDefault(o => o.Id == t.CategoryId) ?? TextCategory.Items[0];
            loading = false;
            currentId = t.Id;
            saved = State;
            savedAt = t.Updated;
            UpdateHint();
            UpdateSaveState();
        }
        ShowHistory(false);
    }

    // --- перегляд збереженого тексту. Те, що зараз у роботі, він не чіпає ---

    SavedText? viewed;

    void View(SavedText? t)
    {
        viewed = t;
        Viewer.Visibility = t is null ? Visibility.Collapsed : Visibility.Visible;
        ViewerColumn.Width = t is null ? new GridLength(0) : new GridLength(1.2, GridUnitType.Star);
        loading = true;
        HistoryList.SelectedItem = HistoryList.Items.Cast<SavedText>().FirstOrDefault(x => x.Id == t?.Id);
        loading = false;
        if (t is null) return;
        ViewerTitle.Text = t.Title;
        ViewerDetails.Text = t.Subtitle + "\n" + t.Details;
        ViewerText.Text = t.Text;
        ViewerText.ScrollToHome();
        bool same = t.Id == currentId;
        WorkSavedButton.Content = same ? "Повернутися до цього тексту" : "Почати працювати з цим текстом";
        ViewerNote.Text = same ? "Цей текст зараз у роботі."
            : Changed ? "Текст, над яким ви зараз працюєте, спершу збережеться сам." : "";
    }

    void HistoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!loading && HistoryList.SelectedItem is SavedText t) View(t);
    }

    void ViewSaved_Click(object sender, RoutedEventArgs e) => View((SavedText)((Button)sender).DataContext);

    void ViewerText_SelectionChanged(object sender, RoutedEventArgs e) =>
        CopySavedButton.Content = ViewerText.SelectionLength > 0 ? "Скопіювати виділене" : "Скопіювати";

    void CopySaved_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(ViewerText.SelectionLength > 0 ? ViewerText.SelectedText : ViewerText.Text);
            ViewerNote.Text = "Скопійовано. Стрілка вгорі поверне до вашого тексту.";
        }
        catch (System.Runtime.InteropServices.COMException) { ViewerNote.Text = "Буфер обміну зайнятий, спробуйте ще раз."; }
    }

    void WorkSaved_Click(object sender, RoutedEventArgs e) { if (viewed is { } t) OpenSaved(t); }

    void DeleteSaved_Click(object sender, RoutedEventArgs e) => DeleteSaved((SavedText)((Button)sender).DataContext);

    void DeleteSaved(SavedText t)
    {
        if (!Ask.Yes(this, $"Видалити зі збережених «{t.Title}»?", "Видалити")) return;
        history.Delete(t.Id);
        if (t.Id == currentId) currentId = null;
        if (t.Id == viewed?.Id) View(null);
        RefreshHistory();
        UpdateSaveState();
    }

    void TextCategory_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loading || currentId is null) return;
        history.SetCategory(currentId.Value, CurrentCategory);
        RefreshHistory();
    }

    void HistoryMenu_Opened(object sender, RoutedEventArgs e)
    {
        var menu = (ContextMenu)sender;
        menu.Items.Clear();
        // Меню стосується рядка під курсором, а він міг бути не вибраний
        var under = (HistoryList.InputHitTest(Mouse.GetPosition(HistoryList)) as FrameworkElement)?.DataContext as SavedText;
        if ((under ?? HistoryList.SelectedItem as SavedText) is not { } t) { menu.IsOpen = false; return; }
        var move = new MenuItem { Header = "Перемістити в категорію" };
        foreach (Option o in TextCategory.Items)
        {
            var item = new MenuItem { Header = o.Name, IsChecked = o.Id == t.CategoryId };
            item.Click += (_, _) =>
            {
                history.SetCategory(t.Id, o.Id);
                if (viewed?.Id == t.Id) viewed = viewed with { CategoryId = o.Id, CategoryName = o.Id is null ? null : o.Name };
                if (t.Id == currentId) { loading = true; TextCategory.SelectedItem = o; loading = false; }
                RefreshHistory();
            };
            move.Items.Add(item);
        }
        var delete = new MenuItem { Header = "Видалити" };
        delete.Click += (_, _) => DeleteSaved(t);
        menu.Items.Add(move);
        menu.Items.Add(delete);
    }

    void Categories_Click(object sender, RoutedEventArgs e)
    {
        new CategoriesWindow(history) { Owner = this }.ShowDialog();
        RefreshCategories();
        RefreshHistory();
    }

    void History_Click(object sender, RoutedEventArgs e) => ShowHistory(true);
    void Back_Click(object sender, RoutedEventArgs e) => ShowHistory(false);

    void ShowHistory(bool show)
    {
        if (show) { View(null); RefreshHistory(); }
        HistoryPage.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Work.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        if (show) Search.Focus(); else Editor.Focus();
    }

    void Settings_Click(object sender, RoutedEventArgs e) => new SettingsWindow(this).ShowDialog();

    protected override void OnClosing(CancelEventArgs e)
    {
        // Перенесення триває кілька секунд, переривати його не можна
        if (moving) { e.Cancel = true; return; }
        try { if (Changed) SaveCurrent(); }
        catch (Exception x) when (x is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        {
            if (!Ask.Yes(this, "Не вдалося зберегти текст. Закрити програму без збереження?\n\n" + Errors.Text(x), "Закрити")) { e.Cancel = true; return; }
        }
        Hide();
        download?.Cancel();
        work?.Cancel();
        player.Close();
        sample.Close();
        engine.Dispose();
        base.OnClosing(e);
    }
}
