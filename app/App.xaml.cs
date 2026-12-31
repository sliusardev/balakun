using System.IO;
using System.Windows;

namespace Balakun;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Поки головного вікна немає, закрите запитання не має закрити програму
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        while (Paths.IsMissing)
        {
            var answer = Ask.Choose(null, $"Не знайдено папку з моделлю і збереженими текстами:\n{Paths.Home}\n\nЯкщо вона на зовнішньому диску, під'єднайте його й спробуйте ще раз. Або почніть зі стандартної папки, без збережених текстів.",
                "Спробувати ще раз", "Стандартна папка", "Вийти");
            if (answer is -1 or 2) { Environment.Exit(0); return; }
            if (answer == 1) Paths.Use(null);
        }
        MainWindow = null;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        Directory.CreateDirectory(Paths.Home);
        Directory.CreateDirectory(Paths.Temp);
        DispatcherUnhandledException += (_, a) =>
        {
            Ask.Tell(MainWindow, Errors.Text(a.Exception));
            a.Handled = true;
            // Без вікна програма лишилася б невидимою в пам'яті
            if (MainWindow is not { IsLoaded: true }) Environment.Exit(1);
        };
        CleanTemp();
        base.OnStartup(e);
    }

    /// <summary>Прибирає записи й озвучки, що лишилися, якщо минулого разу програма закрилася аварійно.</summary>
    static void CleanTemp()
    {
        foreach (var folder in Directory.GetDirectories(Path.GetTempPath(), "Balakun-*"))
        {
            if (!int.TryParse(Path.GetFileName(folder)["Balakun-".Length..], out int id) || id == Environment.ProcessId) continue;
            try
            {
                using var p = System.Diagnostics.Process.GetProcessById(id);
                continue;  // інше вікно ще працює
            }
            catch (ArgumentException) { }
            try { Directory.Delete(folder, true); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { Directory.Delete(Paths.Temp, true); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        base.OnExit(e);
    }
}
