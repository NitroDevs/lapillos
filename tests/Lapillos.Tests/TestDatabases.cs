using System.Globalization;
using System.Text;

using Microsoft.Data.Sqlite;

namespace Lapillos.Tests;

/// <summary>
/// A database of each version from <see cref="DatabaseUpgrades.First"/>, kept as text in <c>Databases/v{version}.sql</c>:
/// its tables as SQLite records them, and a few rows standing for each kind. CI can't make a database of an older
/// version, as the code that made it is gone, so the upgrade tests start from these.
/// </summary>
public static class TestDatabases
{
    /// <summary>The folder of the files in the repository, where a new one is written.</summary>
    public static string Folder => Path.Combine(Root(), "tests", "Lapillos.Tests", "Databases");

    public static string PathOf(int version) => Path.Combine(Folder, $"v{version.ToString(CultureInfo.InvariantCulture)}.sql");

    /// <summary>The versions kept, oldest first.</summary>
    public static int[] Versions() =>
        [.. Directory.GetFiles(Folder, "v*.sql")
            .Select(f => int.Parse(Path.GetFileNameWithoutExtension(f)[1..], CultureInfo.InvariantCulture))
            .Order()];

    /// <summary>
    /// Makes the database of the file's version at <paramref name="path"/>. The rows are written table by table, and some
    /// tables point at each other, such as a Bridge at the Concept it starts from and its stones at the Bridge, so they go
    /// in with foreign keys off, and are checked once all are in.
    /// </summary>
    public static void Build(int version, string path)
    {
        using var connection = Open(path, foreignKeys: false);
        using (var command = connection.CreateCommand())
        {
            command.CommandText = File.ReadAllText(PathOf(version));
            command.ExecuteNonQuery();
        }

        using var check = connection.CreateCommand();
        check.CommandText = "PRAGMA foreign_key_check";
        using var reader = check.ExecuteReader();
        if (reader.Read())
        {
            throw new InvalidOperationException(
                $"v{version}.sql has a row in {reader.GetString(0)} that points at a row of {reader.GetString(2)} that isn't there.");
        }
    }

    /// <summary>
    /// Writes the database at <paramref name="path"/> as text: its version, every statement that made its tables and
    /// indexes, as SQLite keeps them, then every row. The tables SQLite makes itself, for the search table and for
    /// AUTOINCREMENT, are left out, as making the others makes them again.
    /// </summary>
    public static string Write(string path)
    {
        using var connection = Open(path);
        var text = new StringBuilder();
        int version = Convert.ToInt32(Scalar(connection, "PRAGMA user_version"), CultureInfo.InvariantCulture);
        text.Append("-- A Lapillos database of version ").Append(version)
            .Append(", for the upgrade tests (DatabaseVersionTests). Made by upgrading the one before; check the rows of any new\n")
            .Append("-- table, and add a few if it has none.\n")
            .Append("PRAGMA user_version = ").Append(version).Append(";\n\n");

        var made = new List<(string Type, string Name, string Sql)>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT type, name, sql FROM sqlite_master WHERE sql IS NOT NULL ORDER BY rowid";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                made.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }
        }

        // The search table's own tables, made with it.
        string[] virtualTables = [.. made.Where(m => m.Sql.StartsWith("CREATE VIRTUAL TABLE", StringComparison.OrdinalIgnoreCase)).Select(m => m.Name)];
        bool MadeBySqlite(string name) => name.StartsWith("sqlite_", StringComparison.Ordinal)
            || virtualTables.Any(v => name.StartsWith(v + "_", StringComparison.Ordinal));
        made.RemoveAll(m => MadeBySqlite(m.Name));

        foreach (var (_, _, sql) in made)
        {
            text.Append(sql.ReplaceLineEndings("\n")).Append(";\n\n");
        }

        foreach (var (_, name, _) in made.Where(m => m.Type == "table"))
        {
            bool isVirtual = virtualTables.Contains(name);
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT rowid, * FROM \"{name}\" ORDER BY rowid";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                // A virtual table's rowid is set as a column; a table's own rowid is one of its columns, or needn't be kept.
                int first = isVirtual ? 0 : 1;
                var columns = Enumerable.Range(first, reader.FieldCount - first).Select(i => isVirtual && i == 0 ? "rowid" : $"\"{reader.GetName(i)}\"");
                var values = Enumerable.Range(first, reader.FieldCount - first).Select(i => Literal(reader.GetValue(i)));
                text.Append("INSERT INTO \"").Append(name).Append("\" (").AppendJoin(", ", columns).Append(") VALUES (")
                    .AppendJoin(", ", values).Append(");\n");
            }
        }

        return text.ToString();
    }

    /// <summary>The number of rows in each table, but those SQLite makes itself and EF Core's own.</summary>
    public static Dictionary<string, long> Rows(string path)
    {
        using var connection = Open(path);
        var tables = new List<string>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' " +
                "AND name NOT LIKE 'ConceptSearch_%' AND name NOT LIKE '\\_\\_EFMigrations%' ESCAPE '\\' ORDER BY name";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                tables.Add(reader.GetString(0));
            }
        }

        return tables.ToDictionary(t => t, t => Convert.ToInt64(Scalar(connection, $"SELECT count(*) FROM \"{t}\""), CultureInfo.InvariantCulture));
    }

    private static string Literal(object value) => value switch
    {
        DBNull => "NULL",
        long l => l.ToString(CultureInfo.InvariantCulture),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        byte[] b => $"X'{Convert.ToHexString(b)}'",
        string s => $"'{s.Replace("'", "''", StringComparison.Ordinal)}'",
        _ => throw new NotSupportedException($"A value of {value.GetType()} in the database"),
    };

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private static SqliteConnection Open(string path, bool foreignKeys = true)
    {
        var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, ForeignKeys = foreignKeys }.ToString());
        connection.Open();
        return connection;
    }

    /// <summary>The repository's root, where Directory.Packages.props is.</summary>
    private static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Directory.Packages.props")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("The repository's root, with Directory.Packages.props, wasn't found.");
    }
}
