using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using ResultSheetGenerator.Services;

namespace ResultSheetGenerator.Controllers;

public static class ControllerExtensions
{
    public static string UserId(this ControllerBase c) =>
        c.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new UnauthorizedAccessException("Not signed in.");

    /// <summary>Queues a toast for the next page. type: success, error, info, warning.</summary>
    public static void Toast(this Controller c, string type, string message)
    {
        c.TempData["ToastType"] = type;
        c.TempData["Toast"] = message;
    }

    public static ObjectResult Fail(this ControllerBase c, int status, string message, IEnumerable<string>? details = null) =>
        c.StatusCode(status, new ApiError(message, details?.ToList()));
}
