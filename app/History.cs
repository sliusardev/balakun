using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace Balakun;

public record Category(long Id, string Name);

public record SavedText(long Id, string Title, string Text, string Voice, string Style, double Speed, long? CategoryId, string? CategoryName, DateTime Updated, string? Extra = null)
{
    static readonly CultureInfo Ukrainian = new("uk-UA");
    public static string When(DateTime t) => t.ToString(t.Year == DateTime.Now.Year ? "d MMMM, HH:mm" : "d MMMM yyyy, HH:mm", Ukrainian);
    public string Saved => When(Updated);
    public string Subtitle => "Збережено " + Saved + (CategoryName is null ? "" : " · " + CategoryName);
    public string Details => Voice.Replace(" · ", ", ") + " · " + Style;
}

/// <summary>Історія текстів і категорії в одному файлі SQLite.</summary>
public class History
{
    readonly string connection;

    public History(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        connection = new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true, Pooling = false }.ToString();
        Run("""
            CREATE TABLE IF NOT EXISTS categories(
                id INTEGER PRIMARY KEY, name TEXT NOT NULL, key TEXT NOT NULL UNIQUE);
            CREATE TABLE IF NOT EXISTS texts(
                id INTEGER PRIMARY KEY, title TEXT NOT NULL, text TEXT NOT NULL, voice TEXT NOT NULL,
                style TEXT NOT NULL, speed REAL NOT NULL,
                category_id INTEGER REFERENCES categories(id) ON DELETE SET NULL,
                created TEXT NOT NULL, updated TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS favorite_voices(voice TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS own_voices(name TEXT PRIMARY KEY, vector TEXT NOT NULL, created TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS stresses(word TEXT PRIMARY KEY, stressed TEXT NOT NULL, created TEXT NOT NULL);
            """);
        // Тексти зі старіших версій програми
        if (With("SELECT count(*) FROM pragma_table_info('texts') WHERE name = 'extra'", c => (long)c.ExecuteScalar()!) == 0)
            Run("ALTER TABLE texts ADD COLUMN extra TEXT");
        Run("UPDATE texts SET style = 'Розповідь' WHERE style = 'Казка'");
    }

    T With<T>(string sql, Func<SqliteCommand, T> use, params (string, object?)[] args)
    {
        using var c = new SqliteConnection(connection);
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return use(cmd);
    }

    void Run(string sql, params (string, object?)[] args) => With(sql, c => c.ExecuteNonQuery(), args);

    // SQLite не вміє порівнювати кирилицю без урахування регістру, тож ключ готуємо самі
    static string Key(string name) => name.Trim().ToLower(new CultureInfo("uk-UA"));

    public List<Category> Categories() => With("SELECT id, name FROM categories ORDER BY key", c =>
    {
        var list = new List<Category>();
        using var r = c.ExecuteReader();
        while (r.Read()) list.Add(new(r.GetInt64(0), r.GetString(1)));
        return list.OrderBy(x => x.Name, StringComparer.Create(new CultureInfo("uk-UA"), true)).ToList();
    });

    /// <summary>Створює категорію або повертає наявну з такою самою назвою.</summary>
    public long AddCategory(string name)
    {
        if (name.Trim().Length == 0) throw new ArgumentException("Назва категорії порожня.");
        Run("INSERT OR IGNORE INTO categories(name, key) VALUES($n, $k)", ("$n", name.Trim()), ("$k", Key(name)));
        return With("SELECT id FROM categories WHERE key = $k", c => (long)c.ExecuteScalar()!, ("$k", Key(name)));
    }

    public bool RenameCategory(long id, string name)
    {
        if (name.Trim().Length == 0) return false;
        return With("UPDATE OR IGNORE categories SET name = $n, key = $k WHERE id = $id", c => c.ExecuteNonQuery(),
            ("$n", name.Trim()), ("$k", Key(name)), ("$id", id)) == 1;
    }

    /// <summary>Тексти категорії лишаються в історії без категорії.</summary>
    public void DeleteCategory(long id) => Run("DELETE FROM categories WHERE id = $id", ("$id", id));

    public HashSet<string> FavoriteVoices() => With("SELECT voice FROM favorite_voices", c =>
    {
        var set = new HashSet<string>();
        using var r = c.ExecuteReader();
        while (r.Read()) set.Add(r.GetString(0));
        return set;
    });

    public List<(string Name, string Vector)> OwnVoices() => With("SELECT name, vector FROM own_voices ORDER BY created", c =>
    {
        var list = new List<(string, string)>();
        using var r = c.ExecuteReader();
        while (r.Read()) list.Add((r.GetString(0), r.GetString(1)));
        return list;
    });

    public void AddVoice(string name, string vector) =>
        Run("INSERT INTO own_voices(name, vector, created) VALUES($n, $v, $now)", ("$n", name), ("$v", vector), ("$now", DateTime.UtcNow.ToString("O")));

    public void DeleteVoice(string name)
    {
        Run("DELETE FROM own_voices WHERE name = $n", ("$n", name));
        SetFavorite(name, false);
    }

    public void SetFavorite(string voice, bool on) =>
        Run(on ? "INSERT OR IGNORE INTO favorite_voices(voice) VALUES($v)" : "DELETE FROM favorite_voices WHERE voice = $v", ("$v", voice));

    /// <summary>Власні наголоси: слова малими літерами зі знаком наголосу, нові спершу.</summary>
    public List<string> Stresses() => With("SELECT stressed FROM stresses ORDER BY created DESC, word", c =>
    {
        var list = new List<string>();
        using var r = c.ExecuteReader();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    });

    public void SetStress(string stressed)
    {
        stressed = Balakun.Stresses.Normal(stressed);
        Run("INSERT OR REPLACE INTO stresses(word, stressed, created) VALUES($w, $s, $now)",
            ("$w", StressText.Strip(stressed)), ("$s", stressed), ("$now", DateTime.UtcNow.ToString("O")));
    }

    public void DeleteStress(string stressed) => Run("DELETE FROM stresses WHERE word = $w", ("$w", StressText.Strip(stressed)));

    /// <summary>Оновлює запис id або створює новий. Повертає id.</summary>
    public long Save(long? id, string text, string voice, string style, double speed, long? category, string? extra = null)
    {
        (string, object?)[] args = [("$id", id), ("$title", StressText.Title(text)), ("$text", text), ("$voice", voice),
            ("$style", style), ("$speed", speed), ("$cat", category), ("$extra", extra), ("$now", DateTime.UtcNow.ToString("O"))];
        if (id is not null && With("""
                UPDATE texts SET title=$title, text=$text, voice=$voice, style=$style, speed=$speed,
                category_id=$cat, extra=$extra, updated=$now WHERE id=$id
                """, c => c.ExecuteNonQuery(), args) == 1) return id.Value;
        return With("""
            INSERT INTO texts(title, text, voice, style, speed, category_id, extra, created, updated)
            VALUES($title, $text, $voice, $style, $speed, $cat, $extra, $now, $now) RETURNING id
            """, c => (long)c.ExecuteScalar()!, args);
    }

    public void SetCategory(long id, long? category) =>
        Run("UPDATE texts SET category_id = $c WHERE id = $id", ("$c", category), ("$id", id));

    public void Delete(long id) => Run("DELETE FROM texts WHERE id = $id", ("$id", id));

    /// <summary>category: null означає всі, 0 означає без категорії.</summary>
    public List<SavedText> Find(string query = "", long? category = null)
    {
        var all = With("""
            SELECT t.id, t.title, t.text, t.voice, t.style, t.speed, t.category_id, c.name, t.updated, t.extra
            FROM texts t LEFT JOIN categories c ON c.id = t.category_id ORDER BY t.updated DESC, t.id DESC
            """, c =>
        {
            var list = new List<SavedText>();
            using var r = c.ExecuteReader();
            while (r.Read())
                list.Add(new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetDouble(5),
                    r.IsDBNull(6) ? null : r.GetInt64(6), r.IsDBNull(7) ? null : r.GetString(7),
                    DateTime.Parse(r.GetString(8), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToLocalTime(), r.IsDBNull(9) ? null : r.GetString(9)));
            return list;
        });
        query = StressText.Strip(query).Trim();
        return all.Where(t => (category is null || (t.CategoryId ?? 0) == category)
            && (query.Length == 0 || StressText.Strip(t.Text).Contains(query, StringComparison.CurrentCultureIgnoreCase))).ToList();
    }
}
