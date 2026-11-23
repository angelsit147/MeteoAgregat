using System;
using Microsoft.EntityFrameworkCore.Migrations;
#nullable disable
namespace MeteoAgregat.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc/>
    public partial class MetRequestInterval : Migration
    {
        /// <inheritdoc/>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(name: "LastRequestAtUtc", table: "ProviderResponses", type: "datetimeoffset", nullable: true);
            // Only complete successful responses have a trustworthy request-completion bound.
            // Leave uncertain historical failures/pending intents untouched: application recovery fails closed.
            migrationBuilder.Sql("""
                UPDATE [ProviderResponses]
                SET [LastRequestAtUtc] = [ValidatedAtUtc],
                    [NextAllowedRequestAtUtc] = CASE
                        WHEN DATEADD(minute, 180, [ValidatedAtUtc]) > [NextAllowedRequestAtUtc]
                        THEN DATEADD(minute, 180, [ValidatedAtUtc]) ELSE [NextAllowedRequestAtUtc] END
                WHERE [ProviderId] = 'met-norway' AND [RequestPending] = 0 AND [LastFailure] = 'None'
                  AND [LastHttpStatusCode] IN (200, 304) AND [DownloadedAtUtc] IS NOT NULL
                  AND [ValidatedAtUtc] >= [DownloadedAtUtc] AND [ValidatedAtUtc] < '9999-12-30';
                """);
        }

        /// <inheritdoc/>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [ProviderResponses] WHERE [ProviderId] = 'met-norway')
                    THROW 51000, 'Cannot remove MET request timing metadata while provider cache records exist.', 1;
                """);
            migrationBuilder.DropColumn(name: "LastRequestAtUtc", table: "ProviderResponses");
        }
    }
}