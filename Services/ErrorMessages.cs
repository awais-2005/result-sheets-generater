using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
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

        var sql = FindSql(ex);
        if (sql != null)
        {
            switch (sql.Number)
            {
                case 208: // invalid object name: tables not created yet
                    return (503, "The database tables are missing. Create them with `dotnet ef database update` (see the README), then reload.", DbKind);
                case 4060: // cannot open database
                case 18456: // login failed
                    return (503, "SQL Server refused the connection or the database is missing. Check ConnectionStrings:DefaultConnection in appsettings.json.", DbKind);
                case 2601:
                case 2627:
                    return (409, "That value already exists. Change it and try again.", "");
                case -2: // timeout
                    return (503, "SQL Server took too long to answer. Try again in a moment.", DbKind);
                default:
                    if (sql.Number is 53 or 2 or 233 or 258 or 1225 or 10060 or 10061 or 40 or 64 || sql.Message.Contains("network-related"))
                        return (503, "The app could not reach SQL Server. Start SQL Server (or LocalDB) and check ConnectionStrings:DefaultConnection in appsettings.json.", DbKind);
                    return (500, $"The database reported an error (SQL error {sql.Number}). Nothing was lost; try again.", "");
            }
        }

        if (ex is DbUpdateException)
            return (500, "The database could not save that change. Try again; if it keeps happening, check the server log.", "");

        return (500, Generic, "");
    }

    private const string Generic = "Something went wrong on the server. Nothing you entered was lost. Try again; if it keeps happening, check the server log.";

    private static SqlException? FindSql(Exception? ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
            if (e is SqlException s) return s;
        return null;
    }
}
