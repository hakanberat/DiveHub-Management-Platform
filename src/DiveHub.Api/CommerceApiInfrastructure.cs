using System.ComponentModel.DataAnnotations;
using DiveHub.Application;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DiveHub.Api;

public sealed class CommerceExceptionHandler(
    IProblemDetailsService problemDetails,
    ILogger<CommerceExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var status = exception switch
        {
            CommerceException error => error.StatusCode,
            DbUpdateConcurrencyException => StatusCodes.Status409Conflict,
            DbUpdateException => StatusCodes.Status409Conflict,
            _ => 0
        };

        if (status == 0)
            return false;

        if (exception is DbUpdateException)
        {
            logger.LogWarning(
                exception,
                "Commerce persistence conflict at {Path}.",
                httpContext.Request.Path);
        }

        var title = status switch
        {
            StatusCodes.Status401Unauthorized => "Authentication required",
            StatusCodes.Status403Forbidden => "Access denied",
            StatusCodes.Status404NotFound => "Resource not found",
            StatusCodes.Status409Conflict => "The request conflicts with current state",
            _ => "Invalid commerce request"
        };

        var detail = exception is CommerceException commerce
            ? commerce.Message
            : status == StatusCodes.Status409Conflict
                ? "The resource changed or a unique value already exists. Refresh and retry."
                : null;

        httpContext.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails
            {
                Status = status,
                Title = title,
                Detail = detail
            },
            Exception = exception
        });
    }
}

public sealed class DataAnnotationEndpointFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        foreach (var argument in context.Arguments)
            Validate(argument, errors, "request", 0);

        return errors.Count == 0
            ? await next(context)
            : Results.ValidationProblem(errors);
    }

    private static void Validate(
        object? value,
        IDictionary<string, string[]> errors,
        string path,
        int depth)
    {
        if (value is null || depth > 3 || IsFrameworkValue(value))
            return;

        if (value is System.Collections.IEnumerable items && value is not string)
        {
            var index = 0;
            foreach (var item in items)
                Validate(item, errors, $"{path}[{index++}]", depth + 1);
            return;
        }

        if (value.GetType().Namespace != typeof(CommerceException).Namespace)
            return;

        var results = new List<ValidationResult>();
        if (!Validator.TryValidateObject(
                value,
                new ValidationContext(value),
                results,
                validateAllProperties: true))
        {
            foreach (var result in results)
            {
                var members = result.MemberNames.DefaultIfEmpty(path);
                foreach (var member in members)
                {
                    var key = member == path ? path : $"{path}.{member}";
                    errors[key] = [result.ErrorMessage ?? "Invalid value."];
                }
            }
        }

        foreach (var property in value.GetType().GetProperties())
        {
            if (property.PropertyType == typeof(string) ||
                property.PropertyType.IsValueType)
            {
                continue;
            }

            Validate(
                property.GetValue(value),
                errors,
                $"{path}.{property.Name}",
                depth + 1);
        }
    }

    private static bool IsFrameworkValue(object value) => value is
        HttpContext or
        CancellationToken or
        System.Security.Claims.ClaimsPrincipal or
        IServiceProvider;
}
