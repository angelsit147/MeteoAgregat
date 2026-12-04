using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace MeteoAgregat.IntegrationTests;

public sealed class SqlDiagnostics : DbCommandInterceptor
{
    public static readonly SqlDiagnostics Instance = new();

    public override Task CommandFailedAsync(
        DbCommand command,
        CommandErrorEventData data,
        CancellationToken token = default
    )
    {
        Report(command, data);
        return Task.CompletedTask;
    }

    public override void CommandFailed(DbCommand command, CommandErrorEventData data) => Report(command, data);

    private static void Report(DbCommand command, CommandErrorEventData data) =>
        Console.Error.WriteLine(
            $"SQL_DIAGNOSTIC stage={data.ExecuteMethod} database={command.Connection?.Database} "
                + $"state={command.Connection?.State} elapsedMs={data.Duration.TotalMilliseconds:F0} "
                + $"error={(data.Exception as SqlException)?.Number} clientId={(data.Exception as SqlException)?.ClientConnectionId}"
        );
}

public sealed class SqlConnectionDiagnostics : DbConnectionInterceptor
{
    public static readonly SqlConnectionDiagnostics Instance = new();

    public override void ConnectionFailed(DbConnection connection, ConnectionErrorEventData data) =>
        Report(connection, data);

    public override Task ConnectionFailedAsync(
        DbConnection connection,
        ConnectionErrorEventData data,
        CancellationToken token = default
    )
    {
        Report(connection, data);
        return Task.CompletedTask;
    }

    private static void Report(DbConnection connection, ConnectionErrorEventData data) =>
        Console.Error.WriteLine(
            $"SQL_DIAGNOSTIC stage=Open database={connection.Database} state={connection.State} "
                + $"elapsedMs={data.Duration.TotalMilliseconds:F0} error={(data.Exception as SqlException)?.Number}"
        );
}
