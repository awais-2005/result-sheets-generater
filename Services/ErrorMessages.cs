using Microsoft.AspNetCore.Http;
using MySql.Data.MySqlClient;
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

        var mysql = FindMySql(ex);
        if (mysql != null)
        {
            switch (mysql.Number)
            {
                case 1146: // table doesn't exist
                    return (503, "The database tables are missing. Create them with `dotnet ef database update` (see the README), then reload.", DbKind);
                case 1044: // access denied for database
                case 1045: // access denied for user
                case 1049: // unknown database
                    return (503, "MySQL refused the connection or the database is missing. Check ConnectionStrings:DefaultConnection in appsettings.json.", DbKind);
                case 1062: // duplicate entry
                    return (409, "That value already exists. Change it and try again.", "");
                case 1205: // lock wait timeout
                case 3024: // query execution timeout
                    return (503, "MySQL took too long to answer. Try again in a moment.", DbKind);
                default:
                    if (mysql.Number is 1042 or 2002 or 2003 or 2005 or 2013 or 2055)
                        return (503, "The app could not reach MySQL. Check that the MySQL server is running and that ConnectionStrings:DefaultConnection in appsettings.json is correct.", DbKind);
                    return (500, $"The database reported an error (MySQL error {mysql.Number}). Nothing was lost; try again.", "");
            }
        }

        if (ex is DbUpdateException)
            return (500, "The database could not save that change. Try again; if it keeps happening, check the server log.", "");

        return (500, Generic, "");
    }

    private const string Generic = "Something went wrong on the server. Nothing you entered was lost. Try again; if it keeps happening, check the server log.";

    private static MySqlException? FindMySql(Exception? ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
            if (e is MySqlException mysql) return mysql;
        return null;
    }
}
