using System.Diagnostics;
using MeteoAgregat.Core.Accounts;
using MeteoAgregat.Core.Locations;
using MeteoAgregat.Core.Weather.Aggregation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace MeteoAgregat.Web.Middleware;

// Винятки компонентів перетворюються на узгоджені HTTP-помилки без внутрішніх деталей.
public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext context,
        Exception exception,
        CancellationToken cancellationToken
    )
    {
        // Для вже скасованого HTTP-запиту нове повідомлення про помилку не формується.
        if (exception is OperationCanceledException && context.RequestAborted.IsCancellationRequested)
            return true;
        if (exception is AccountException account)
        {
            var (accountStatus, code, title) = account.Error switch
            {
                AccountError.DuplicateEmail => (409, "email_exists", "Обліковий запис із цією поштою вже існує."),
                AccountError.InvalidCredentials => (401, "invalid_credentials", "Неправильний логін або пароль."),
                AccountError.IncorrectCurrentPassword => (
                    400,
                    "incorrect_current_password",
                    "Поточний пароль неправильний."
                ),
                AccountError.Unauthorized => (401, "authentication_required", "Потрібно увійти до облікового запису."),
                AccountError.ResetInvalid => (400, "reset_invalid", "Посилання відновлення недійсне або прострочене."),
                AccountError.Conflict => (
                    409,
                    "concurrency_conflict",
                    "Дані вже змінено. Оновіть їх і повторіть запит."
                ),
                AccountError.NotFound => (404, "location_not_found", "Локацію не знайдено."),
                AccountError.FavoriteLimitReached => (
                    409,
                    "favorite_limit_reached",
                    "Можна зберегти до 5 обраних міст. Видаліть одне з них, щоб додати нове."
                ),
                AccountError.StorageUnavailable => (
                    503,
                    "account_storage_unavailable",
                    "Сховище облікових записів тимчасово недоступне."
                ),
                _ => (400, "validation_failed", "Перевірте введені дані та правила пароля."),
            };
            context.Response.StatusCode = accountStatus;
            context.Response.Headers.CacheControl = "no-store";
            logger.LogWarning(
                "Account operation failed: {Category}; TraceId {TraceId}",
                account.Error,
                Activity.Current?.Id ?? context.TraceIdentifier
            );
            await ApiErrors.WriteAsync(
                context,
                new ProblemDetails
                {
                    Status = accountStatus,
                    Title = title,
                    Extensions = { ["code"] = code },
                }
            );
            return true;
        }

        if (exception is ForecastException forecast)
        {
            var (statusCode, code, title) = forecast.Error switch
            {
                ForecastError.InvalidLocation => (400, "validation_failed", "Перевірте ідентифікатор локації."),
                ForecastError.NotFound => (404, "location_not_found", "Локацію не знайдено."),
                ForecastError.StorageUnavailable => (
                    503,
                    "location_storage_unavailable",
                    "Сховище локацій тимчасово недоступне."
                ),
                _ => (503, "forecast_unavailable", "Прогноз тимчасово недоступний."),
            };
            logger.LogWarning(
                "Forecast failed: {Category}; TraceId {TraceId}",
                forecast.Error,
                Activity.Current?.Id ?? context.TraceIdentifier
            );
            context.Response.StatusCode = statusCode;
            context.Response.Headers.CacheControl = "no-store";
            await ApiErrors.WriteAsync(
                context,
                new ProblemDetails
                {
                    Status = statusCode,
                    Title = title,
                    Type = $"https://httpstatuses.io/{statusCode}",
                    Extensions = { ["code"] = code },
                }
            );
            return true;
        }

        if (exception is LocationException location)
        {
            var (httpStatus, code, title) = location.Error switch
            {
                LocationError.InvalidRequest => (400, "validation_failed", "Перевірте пошуковий запит або координати."),
                LocationError.NotFound => (404, "location_not_found", "Населений пункт не знайдено."),
                LocationError.GeocodingTimeout => (504, "geocoding_timeout", "Сервіс геокодування не відповів вчасно."),
                LocationError.InvalidProviderResponse => (
                    502,
                    "geocoding_invalid_response",
                    "Сервіс геокодування повернув некоректні дані."
                ),
                LocationError.ProviderRateLimited => (
                    503,
                    "geocoding_rate_limited",
                    "Ліміт сервісу геокодування вичерпано. Спробуйте пізніше."
                ),
                LocationError.StorageUnavailable => (
                    503,
                    "location_storage_unavailable",
                    "Сховище локацій тимчасово недоступне."
                ),
                LocationError.ProviderNotConfigured => (
                    503,
                    "geocoding_not_configured",
                    "Визначення назви місця не налаштовано."
                ),
                LocationError.ProviderCredentialsRejected => (
                    502,
                    "geocoding_credentials_rejected",
                    "Сервіс визначення назви місця відхилив доступ."
                ),
                _ => (503, "geocoding_unavailable", "Сервіс геокодування тимчасово недоступний."),
            };
            logger.LogWarning(
                "Location request failed: {Category}; TraceId {TraceId}",
                location.Error,
                Activity.Current?.Id ?? context.TraceIdentifier
            );
            context.Response.StatusCode = httpStatus;
            context.Response.Headers.CacheControl = "no-store";
            await ApiErrors.WriteAsync(
                context,
                new ProblemDetails
                {
                    Status = httpStatus,
                    Title = title,
                    Type = $"https://httpstatuses.io/{httpStatus}",
                    Extensions = { ["code"] = code },
                }
            );
            return true;
        }

        // Неочікуваний виняток журналюється за типом без розкриття його повного тексту клієнту.
        var status = exception is BadHttpRequestException badRequest ? badRequest.StatusCode : 500;

        logger.LogError(
            "Request failed with {ExceptionType}; TraceId {TraceId}",
            exception.GetType().Name,
            Activity.Current?.Id ?? context.TraceIdentifier
        );
        context.Response.StatusCode = status;
        await ApiErrors.WriteAsync(
            context,
            new ProblemDetails
            {
                Status = status,
                Title = status == 500 ? "Внутрішня помилка сервера." : ApiErrors.Title(status),
                Type = $"https://httpstatuses.io/{status}",
                Extensions = { ["code"] = status == 500 ? "internal_error" : ApiErrors.Code(status) },
            }
        );
        return true;
    }
}
