using System.Reflection;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Webhooks.API.Model;

namespace Webhooks.API.Extensions;

public static class ApiValidationExtensions
{
    public static IServiceCollection AddApiValidation(this IServiceCollection services)
    {
        services.Configure<ApiBehaviorOptions>(options =>
        {
            options.InvalidModelStateResponseFactory = context =>
            {
                var parameter = context.ActionDescriptor.Parameters.FirstOrDefault();
                var modelType = parameter?.ParameterType;

                var errors = context.ModelState
                    .Where(x => x.Value?.Errors.Count > 0)
                    .Select(x =>
                    {
                        var propertyName = x.Key;
                        var property = modelType?.GetProperty(propertyName);
                        var jsonPropertyName = property?
                            .GetCustomAttribute<JsonPropertyNameAttribute>()?
                            .Name;

                        return new
                        {
                            Attribute = jsonPropertyName ?? propertyName,
                            Errors = x.Value?.Errors.Select(e => e.ErrorMessage)
                        };
                    });

                var response = ApiResponse<object>.Failure(
                    "VALIDATION_ERROR",
                    "One or more validation errors occurred.",
                    new { Errors = errors });

                return new BadRequestObjectResult(response);
            };
        });

        return services;
    }
}
