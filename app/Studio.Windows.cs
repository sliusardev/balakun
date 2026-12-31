using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace Balakun;

/// <summary>Власні та вбудовані наголоси.</summary>
public class DictionaryWindow : Dialog
{
    readonly History history;
    readonly TextBox word;
    readonly WrapPanel variants = new() { Margin = new(0, 8, 0, 0) };
    readonly RadioButton own, builtIn;
    readonly ListBox list = new() { Height = 250 };
    readonly TextBlock note = new() { TextWrapping = TextWrapping.Wrap, Margin = new(2, 8, 0, 0) };

    public DictionaryWindow(History history) : base("Словник наголосів", 500)
    {
        this.history = history;
        note.Foreground = Res("Muted");
        Text("Наголос, який ви виправите в тексті, програма запам'ятає для всіх текстів. Тут можна додати слово наперед або прибрати зайве.", true);
        word = Field("Слово");
        word.Margin = new(0, 12, 0, 0);
        word.TextChanged += (_, _) => { ShowVariants(); Load(); };
        Body.Children.Add(word);
        Body.Children.Add(variants);

        RadioButton Tab(string text)
        {
            var t = new RadioButton { Content = text, Style = (Style)Application.Current.FindResource("Segment"), GroupName = "Stresses" };
            t.Checked += (_, _) => Load();
            return t;
        }
        own = Tab("Мої");
        builtIn = Tab("Вбудовані");
        var tabs = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        tabs.Children.Add(own);
        tabs.Children.Add(builtIn);
        Body.Children.Add(new Border { Child = tabs, Background = Res("Hover"), CornerRadius = new(8), Padding = new(3), Margin = new(0, 14, 0, 8) });
        Body.Children.Add(Card(list));
        Body.Children.Add(note);
        var close = Button("Закрити", Close);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new(0, 14, 0, 0);
        Body.Children.Add(close);
        ShowVariants();
        own.IsChecked = true;
        Loaded += (_, _) => word.Focus();
    }

    void ShowVariants()
    {
        variants.Children.Clear();
        var typed = word.Text.Trim();
        var options = typed.Length > 0 && StressText.WordAt(typed, 0) is (0, var end) && end == typed.Length ? StressText.Variants(typed) : [];
        variants.Children.Add(new TextBlock
        {
            Text = typed.Length == 0 ? "Напишіть слово, щоб знайти його або додати." : options.Count > 1 ? "Де наголос?" : options.Count == 1 ? "У цьому слові один склад, наголос очевидний." : "Напишіть одне слово українськими літерами.",
            Foreground = Res("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new(2, 0, 10, 6),
        });
        if (options.Count < 2) return;
        foreach (var v in options)
        {
            var b = Button(v, () => Add(v));
            b.Margin = new(0, 0, 6, 6);
            b.FontSize = 16;
            variants.Children.Add(b);
        }
    }

    void Add(string stressed)
    {
        history.SetStress(stressed);
        word.Clear();
        own.IsChecked = true;
        Load();
        // Людина додала його сама, тож не забороняємо, лише попереджаємо
        note.Text = Stresses.HasMeanings(stressed)
            ? $"«{StressText.Strip(stressed)}» буває з різним наголосом і різним значенням. Тепер воно всюди читатиметься як «{stressed}»."
            : $"Запам'ятано: «{stressed}».";
        word.Focus();
    }

    void Load()
    {
        if (own is null || builtIn is null || history is null) return;
        var mine = history.Stresses();
        own.Content = $"Мої ({mine.Count})";
        builtIn.Content = $"Вбудовані ({Stresses.BuiltIn.Count})";
        var find = StressText.Strip(Stresses.Normal(word.Text.Trim()));
        var shown = (own.IsChecked == true ? mine : Stresses.BuiltIn).Where(w => StressText.Strip(w).Contains(find)).ToList();
        list.Items.Clear();
        foreach (var w in shown)
        {
            var row = new DockPanel();
            if (own.IsChecked == true)
            {
                var delete = new Button { Content = "✕", Padding = new(7, 3, 7, 3), FontSize = 12, ToolTip = "Забути цей наголос" };
                System.Windows.Automation.AutomationProperties.SetName(delete, "Забути: " + w);
                delete.Click += (_, _) => { history.DeleteStress(w); Load(); note.Text = $"Забуто: «{w}»."; };
                DockPanel.SetDock(delete, Dock.Right);
                row.Children.Add(delete);
            }
            row.Children.Add(new TextBlock { Text = w, FontSize = 16, FontFamily = new("Segoe UI"), VerticalAlignment = VerticalAlignment.Center });
            list.Items.Add(new ListBoxItem { Content = row });
        }
        note.Text = shown.Count > 0 ? (own.IsChecked == true ? "Ваші наголоси важливіші за вбудовані." : "Слова, у яких часто помиляються. Щоб змінити наголос, додайте слово до своїх.")
            : find.Length > 0 ? "Такого слова у списку немає." : "Поки порожньо. Виправте наголос у тексті або додайте слово вгорі.";
    }
}

/// <summary>Кому з героїв який голос.</summary>
public class RolesWindow : Dialog
{
    const string Narrator = "Голос оповідача", Plain = "Не роль, читати як текст";
    readonly MainWindow main;
    readonly StackPanel rows = new();
    readonly TextBlock empty;

    public RolesWindow(MainWindow main) : base("Ролі", 620)
    {
        this.main = main;
        Owner = main;
        Text("Кожен герой може говорити своїм голосом: у казці, діалозі чи уроці. Решту тексту читає оповідач, тобто голос, вибраний у головному вікні.", true);

        var selected = main.SelectedText;
        if (selected.Any(char.IsLetterOrDigit))
        {
            Text("Хто говорить виділене?", top: 16).FontWeight = FontWeights.SemiBold;
            var line = selected.ReplaceLineEndings(" ").Trim();
            Text("«" + (line.Length > 110 ? line[..110] + "…" : line) + "»", true, 4);
            var name = Field("Ім'я героя", 220);
            name.MaxLength = 40;
            name.Margin = new(0, 0, 8, 0);
            void Mark(string who)
            {
                if (Roles.Key(who.Replace("{", "").Replace("}", "").Replace(":", "")).Length == 0) { name.Focus(); return; }
                main.MarkRole(who);
                Close();
                new RolesWindow(main).ShowDialog();
            }
            name.KeyDown += (_, e) => { if (e.Key == Key.Enter) Mark(name.Text); };
            Row(8, name, Button("Позначити", () => Mark(name.Text)));
            var known = new WrapPanel { Margin = new(0, 8, 0, 0) };
            foreach (var r in main.FoundRoles.Where(r => r.Marked || main.RoleVoice(r.Key) is not null).Take(12))
            {
                var b = Button(r.Name, () => Mark(r.Name));
                b.Margin = new(0, 0, 6, 6);
                known.Children.Add(b);
            }
            Body.Children.Add(known);
            Loaded += (_, _) => name.Focus();
        }

        Text("Герої в цьому тексті", top: 16).FontWeight = FontWeights.SemiBold;
        empty = Text("Поки нікого. Виділіть репліку в тексті й відкрийте це вікно знову. Або пишіть ім'я перед реплікою, з нового рядка:\n\nВовк: Хто-хто в рукавичці живе?\nМишка: Я, мишка-шкряботушка!\n\nІмена вголос не читаються.", true, 6);
        var auto = Button("Підібрати голоси", Auto);
        Body.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(0, 6, 0, 0) });
        var bottom = new DockPanel { Margin = new(0, 16, 0, 0) };
        var done = Button("Готово", Close);
        done.Style = (Style)Application.Current.FindResource("Primary");
        done.Padding = new(18, 8, 18, 8);
        done.Margin = new(0);
        done.HorizontalAlignment = HorizontalAlignment.Right;
        auto.ToolTip = "Дати різні голоси тим, хто їх ще не має";
        DockPanel.SetDock(auto, Dock.Left);
        bottom.Children.Add(auto);
        bottom.Children.Add(done);
        Body.Children.Add(bottom);
        Load();
        auto.IsEnabled = rows.Children.Count > 0;
    }

    void Load()
    {
        rows.Children.Clear();
        foreach (var role in main.FoundRoles)
        {
            var row = new DockPanel { Margin = new(0, 0, 6, 6) };
            row.Children.Add(new TextBlock { Text = role.Name, Width = 150, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = Times(role.Count), Width = 86, Foreground = Res("Muted"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            var box = new ComboBox { MaxDropDownHeight = 320 };
            System.Windows.Automation.AutomationProperties.SetName(box, "Голос: " + role.Name);
            if (!role.Marked) box.Items.Add(Plain);
            box.Items.Add(Narrator);
            foreach (var v in main.AllVoices) box.Items.Add((v.Favorite ? "★ " : "") + v.Name.Replace(" · ", ", "));
            int skip = box.Items.Count - main.AllVoices.Count;
            var now = main.RoleVoice(role.Key);
            int at = main.AllVoices.FindIndex(v => v.Name == now);
            box.SelectedIndex = at >= 0 ? skip + at : now is not null || role.Marked ? skip - 1 : 0;
            var play = new Button { Content = "проба", Padding = new(9, 3, 9, 3), FontSize = 12, Margin = new(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsEnabled = at >= 0 };
            System.Windows.Automation.AutomationProperties.SetName(play, "Проба голосу: " + role.Name);
            play.Click += async (_, _) => { play.IsEnabled = false; await main.PlaySample(main.AllVoices[box.SelectedIndex - skip]); play.IsEnabled = box.SelectedIndex >= skip; };
            box.SelectionChanged += (_, _) =>
            {
                play.IsEnabled = box.SelectedIndex >= skip;
                main.SetRole(role.Key, box.SelectedIndex >= skip ? main.AllVoices[box.SelectedIndex - skip].Name : (string)box.SelectedItem == Narrator ? "" : null);
            };
            DockPanel.SetDock(play, Dock.Right);
            row.Children.Add(play);
            row.Children.Add(box);
            rows.Children.Add(row);
        }
        empty.Visibility = rows.Children.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    static string Times(int n) => $"{n} " + (n % 100 is >= 11 and <= 14 ? "реплік" : (n % 10) switch { 1 => "репліка", 2 or 3 or 4 => "репліки", _ => "реплік" });

    void Auto() { main.AssignVoices(); Load(); }
}

/// <summary>Озвучує книжку: кожен розділ окремим файлом.</summary>
public class ChaptersWindow : Dialog
{
    readonly MainWindow main;
    readonly List<Chapter> chapters;
    readonly List<CheckBox> boxes = [];
    readonly TextBlock status;
    readonly ProgressBar bar = new() { Margin = new(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    readonly Button start, open, close;
    readonly StackPanel list = new();
    CancellationTokenSource? work;
    string? folder;

    public ChaptersWindow(MainWindow main, string text) : base("Розділи", 560)
    {
        this.main = main;
        Owner = main;
        chapters = Chapters.Split(text);
        Text(chapters.Count > 1
            ? "Програма озвучить кожен розділ і збереже його окремим файлом MP3. Довга книжка триває довго, але вже готові розділи не пропадуть, навіть якщо зупинити."
            : "Текст короткий, тож розділ лише один. Щоб поділити текст самостійно, почніть рядок зі слова «Розділ» або зі знака #.", true);
        foreach (var c in chapters)
        {
            var row = new DockPanel();
            var time = new TextBlock { Text = Length(c.Text), Foreground = Res("Muted"), Margin = new(12, 0, 6, 0) };
            DockPanel.SetDock(time, Dock.Right);
            row.Children.Add(time);
            row.Children.Add(new TextBlock { Text = c.Title, TextTrimming = TextTrimming.CharacterEllipsis });
            var box = new CheckBox { Content = row, IsChecked = true, Margin = new(6, 5, 6, 5), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            System.Windows.Automation.AutomationProperties.SetName(box, c.Title);
            box.Click += (_, _) => Refresh();
            boxes.Add(box);
            list.Children.Add(box);
        }
        Body.Children.Add(Card(new ScrollViewer { Content = list, MaxHeight = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, 12));
        status = Text("", true, 12);
        Body.Children.Add(bar);
        start = Button("Вибрати папку й озвучити", Start);
        start.Style = (Style)Application.Current.FindResource("Primary");
        start.Padding = new(16, 8, 16, 8);
        open = Button("Відкрити папку", () => Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder! } })?.Dispose());
        open.Visibility = Visibility.Collapsed;
        close = Button("Закрити", Close);
        Row(14, start, open, close);
        Refresh();
    }

    // Приблизно 14 символів за секунду
    string Length(string text)
    {
        int minutes = (int)Math.Ceiling(text.Length / 14.0 / main.SpeedNow / 60);
        return minutes <= 1 ? "до хвилини" : $"≈ {minutes} хв";
    }

    void Refresh()
    {
        bool busy = work is not null;
        start.Content = busy ? "Зупинити" : "Вибрати папку й озвучити";
        start.IsEnabled = busy || boxes.Any(b => b.IsChecked == true);
        list.IsEnabled = close.IsEnabled = !busy;
        bar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (!busy && folder is null) status.Text = $"Вибрано: {boxes.Count(b => b.IsChecked == true)} з {boxes.Count}. Голос, стиль, ролі й музика такі, як у головному вікні.";
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (work is not null) { e.Cancel = true; work.Cancel(); }
        base.OnClosing(e);
    }

    async void Start()
    {
        if (work is not null) { work.Cancel(); status.Text = "Зупиняю…"; return; }
        var dialog = new OpenFolderDialog { Title = "Куди зберегти розділи" };
        if (dialog.ShowDialog(this) == true) await Voice(dialog.FolderName);
    }

    internal async Task Voice(string target)
    {
        folder = target;
        var todo = Enumerable.Range(0, chapters.Count).Where(i => boxes[i].IsChecked == true)
            .Select(i => (Index: i, File: Path.Combine(target, Chapters.FileName(i + 1, chapters.Count, chapters[i].Title) + ".mp3"))).ToList();
        int ready = todo.Count(t => File.Exists(t.File));
        if (ready > 0)
        {
            int answer = Ask.Choose(this, $"У цій папці вже є озвучені розділи: {ready} з {todo.Count}. Лишити їх і озвучити тільки решту?", "Лишити готові", "Озвучити все заново", "Скасувати");
            if (answer is -1 or 2) return;
            if (answer == 0) todo.RemoveAll(t => File.Exists(t.File));
        }
        work = new();
        Refresh();
        int done = 0;
        string? problem = null;
        try
        {
            foreach (var (i, file) in todo)
            {
                var label = $"Озвучую розділ {done + 1} з {todo.Count}: {chapters[i].Title}";
                status.Text = label;
                var before = done;
                await main.VoiceChapter(chapters[i].Text, file, (n, total) => Dispatcher.BeginInvoke(() =>
                {
                    if (work is null) return;
                    bar.Maximum = todo.Count;
                    bar.Value = before + (double)n / Math.Max(1, total);
                }), work.Token);
                boxes[i].IsChecked = false;
                done++;
            }
        }
        catch (OperationCanceledException) { problem = "Зупинено."; }
        catch (Exception e) when (e is EngineException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { problem = Errors.Text(e); }
        work.Dispose();
        work = null;
        Refresh();
        open.Visibility = done > 0 || ready > 0 ? Visibility.Visible : Visibility.Collapsed;
        status.Text = problem is null ? $"Готово. Озвучено розділів: {done}." : $"{problem} Готових розділів: {done} з {todo.Count}. Позначеними лишилися ті, яких ще немає.";
    }
}
