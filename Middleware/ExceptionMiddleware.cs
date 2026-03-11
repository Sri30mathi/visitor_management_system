using System.Net;
using System.Text.Json;
using VisitorManagement.API.DTOs;

namespace VisitorManagement.API.Middleware;

/// <summary>
/// Catches unhandled exceptions and converts them to consistent JSON error responses.
/// Registered in Program.cs before all other middleware.
/// </summary>
public class ExceptionMiddleware
{
    private readonly RequestDelegate             _next;
    private readonly ILogger<ExceptionMiddleware> _logger;

    public ExceptionMiddleware(RequestDelegate next, ILogger<ExceptionMiddleware> logger)
    {
        _next   = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext ctx)
    {
        try
        {
            await _next(ctx);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception: {Message}", ex.Message);
            await HandleExceptionAsync(ctx, ex);
        }
    }

    private static async Task HandleExceptionAsync(HttpContext ctx, Exception ex)
    {
        ctx.Response.ContentType = "application/json";

        var (status, message) = ex switch
        {
            KeyNotFoundException        => (HttpStatusCode.NotFound,            ex.Message),
            UnauthorizedAccessException => (HttpStatusCode.Unauthorized,         ex.Message),
            InvalidOperationException   => (HttpStatusCode.BadRequest,           ex.Message),
            ArgumentException           => (HttpStatusCode.BadRequest,           ex.Message),
            _                           => (HttpStatusCode.InternalServerError,  "An unexpected error occurred.")
        };

        ctx.Response.StatusCode = (int)status;

        var error = new ApiError(false, message);
        var json  = JsonSerializer.Serialize(error,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

        await ctx.Response.WriteAsync(json);
    }
}