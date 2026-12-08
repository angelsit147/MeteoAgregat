using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace MeteoAgregat.Infrastructure.Configuration;

public sealed class DatabaseOptions
{
    public string? ConnectionString
    {
        get; set;
    }
    public int CommandTimeoutSeconds { get; set; } = 5;
    public int HealthTimeoutSeconds { get; set; } = 3;
}

// Параметри SQL перевіряються при запуску без включення рядка підключення до помилок.
public sealed class DatabaseOptionsValidator : IValidateOptions<DatabaseOptions>
{
    public ValidateOptionsResult Validate(string? name, DatabaseOptions options)
    {
        List<string> failures = [];
        if (options.CommandTimeoutSeconds is < 1 or > 30)
            failures.Add("Database:CommandTimeoutSeconds має бути від 1 до 30.");
        if (options.HealthTimeoutSeconds is < 1 or > 10)
            failures.Add("Database:HealthTimeoutSeconds має бути від 1 до 10.");

        if (!string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            try
            {
                var connection = new SqlConnectionStringBuilder(options.ConnectionString);
                if (
                    string.IsNullOrWhiteSpace(connection.DataSource)
                    || string.IsNullOrWhiteSpace(connection.InitialCatalog)
                )
                    failures.Add("ConnectionStrings:MeteoAgregat має містити Server і Database.");
            }
            catch (ArgumentException)
            {
                failures.Add("ConnectionStrings:MeteoAgregat має некоректний формат SQL Server.");
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
