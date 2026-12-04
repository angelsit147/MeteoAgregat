using System.Diagnostics;
using Microsoft.Data.SqlClient;

namespace MeteoAgregat.IntegrationTests;

internal static class SqlFixtureTrace
{
    public static async Task Step(string database, string test, string stage, Func<Task> action)
    {
        var timer = Stopwatch.StartNew();
        CausalTrace.Write(
            "fixture.begin",
            new
            {
                id = CausalTrace.Current.Value,
                database,
                test,
                stage,
            }
        );
        try
        {
            await action();
            CausalTrace.Write(
                "fixture.end",
                new
                {
                    id = CausalTrace.Current.Value,
                    database,
                    test,
                    stage,
                    elapsedMs = timer.ElapsedMilliseconds,
                }
            );
            Console.Error.WriteLine(
                $"SQL_FIXTURE test={test} database={database} stage={stage} elapsedMs={timer.ElapsedMilliseconds} result=ok"
            );
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                $"SQL_FIXTURE test={test} database={database} stage={stage} elapsedMs={timer.ElapsedMilliseconds} result=failed error={(error as SqlException)?.Number} kind={(stage.Contains("Open") ? "connect" : "execute-or-lifecycle")}"
            );
            throw;
        }
    }

    public static async Task Sample(string connectionString, int databaseId)
    {
        var settings = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = "master",
            ConnectTimeout = 2,
            Pooling = false,
        };
        try
        {
            await using var connection = new SqlConnection(settings.ConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandTimeout = 2;
            command.CommandText =
                "SELECT session_id, blocking_session_id, wait_type, wait_time FROM sys.dm_exec_requests WHERE database_id=@db; SELECT session_id, open_transaction_count FROM sys.dm_exec_sessions WHERE program_name=@app AND open_transaction_count>0; SELECT physical_memory_in_use_kb,process_physical_memory_low,process_virtual_memory_low FROM sys.dm_os_process_memory; SELECT available_physical_memory_kb,system_memory_state_desc FROM sys.dm_os_sys_memory;";
            command.Parameters.AddWithValue("@db", databaseId);
            command.Parameters.AddWithValue("@app", settings.ApplicationName);
            await using var rows = await command.ExecuteReaderAsync();
            do
            {
                while (await rows.ReadAsync())
                    Console.Error.WriteLine(
                        "SQL_FIXTURE_SAMPLE "
                            + string.Join(
                                " ",
                                Enumerable
                                    .Range(0, rows.FieldCount)
                                    .Select(i => $"{rows.GetName(i)}={rows.GetValue(i)}")
                            )
                    );
            } while (await rows.NextResultAsync());
        }
        catch (SqlException error)
        {
            Console.Error.WriteLine($"SQL_FIXTURE_SAMPLE unavailable error={error.Number}");
        }
    }
}
