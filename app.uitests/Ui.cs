using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Balakun;
using NAudio.Wave;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

/// <summary>Тест, якому потрібна завантажена модель і зібраний рушій.</summary>
public sealed class WindowFactAttribute : FactAttribute
{
    public WindowFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("CI") is { Length: > 0 }) return;  // на GitHub пропускати не можна
        if (!Directory.Exists(Path.Combine(Ui.Models, "holos"))) Skip = "Немає моделі: " + Ui.Models;
        else if (typeof(MainWindow).Assembly.GetManifestResourceInfo("engine.zip") is null) Skip = "Програму зібрано без рушія, спершу запустіть tools/build.ps1";
    }
}

[CollectionDefinition("вікно")]
public class WindowCollection : ICollectionFixture<Ui>;

/// <summary>Справжнє вікно програми за межами екрана, з окремою папкою даних і без звуку в колонках.</summary>
public sealed class Ui : IDisposable
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    internal static string Models { get; } = Environment.GetEnvironmentVariable("BALAKUN_MODELS") ?? Path.Combine(Root(), ".work", "data", "models");
    readonly string home = Directory.CreateTempSubdirectory("balakun-ui-").FullName;
    readonly Thread thread;
    readonly List<string> surprises = [];
    Dispatcher dispatcher = null!;
    int expecting;
    internal MainWindow Window = null!;

    internal static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "app", "Balakun.csproj"))) d = d.Parent;
        return d!.FullName;
    }

    public Ui()
    {
        Environment.SetEnvironmentVariable("BALAKUN_HOME", home);
        // Модель велика, тож замість копії робимо посилання на її папку
        using (var link = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(home, "models")}\" \"{Models}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!) link.WaitForExit();
        Balakun.Player.NewOutput = () => new SilentOutput();
        var ready = new TaskCompletionSource();
        thread = new Thread(() =>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                dispatcher = Dispatcher.CurrentDispatcher;
                var app = new App();
                app.InitializeComponent();
                typeof(Application).GetField("_startupUri", Any)!.SetValue(app, null);  // головне вікно створюємо самі
                app.DispatcherUnhandledException += (_, e) => surprises.Add(e.Exception.ToString());
                Pump(300);
                Window = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000, Top = 0, Width = 1240, Height = 780, ShowActivated = false, ShowInTaskbar = false };
                app.MainWindow = Window;
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Window.Show();
                // Непередбачене повідомлення програми закриваємо, а тест вважаємо невдалим
                var guard = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                guard.Tick += (_, _) =>
                {
                    if (expecting > 0) return;
                    foreach (var d in app.Windows.OfType<Ask>().Where(d => d.IsVisible).ToList())
                    {
                        surprises.Add("Неочікуване вікно: " + string.Join(" | ", All<TextBlock>(d).Select(t => t.Text)));
                        d.Close();
                    }
                };
                guard.Start();
                ready.SetResult();
            }
            catch (Exception e) { ready.TrySetException(e); return; }
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Task.GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        dispatcher.Invoke(() =>
        {
            Get<EngineClient>("engine").Dispose();
            Get<Balakun.Player>("player").Close();
            Get<Balakun.Player>("sample").Close();
        });
        dispatcher.InvokeShutdown();
        thread.Join(5000);
        Directory.Delete(Path.Combine(home, "models"));  // лише посилання
        for (int i = 0; ; i++)
            try { Directory.Delete(home, true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { if (i == 20) return; Thread.Sleep(200); }
    }

    /// <summary>Виконує тест у потоці вікна, починаючи з чистого тексту.</summary>
    internal void Run(Action test)
    {
        surprises.Clear();
        dispatcher.Invoke(() =>
        {
            Idle();
            Call("StopPlayer");
            Call("ShowHistory", false);
            foreach (var t in History.Find()) History.Delete(t.Id);
            foreach (var s in History.Stresses()) History.DeleteStress(s);
            Editor.Clear();
            Call("NewText");
            foreach (var t in History.Find()) History.Delete(t.Id);
            Named<RadioButton>("StyleNormal").IsChecked = true;
            Named<RadioButton>("VoicesReady").IsChecked = true;
            Pump(50);
            test();
            Idle();
        });
        Assert.True(surprises.Count == 0, string.Join("\n", surprises));
    }

    // --- доступ до вікна --------------------------------------------------------------

    internal TextBox Editor => Named<TextBox>("Editor");
    internal History History => Get<History>("history");
    internal List<Part> Parts => Get<List<Part>>("parts");
    internal bool Playing => Get<bool>("playing");
    internal string Hint => Named<TextBlock>("Hint").Text;
    internal T Named<T>(string name) => (T)Window.FindName(name);
    internal T Get<T>(string field) => (T)typeof(MainWindow).GetField(field, Any)!.GetValue(Window)!;
    internal object? Call(string method, params object?[] args) => typeof(MainWindow).GetMethod(method, Any)!.Invoke(Window, args);
    internal static T Of<T>(object o, string field) => (T)o.GetType().GetField(field, Any)!.GetValue(o)!;
    internal static void Set(object o, string field, object value) => o.GetType().GetField(field, Any)!.SetValue(o, value);
    internal static object? CallOn(object o, string method, params object?[] args) => o.GetType().GetMethod(method, Any)!.Invoke(o, args);
    internal static string Plain(string s) => s.Replace("\u0301", "+");

    internal static IEnumerable<T> All<T>(DependencyObject o) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            if (c is T t) yield return t;
            foreach (var x in All<T>(c)) yield return x;
        }
    }

    internal static Button Button(DependencyObject where, string text) => All<Button>(where).First(b => b.Content as string == text);

    // --- час --------------------------------------------------------------------------------

    internal static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); frame.Continue = false; };
        t.Start();
        Dispatcher.PushFrame(frame);
    }

    internal static void Until(Func<bool> done, string what, int seconds = 60)
    {
        for (var end = DateTime.Now.AddSeconds(seconds); !done(); Pump(30))
            Assert.True(DateTime.Now < end, "Не дочекалися: " + what);
    }

    /// <summary>Знімок вікна разом із відкритим меню, щоб подивитися очима: BALAKUN_SHOTS=папка.</summary>
    internal void Shot(string name)
    {
        if (Environment.GetEnvironmentVariable("BALAKUN_SHOTS") is not { Length: > 0 } folder) return;
        Pump(250);
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
            foreach (var root in PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>().Select(s => s.RootVisual).OfType<FrameworkElement>().Where(r => r.IsVisible).OrderBy(r => r is Window ? 0 : 1))
            {
                if (root is Window && root != Window) continue;
                // Вікно за межами екрана, а меню Windows переносить на екран. На знімку повертаємо його під свій заголовок
                var owner = All<MenuItem>(Window).FirstOrDefault(m => m.IsSubmenuOpen);
                var at = root is Window ? new Point() : owner is not null ? owner.TranslatePoint(new Point(-10, owner.ActualHeight + 8), Window) : Mouse.GetPosition(Window);
                dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None }, null, new Rect(at, root.RenderSize));
            }
        var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(Window.ActualWidth * 1.5), (int)(Window.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
        image.Render(drawing);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(image) } };
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(file);
    }

    internal static void Wait(Task task) { Until(() => task.IsCompleted, "завдання"); task.GetAwaiter().GetResult(); }

    /// <summary>Чекає, поки програма закінчить роботу.</summary>
    internal void Idle() { Pump(120); Until(() => typeof(MainWindow).GetField("work", Any)!.GetValue(Window) is null, "кінець роботи"); Pump(80); }

    /// <summary>Відкриває модальне вікно і виконує дію, коли воно з'явиться.</summary>
    internal void Modal<T>(Action open, Action<T> act) where T : Window
    {
        var finish = Expect(act);
        open();
        finish();
    }

    /// <summary>Готується до вікна, яке з'явиться пізніше. Повернуту дію треба викликати наприкінці: вона перевіряє, що все сталося.</summary>
    internal Action Expect<T>(Action<T> act) where T : Window
    {
        expecting++;
        Exception? error = null;
        bool seen = false;
        var before = Application.Current.Windows.OfType<T>().ToHashSet();
        var started = DateTime.Now;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        t.Tick += (_, _) =>
        {
            var d = Application.Current.Windows.OfType<T>().FirstOrDefault(x => x.IsVisible && !before.Contains(x));
            if (d is null) { if ((DateTime.Now - started).TotalSeconds > 10) t.Stop(); return; }
            t.Stop();
            seen = true;
            d.Left = -6000;
            Pump(150);
            try { act(d); } catch (Exception e) { error = e; }
            if (d.IsVisible) d.Close();
        };
        t.Start();
        return () =>
        {
            try { Until(() => !t.IsEnabled && (seen || error is not null || (DateTime.Now - started).TotalSeconds > 10), "вікно " + typeof(T).Name, 15); }
            finally { t.Stop(); expecting--; }
            if (error is not null) throw new Xunit.Sdk.XunitException(error.ToString());
            Assert.True(seen, "Не з'явилося вікно " + typeof(T).Name);
        };
    }

    // --- мишка ---------------------------------------------------------------------------------
    // Клацання проходить той самий шлях, що й справжнє: якщо кнопку щось перекриває, тест це помітить.

    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] keys);
    [DllImport("user32.dll")] static extern bool GetKeyboardState(byte[] keys);

    static void Press(int key, bool down)
    {
        var keys = new byte[256];
        GetKeyboardState(keys);
        keys[key] = (byte)(down ? 0x80 : 0);
        SetKeyboardState(keys);
    }

    static void Report(PresentationSource source, string action, Point p)
    {
        var core = typeof(Mouse).Assembly;
        var actions = Enum.Parse(core.GetType("System.Windows.Input.RawMouseActions")!, action);
        var report = core.GetType("System.Windows.Input.RawMouseInputReport")!.GetConstructors(Any)[0]
            .Invoke([InputMode.Foreground, Environment.TickCount, source, actions, (int)p.X, (int)p.Y, 0, IntPtr.Zero]);
        var args = (InputEventArgs)core.GetType("System.Windows.Input.InputReportEventArgs")!.GetConstructors(Any)[0].Invoke([Mouse.PrimaryDevice, report]);
        args.RoutedEvent = (RoutedEvent)core.GetType("System.Windows.Input.InputManager")!.GetField("PreviewInputReportEvent", Any | BindingFlags.Static)!.GetValue(null)!;
        InputManager.Current.ProcessInput(args);
    }

    static bool IsOver(Visual e)
    {
        var o = Mouse.DirectlyOver as DependencyObject;
        while (o is ContentElement) o = LogicalTreeHelper.GetParent(o) ?? ContentOperations.GetParent((ContentElement)o);  // літера всередині напису
        return o is Visual v && (v == e || v.IsDescendantOf(e));
    }

    internal static void Click(FrameworkElement e, Point? at = null, bool right = false)
    {
        var source = PresentationSource.FromVisual(e) ?? throw new InvalidOperationException("Елемента немає на екрані");
        var p = e.TranslatePoint(at ?? new Point(e.ActualWidth / 2, e.ActualHeight / 2), (UIElement)source.RootVisual);
        p = source.CompositionTarget.TransformToDevice.Transform(p);
        var (key, button) = right ? (2, "Button2") : (1, "Button1");
        // Windows не дає неактивному вікну утримувати мишку і не повідомляє, що її відпущено. Тож після меню робимо це самі
        if (Mouse.Captured is Menu menu && !menu.Items.OfType<MenuItem>().Any(m => m.IsSubmenuOpen))
        {
            Mouse.Capture(null);
            if (Mouse.Captured is not null) Report(PresentationSource.FromVisual(menu)!, "CancelCapture", p);
        }
        for (int i = 0; i < 5; i++)
        {
            Report(source, "Activate, AbsoluteMove", p);
            if (IsOver(e)) break;
            Pump(60);  // щойно закрилося інше вікно або список
        }
        Assert.True(IsOver(e), $"Клацання не потрапляє в {e} {e.Name}, там {Mouse.DirectlyOver}");
        Press(key, true);
        // Без паузи до відпускання: інакше WPF устигне звірити місце зі справжньою мишкою.
        // А поле з текстом ставить курсор трохи згодом, тож йому пауза потрібна
        Report(source, button + "Press", p);
        if (e is TextBox or MenuItem) { Pump(40); Report(source, "AbsoluteMove", p); }
        Press(key, false);
        Report(source, button + "Release", p);
        Pump(150);
    }

    /// <summary>Клацає на слово в тексті.</summary>
    internal void ClickWord(string word, bool right = false, bool last = false)
    {
        int i = last ? Editor.Text.LastIndexOf(word) : Editor.Text.IndexOf(word);
        Assert.True(i >= 0, $"У тексті немає «{word}»: {Editor.Text}");
        var r = Editor.GetRectFromCharacterIndex(i + 1);
        Click(Editor, new Point(r.X + 2, r.Y + r.Height / 2), right);
    }
}

/// <summary>Програвач без звуку: читає запис утричі швидше, ніж він звучить.</summary>
sealed class SilentOutput : IWavePlayer
{
    readonly SynchronizationContext? context = SynchronizationContext.Current;
    IWaveProvider? source;
    volatile bool disposed;
    public float Volume { get; set; } = 1;
    public WaveFormat OutputWaveFormat => source!.WaveFormat;
    public PlaybackState PlaybackState { get; private set; }
    public event EventHandler<StoppedEventArgs>? PlaybackStopped;

    public void Init(IWaveProvider provider)
    {
        source = provider;
        new Thread(() =>
        {
            var buffer = new byte[provider.WaveFormat.AverageBytesPerSecond / 20 / provider.WaveFormat.BlockAlign * provider.WaveFormat.BlockAlign];
            while (!disposed)
            {
                Thread.Sleep(16);
                if (PlaybackState != PlaybackState.Playing) continue;
                try { if (provider.Read(buffer, 0, buffer.Length) > 0) continue; } catch (Exception) when (disposed) { return; }
                PlaybackState = PlaybackState.Stopped;
                context!.Post(_ => PlaybackStopped?.Invoke(this, new StoppedEventArgs()), null);
                return;
            }
        }) { IsBackground = true }.Start();
    }

    public void Play() => PlaybackState = PlaybackState.Playing;
    public void Pause() => PlaybackState = PlaybackState.Paused;
    public void Stop() => PlaybackState = PlaybackState.Stopped;
    public void Dispose() { disposed = true; PlaybackState = PlaybackState.Stopped; }
}

/// <summary>Мікрофон, що віддає готовий запис з іншого потоку, як справжній.</summary>
sealed class FakeMicrophone(byte[] pcm, bool denied = false, bool unplugged = false) : IWaveIn
{
    internal volatile bool Said;
    volatile bool stop;
    public WaveFormat WaveFormat { get; set; } = null!;
    public event EventHandler<WaveInEventArgs>? DataAvailable;
    public event EventHandler<StoppedEventArgs>? RecordingStopped;

    public void StartRecording()
    {
        if (denied) throw new NAudio.MmException(NAudio.MmResult.AlreadyAllocated, "waveInOpen");
        new Thread(() =>
        {
            Exception? error = null;
            int size = WaveFormat.AverageBytesPerSecond / 10;
            for (int i = 0; !stop && i + size <= pcm.Length; i += size)
            {
                DataAvailable?.Invoke(this, new WaveInEventArgs(pcm[i..(i + size)], size));
                Thread.Sleep(8);
                if (unplugged && i > 5 * size) { error = new NAudio.MmException(NAudio.MmResult.NoDriver, "waveInAddBuffer"); break; }
            }
            Said = true;
            while (error is null && !stop) Thread.Sleep(10);
            RecordingStopped?.Invoke(this, new StoppedEventArgs(error));
        }) { IsBackground = true }.Start();
    }

    public void StopRecording() => stop = true;
    public void Dispose() => stop = true;
}
