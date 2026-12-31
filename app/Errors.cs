using System.IO;

namespace Balakun;

public static class Errors
{
    /// <summary>Пояснення українською. Чужі повідомлення (.NET, Python) бувають англійською, вони йдуть лише до журналу.</summary>
    public static string Text(Exception e)
    {
        var first = e.Message.FirstOrDefault(char.IsLetter);
        if (first is >= '\u0400' and <= '\u052F') return e.Message;
        try { File.AppendAllText(Paths.Log, e + "\n"); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        return e switch
        {
            UnauthorizedAccessException => "Windows не дає доступу до цього файлу або папки.",
            FileNotFoundException or DirectoryNotFoundException => "Файл або папку не знайдено.",
            IOException => "Не вдалося прочитати або записати файл. Можливо, він відкритий в іншій програмі.",
            Microsoft.Data.Sqlite.SqliteException => "Не вдалося звернутися до збережених текстів. Перевірте, чи доступна папка з даними.",
            System.ComponentModel.Win32Exception => "Не вдалося запустити рушій озвучення. Можливо, його блокує антивірус.",
            _ => "Щось пішло не так. Спробуйте ще раз. Подробиці записано у файл balakun.log у папці програми.",
        };
    }
}
