using System.Text.Json;
using System.Text.Json.Serialization;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Web.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;

namespace MeteoAgregat.Web.OpenApi;

// OpenAPI-схеми узгоджуються з JSON-серіалізацією та фактичними правилами HTTP-доступу.
public static class ApiContractDocumentation
{
    public static void Configure(OpenApiOptions options)
    {
        options.AddSchemaTransformer(
            (schema, context, token) =>
            {
                var type = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) ?? context.JsonTypeInfo.Type;
                if (type.IsEnum)
                {
                    var json = context
                        .ApplicationServices.GetRequiredService<IOptions<JsonOptions>>()
                        .Value.JsonSerializerOptions;
                    var values = Enum.GetValues(type)
                        .Cast<object>()
                        .Select(v => JsonSerializer.SerializeToNode(v, type, json)!)
                        .ToList();
                    var nullable = (schema.Type & JsonSchemaType.Null) == JsonSchemaType.Null;
                    schema.Type =
                        values[0].GetValueKind() == JsonValueKind.String
                            ? JsonSchemaType.String
                            : JsonSchemaType.Integer;
                    if (nullable)
                    {
                        schema.Type |= JsonSchemaType.Null;
                        values.Add(null!);
                    }

                    schema.Enum = values;
                    schema.Format = null;
                }

                if (type == typeof(ResolveLocationRequest))
                {
                    var json = context
                        .ApplicationServices.GetRequiredService<IOptions<JsonOptions>>()
                        .Value.JsonSerializerOptions;
                    var coordinateType = JsonSchemaType.Number;
                    if (json.NumberHandling.HasFlag(JsonNumberHandling.AllowReadingFromString))
                        coordinateType |= JsonSchemaType.String;

                    schema.Required = new HashSet<string>();
                    schema.Description =
                        "Один режим: provider/externalId або lat/lon. Обидва значення обраної пари обов’язкові й не null; інша пара відсутня або null.";
                    schema.OneOf =
                    [
                        new OpenApiSchema
                        {
                            Required = new HashSet<string> { "provider", "externalId" },
                            Properties = new Dictionary<string, IOpenApiSchema>
                            {
                                ["provider"] = new OpenApiSchema { Type = JsonSchemaType.String },
                                ["externalId"] = new OpenApiSchema { Type = JsonSchemaType.String },
                                ["lat"] = new OpenApiSchema { Type = JsonSchemaType.Null },
                                ["lon"] = new OpenApiSchema { Type = JsonSchemaType.Null },
                            },
                        },
                        new OpenApiSchema
                        {
                            Required = new HashSet<string> { "lat", "lon" },
                            Properties = new Dictionary<string, IOpenApiSchema>
                            {
                                ["lat"] = new OpenApiSchema { Type = coordinateType },
                                ["lon"] = new OpenApiSchema { Type = coordinateType },
                                ["provider"] = new OpenApiSchema { Type = JsonSchemaType.Null },
                                ["externalId"] = new OpenApiSchema { Type = JsonSchemaType.Null },
                            },
                        },
                    ];
                }

                return Task.CompletedTask;
            }
        );
        options.AddDocumentTransformer(
            (document, context, token) =>
            {
                document.Components ??= new();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes["SessionCookie"] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.ApiKey,
                    In = ParameterLocation.Cookie,
                    Name = AccountSecurity.CookieName,
                    Description =
                        "Захищена HttpOnly/Secure cookie встановлюється login; browser передає її автоматично. SQL ticket перевіряється сервером.",
                };
                document.Components.SecuritySchemes["CsrfToken"] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.ApiKey,
                    In = ParameterLocation.Header,
                    Name = "X-CSRF-TOKEN",
                    Description =
                        "requestToken із GET /api/auth/csrf або /api/locations/csrf. Після зміни identity отримати новий bootstrap.",
                };
                document.Components.SecuritySchemes["CsrfCookie"] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.ApiKey,
                    In = ParameterLocation.Cookie,
                    Name = "MeteoAgregat.Csrf",
                    Description =
                        "HttpOnly/Secure cookie встановлюється CSRF bootstrap і передається разом із відповідним X-CSRF-TOKEN.",
                };
                return Task.CompletedTask;
            }
        );
        // Вимоги cookie й CSRF визначаються за метаданими кінцевих точок API.
        options.AddOperationTransformer(
            (operation, context, token) =>
            {
                if (
                    context.Description.ActionDescriptor.RouteValues.TryGetValue(
                        "controller",
                        out var favoriteController
                    )
                    && favoriteController == "Favorites"
                )
                    foreach (var response in operation.Responses ?? [])
                        if (response.Key.StartsWith('2') && response.Value is OpenApiResponse typedResponse)
                        {
                            typedResponse.Headers ??= new Dictionary<string, IOpenApiHeader>();
                            typedResponse.Headers["X-Meteo-UserId"] = new OpenApiHeader
                            {
                                Description =
                                    "Поточний власник відповіді для перевірки зміни identity між вкладками; не приймається як авторизація запиту.",
                                Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
                            };
                        }

                if (
                    context.Description.ActionDescriptor.RouteValues.TryGetValue("controller", out var controller)
                    && controller == "Favorites"
                    && context.Description.HttpMethod == "PUT"
                )
                {
                    operation.Summary =
                        "Зберегти локацію в обраному (максимум 5 нових записів; повторний PUT ідемпотентний).";
                    if (operation.Responses?.TryGetValue("409", out var conflict) == true)
                        conflict.Description =
                            "favorite_limit_reached: уже збережено 5 або більше міст; старі записи збережені. Також можливий concurrency_conflict.";
                }

                var metadata = context.Description.ActionDescriptor.EndpointMetadata;
                var authenticated =
                    metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any();
                var accountFilter = metadata
                    .OfType<ServiceFilterAttribute>()
                    .Any(x => x.ServiceType == typeof(AccountRequestFilter));
                var write = context.Description.HttpMethod is "POST" or "PUT" or "DELETE" or "PATCH";
                var csrf = write && (accountFilter || context.Description.RelativePath == "api/locations/resolve");
                if (authenticated || csrf)
                {
                    var requirement = new OpenApiSecurityRequirement();
                    if (authenticated)
                        requirement.Add(new OpenApiSecuritySchemeReference("SessionCookie", context.Document), []);
                    if (csrf)
                    {
                        requirement.Add(new OpenApiSecuritySchemeReference("CsrfToken", context.Document), []);
                        requirement.Add(new OpenApiSecuritySchemeReference("CsrfCookie", context.Document), []);
                    }

                    operation.Security = [requirement];
                }

                if (csrf)
                {
                    operation.Parameters ??= [];
                    operation.Parameters.Add(
                        new OpenApiParameter
                        {
                            Name = "X-CSRF-TOKEN",
                            In = ParameterLocation.Header,
                            Required = true,
                            Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                            Description =
                                "requestToken актуального CSRF bootstrap; cookie зберігається в тій самій сесії.",
                        }
                    );
                    operation.Description = (
                        operation.Description
                        + "\nПотрібні CSRF header і cookie з bootstrap. Cookie/токени не передавати у URL чи логи."
                    ).Trim();
                    if (accountFilter)
                    {
                        operation.Parameters.Add(
                            new OpenApiParameter
                            {
                                Name = "Origin",
                                In = ParameterLocation.Header,
                                Required = false,
                                Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                                Description =
                                    "Якщо присутній, повинен збігатися зі scheme/host/port сервера; cross-site Origin або Sec-Fetch-Site відхиляються.",
                            }
                        );
                    }
                }

                return Task.CompletedTask;
            }
        );
    }
}
