using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ResultSheetGenerator.Data;

namespace ResultSheetGenerator.Services;

/// <summary>The JSON shape of every API error. The page shows Message in a toast and Details as a list.</summary>
public record ApiError(string Message, List<string>? Details = null);

/// <summary>Turns exceptions into a status code and a message a teacher can act on.</summary>
public static class ErrorMessages
{
    public const string DbKind = "db";

    public static (int Status, string Message, string Kind) Describe(Exception? ex)
    {
        switch (ex)
        {
            case null:
                return (500, Generic, "");
            case ValidationFailure v:
                return (422, v.Message, "");
            case AiException a:
                return (a.Status, a.Message, "");
            case BadHttpRequestException b when b.StatusCode == 413:
                return (413, "That upload is too large. Send smaller files.", "");
            case BadHttpRequestException b:
                return (b.StatusCode, "The request was not understood. Reload the page and try again.", "");
            case DbUpdateConcurrencyException:
                return (409, "This sheet was changed in another tab or window. Reload the page to get the latest version.", "");
        }

        var sqlite = FindSqlite(ex);
        if (sqlite != null)
        {
            if (sqlite.SqliteErrorCode == 19)
                return (409, "That value already exists. Change it and try again.", "");
            if (sqlite.SqliteErrorCode is 5 or 6)
                return (503, "The SQLite database is busy or locked. Try again in a moment.", DbKind);
            if (sqlite.SqliteErrorCode == 1 &&
                (sqlite.Message.Contains("no such table", StringComparison.OrdinalIgnoreCase) ||
                 sqlite.Message.Contains("readonly", StringComparison.OrdinalIgnoreCase)))
                return (503, "The database is missing or not writable. Check resultsheets.db and ConnectionStrings:DefaultConnection in appsettings.json.", DbKind);
            return (500, $"The database reported an error ({sqlite.SqliteErrorCode}). Nothing was lost; try again.", "");
        }

        if (ex is DbUpdateException)
            return (500, "The database could not save that change. Try again; if it keeps happening, check the server log.", "");

        return (500, Generic, "");
    }

    private const string Generic = "Something went wrong on the server. Nothing you entered was lost. Try again; if it keeps happening, check the server log.";

    private static SqliteException? FindSqlite(Exception? ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
            if (e is SqliteException s) return s;
        return null;
    }
}
