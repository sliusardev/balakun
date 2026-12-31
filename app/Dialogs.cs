using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Balakun;

/// <summary>Смуга заголовка в кольорі програми. Windows 10 цього не вміє й лишає звичайну.</summary>
public static class Theme
{
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    public static void Paint(Window window) => window.SourceInitialized += (_, _) =>
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        void Set(int attribute, string brush)
        {
            var c = ((SolidColorBrush)Application.Current.FindResource(brush)).Color;
            int value = c.R | c.G << 8 | c.B << 16;
            _ = DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));
        }
        Set(35, "Bg");    // тло заголовка
        Set(36, "Ink");   // текст заголовка
        Set(34, "Line");  // рамка вікна
    };
}

public abstract class Dialog : Window
{
    protected readonly StackPanel Body = new() { Margin = new(22) };

    protected Dialog(string title, double width)
    {
        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Res("Bg");
        Foreground = Res("Ink");
        FontFamily = new("Segoe UI Variable Text, Segoe UI");
        FontSize = 14;
        Content = Body;
        UseLayoutRounding = true;
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Balakun;component/balakun.ico"));
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Theme.Paint(this);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    protected static Brush Res(string name) => (Brush)Application.Current.FindResource(name);

    protected TextBlock Text(string text, bool muted = false, double top = 0)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new(0, top, 0, 0) };
        if (muted) t.Foreground = Res("Muted");
        Body.Children.Add(t);
        return t;
    }

    protected static Button Button(string text, Action click)
    {
        var b = new Button { Content = text, Margin = new(0, 0, 8, 0) };
        b.Click += (_, _) => click();
        return b;
    }

    protected static TextBox Field(string label, double width = double.NaN)
    {
        var field = new TextBox { Style = (Style)Application.Current.FindResource("Field"), Width = width };
        System.Windows.Automation.AutomationProperties.SetName(field, label);
        return field;
    }

    protected static Border Card(UIElement child, double top = 0) => new()
    {
        Child = child, Background = Res("Card"), BorderBrush = Res("Line"), BorderThickness = new(1), CornerRadius = new(8), Padding = new(6), Margin = new(0, top, 0, 0),
    };

    protected void Row(double top, params UIElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, top, 0, 0) };
        foreach (var i in items) row.Children.Add(i);
        Body.Children.Add(row);
    }
}

/// <summary>Повідомлення й запитання програми замість стандартних вікон Windows.</summary>
public class Ask : Dialog
{
    int chosen = -1;

    Ask(Window? owner, string text, int safe, string[] buttons) : base("Балакун", 460)
    {
        if (owner is { IsVisible: true }) Owner = owner; else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (Owner is null) ShowInTaskbar = true;
        Text(text).LineHeight = 21;
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 16, -8, 0) };
        for (int i = 0; i < buttons.Length; i++)
        {
            int n = i;
            var button = Button(buttons[i], () => { chosen = n; Close(); });
            button.Margin = new(0, 6, 8, 0);
            button.MinWidth = 84;
            if (i == 0) { button.Style = (Style)Application.Current.FindResource("Primary"); button.Padding = new(16, 8, 16, 8); }
            // Enter натискає те, що нічого не зіпсує
            if (i == safe) { button.IsDefault = true; Loaded += (_, _) => button.Focus(); }
            row.Children.Add(button);
        }
        Body.Children.Add(row);
    }

    /// <summary>Номер натиснутої кнопки або -1, якщо вікно закрили.</summary>
    public static int Choose(Window? owner, string text, params string[] buttons)
    {
        var ask = new Ask(owner, text, buttons.Length - 1, buttons);
        ask.ShowDialog();
        return ask.chosen;
    }

    public static bool Yes(Window? owner, string text, string yes, string no = "Скасувати") => Choose(owner, text, yes, no) == 0;
    public static void Tell(Window? owner, string text) => Choose(owner, text, "Зрозуміло");
}

public class CategoriesWindow : Dialog
{
    public CategoriesWindow(History history) : base("Категорії", 420)
    {
        var list = new ListBox { Height = 220, DisplayMemberPath = nameof(Category.Name) };
        var name = Field("Назва категорії", 220);
        name.Margin = new(0, 0, 8, 0);
        var note = new TextBlock { Foreground = Res("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new(0, 10, 0, 0) };
        void Load() => list.ItemsSource = history.Categories();
        void Add()
        {
            if (name.Text.Trim().Length == 0) { note.Text = "Напишіть назву категорії."; name.Focus(); return; }
            history.AddCategory(name.Text);
            name.Clear();
            note.Text = "";
            Load();
        }
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) Add(); };
        list.SelectionChanged += (_, _) => { if (list.SelectedItem is Category c) name.Text = c.Name; };

        Body.Children.Add(new Border { Child = list, Background = Res("Card"), BorderBrush = Res("Line"), BorderThickness = new(1), CornerRadius = new(8), Padding = new(6) });
        Row(14, name, Button("Додати", Add));
        Row(10, Button("Перейменувати", () =>
        {
            if (list.SelectedItem is not Category c) { note.Text = "Спершу виберіть категорію у списку."; return; }
            note.Text = history.RenameCategory(c.Id, name.Text) ? "" : "Така категорія вже є або назва порожня.";
            Load();
        }), Button("Видалити", () =>
        {
            if (list.SelectedItem is not Category c) { note.Text = "Спершу виберіть категорію у списку."; return; }
            if (!Ask.Yes(this, $"Видалити категорію «{c.Name}»? Її тексти лишаться у збережених без категорії.", "Видалити")) return;
            history.DeleteCategory(c.Id);
            name.Clear();
            Load();
        }));
        Body.Children.Add(note);
        Load();
        Loaded += (_, _) => name.Focus();
    }
}

public class SettingsWindow : Dialog
{
    static string Guide()
    {
        using var r = new StreamReader(typeof(SettingsWindow).Assembly.GetManifestResourceStream("rozmitka.md")!);
        return r.ReadToEnd();
    }

    bool moving;

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (moving) e.Cancel = true;
        base.OnClosing(e);
    }

    public SettingsWindow(MainWindow main) : base("Налаштування", 500)
    {
        Owner = main;
        Text("Пам'ятка для ChatGPT і Claude").FontWeight = FontWeights.SemiBold;
        Text("Пояснює, як писати текст і ставити наголоси, щоб програма прочитала його правильно. Скопіюйте її в чат і попросіть написати казку або розмітити готовий текст.", true, 4);
        var note = new TextBlock { Foreground = Res("Accent"), VerticalAlignment = VerticalAlignment.Center };
        Row(10, Button("Скопіювати", () =>
        {
            try { Clipboard.SetText(Guide()); note.Text = "Скопійовано"; }
            catch (System.Runtime.InteropServices.COMException) { note.Text = "Буфер зайнятий, спробуйте ще раз"; }
        }), Button("Зберегти у файл", () =>
        {
            var d = new Microsoft.Win32.SaveFileDialog { FileName = "Балакун, розмітка тексту", Filter = "Markdown (*.md)|*.md|Текст (*.txt)|*.txt" };
            if (d.ShowDialog(this) != true) return;
            try { File.WriteAllText(d.FileName, Guide()); note.Text = "Збережено"; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { note.Text = Errors.Text(e); }
        }), note);

        Text("Дані програми", top: 24).FontWeight = FontWeights.SemiBold;
        const string where = "Модель, збережені тексти й категорії лежать у папці ";
        var folder = Text(where + Paths.Home, true, 4);
        var open = Button("Відкрити папку", () => Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { Paths.Home } })?.Dispose());
        var status = new TextBlock { Foreground = Res("Accent"), TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 0) };
        Button change = null!;
        change = Button("Змінити папку", async () =>
        {
            moving = true;
            Body.IsEnabled = false;
            try { status.Text = await main.ChangeFolder(this, s => status.Text = s) ?? ""; }
            finally { moving = false; Body.IsEnabled = true; }
            folder.Text = where + Paths.Home;
        });
        if (Paths.CanChange) Row(10, open, change); else Row(10, open);
        Body.Children.Add(status);

        Text("Про програму", top: 24).FontWeight = FontWeights.SemiBold;
        Text($"Версія {typeof(SettingsWindow).Assembly.GetName().Version!.ToString(3)}", top: 4);
        Text("""
            Голос: HolosTTS, автор Сергій Стецкович (MIT). Голоси: набір Morkon із записів Mozilla Common Voice (CC0).
            Наголоси: ukrainian-word-stress, ukrainian-accentor (MIT), Stanza (Apache 2.0). Числа: lilnormalizer-uk (Apache 2.0). Запис звуку: NAudio (MIT).
            Вбудовані наголоси звірено з переліком програми ЗНО і словником «Горох».
            """.ReplaceLineEndings(" "), true, 4);
        Text("Музика, вільна для використання й поширення: " + string.Join("; ", Track.All.Select(t => $"{t.Author}, «{t.Title}», {t.Performer} ({t.License})")) + ".", true, 6);
        var close = Button("Закрити", Close);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new(0, 22, 0, 0);
        Body.Children.Add(close);
    }
}
