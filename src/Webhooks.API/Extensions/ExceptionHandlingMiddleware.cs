using System.Net;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using Webhooks.API.Model;

namespace Webhooks.API.Extensions;

public class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "An unhandled exception occurred.");
            await HandleExceptionAsync(context, ex);
        }
    }

    private static Task HandleExceptionAsync(HttpContext context, Exception exception)
    {
        return exception switch
        {
            SecurityTokenException => HandleSecurityTokenException(context),
            _ => HandleGeneralException(context, exception)
        };
    }

    private static Task HandleSecurityTokenException(HttpContext context)
    {
        var result = JsonSerializer.Serialize(
            ApiResponse<object>.Failure(
                "AUTH_TOKEN_INVALID",
                "Invalid auth token",
                new { context.TraceIdentifier }),
            JsonOptions);

        context.Response.ContentType = "application/json";
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return context.Response.WriteAsync(result);
    }

    private static Task HandleGeneralException(HttpContext context, Exception exception)
    {
        if (exception is AggregateException aggregate)
            exception = aggregate.GetBaseException();

        var code = exception switch
        {
            UnauthorizedAccessException => HttpStatusCode.Unauthorized,
            SecurityTokenException => HttpStatusCode.BadRequest,
            BadHttpRequestException => HttpStatusCode.BadRequest,
            ArgumentException => HttpStatusCode.BadRequest,
            InvalidOperationException => HttpStatusCode.BadRequest,
            _ => HttpStatusCode.InternalServerError
        };

        var result = JsonSerializer.Serialize(
            ApiResponse<object>.Failure(
                "UNEXPECTED_ERROR",
                exception.Message,
                new { context.TraceIdentifier }),
            JsonOptions);

        context.Response.ContentType = "application/json";
        context.Response.StatusCode = (int)code;
        return context.Response.WriteAsync(result);
    }
}
