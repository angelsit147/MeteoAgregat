using MeteoAgregat.Core.Accounts;
using MeteoAgregat.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace MeteoAgregat.Infrastructure.Identity;

internal static class AccountDatabase
{
    // Блокування оновлення утримується транзакцією для узгодження операцій облікового запису.
    public static Task<ApplicationUser?> LockEmail(MeteoDbContext db, string normalized, CancellationToken token) =>
        db
            .Users.FromSqlInterpolated(
                $"SELECT * FROM [AspNetUsers] WITH (UPDLOCK,HOLDLOCK) WHERE [NormalizedEmail]={normalized}"
            )
            .SingleOrDefaultAsync(token);

    public static Task<ApplicationUser?> LockUser(MeteoDbContext db, Guid id, CancellationToken token) =>
        db
            .Users.FromSqlInterpolated($"SELECT * FROM [AspNetUsers] WITH (UPDLOCK,HOLDLOCK) WHERE [Id]={id}")
            .SingleOrDefaultAsync(token);

    // Помилки SQL і конкурентних змін переводяться до типізованих облікових відмов.
    public static async Task<T> Guard<T>(Func<Task<T>> work)
    {
        try
        {
            return await work();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new AccountException(AccountError.Conflict);
        }
        catch (Exception e)
            when (e is SqlException { Number: 2601 or 2627 }
                || e is DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } }
            )
        {
            throw new AccountException(AccountError.Conflict);
        }
        catch (Exception e) when (e is SqlException or DbUpdateException)
        {
            throw new AccountException(AccountError.StorageUnavailable);
        }
    }
}
