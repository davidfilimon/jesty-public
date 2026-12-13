using Jesty.Music.Api.Api;

namespace Jesty.Music.Api.Infrastructure.Logging;

/// <summary>
/// Human-readable explanations for bare status codes. Used by the status code
/// pages middleware and by request logging so no failure reaches a client or a
/// log without a reason.
/// </summary>
public static class ApiErrors
{
    public static string ExplainStatusCode(int statusCode) => statusCode switch
    {
        StatusCodes.Status400BadRequest =>
            "The server could not understand this request. Check the values you sent and try again.",
        StatusCodes.Status401Unauthorized =>
            "You are signed out or your session expired. Please sign in again.",
        StatusCodes.Status403Forbidden =>
            "Your account is not allowed to do that.",
        StatusCodes.Status404NotFound =>
            "The requested item could not be found on the server.",
        StatusCodes.Status405MethodNotAllowed =>
            "That action is not supported by this address.",
        StatusCodes.Status409Conflict =>
            "That change conflicts with the current server state. Refresh and try again.",
        StatusCodes.Status413PayloadTooLarge =>
            "The upload is too large for this server.",
        StatusCodes.Status415UnsupportedMediaType =>
            "This file type or request format is not supported.",
        StatusCodes.Status422UnprocessableEntity =>
            "Some of the request data is not valid.",
        StatusCodes.Status429TooManyRequests =>
            "Too many attempts. Wait a minute and try again.",
        >= 500 =>
            "The server hit an unexpected problem. Check the server logs for details.",
        _ => $"The server rejected the request with status {statusCode}."
    };
}
