using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using ResultSheetGenerator.Data;

namespace ResultSheetGenerator.Services;

/// <summary>
/// Expected problems (invalid marks, a Gemini quota error...) become a clean JSON error with the right status code.
/// They are not bugs, so they are not logged as server errors. Anything else goes to the global error handler.
/// </summary>
public class ApiExceptionFilter : IExceptionFilter
{
    private readonly ILogger<ApiExceptionFilter> _log;
    public ApiExceptionFilter(ILogger<ApiExceptionFilter> log) => _log = log;

    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not (ValidationFailure or AiException)) return;

        var (status, message, _) = ErrorMessages.Describe(context.Exception);
        _log.LogInformation("{Type}: {Message}", context.Exception.GetType().Name, message);
        context.Result = new ObjectResult(new ApiError(message)) { StatusCode = status };
        context.ExceptionHandled = true;
    }
}
