using System.Data;
using Microsoft.EntityFrameworkCore;

namespace ResultSheetGenerator.Data;

/// <summary>
/// Adds the columns that newer versions need to an existing database, keeping every row.
/// (EnsureCreated only creates a database that does not exist yet; it never changes one.)
/// </summary>
public static class SchemaUpgrade
{
    private static readonly (string Column, string Definition)[] TemplateColumns =
    {
        ("IsLab", "INTEGER NOT NULL DEFAULT 0"),
        ("LabTemplateId", "TEXT NULL"),
        ("LabShare", "REAL NOT NULL DEFAULT 25")
    };

    private static readonly (string Column, string Definition)[] SessionColumns =
    {
        ("HighlightsJson", "TEXT NULL")
    };

    public static void Apply(AppDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        var wasClosed = connection.State != ConnectionState.Open;
        if (wasClosed) connection.Open();
        try
        {
            AddMissing(connection, "Templates", TemplateColumns);
            AddMissing(connection, "ResultSessions", SessionColumns);
        }
        finally
        {
            if (wasClosed) connection.Close();
        }
    }

    private static void AddMissing(System.Data.Common.DbConnection connection, string table, (string Column, string Definition)[] columns)
    {
        var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var read = connection.CreateCommand())
        {
            read.CommandText = $"SELECT name FROM pragma_table_info('{table}')";
            using var reader = read.ExecuteReader();
            while (reader.Read()) have.Add(reader.GetString(0));
        }
        foreach (var (column, definition) in columns)
        {
            if (have.Contains(column)) continue;
            using var alter = connection.CreateCommand();
            alter.CommandText = $"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {definition}";
            alter.ExecuteNonQuery();
        }
    }
}
