using System;
using Microsoft.EntityFrameworkCore.Migrations;
#nullable disable
namespace MeteoAgregat.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc/>
    public partial class MetHttpCacheMetadata : Migration
    {
        /// <inheritdoc/>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "ValidatedAtUtc",
                table: "ProviderResponses",
                type: "datetimeoffset",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetimeoffset"
            );
            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "HttpExpiresAtUtc",
                table: "ProviderResponses",
                type: "datetimeoffset",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetimeoffset"
            );
            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "DownloadedAtUtc",
                table: "ProviderResponses",
                type: "datetimeoffset",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetimeoffset"
            );
            migrationBuilder.AlterColumn<string>(
                name: "BodyJson",
                table: "ProviderResponses",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)"
            );
            migrationBuilder.AddColumn<DateTimeOffset>(name: "FreshUntilUtc", table: "ProviderResponses", type: "datetimeoffset", nullable: true);
            migrationBuilder.AddColumn<DateTimeOffset>(name: "LastAccessedAtUtc", table: "ProviderResponses", type: "datetimeoffset", nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "LastFailure",
                table: "ProviderResponses",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true
            );
            migrationBuilder.AddColumn<int>(name: "LastHttpStatusCode", table: "ProviderResponses", type: "int", nullable: true);
            migrationBuilder.AddColumn<bool>(
                name: "RequestPending",
                table: "ProviderResponses",
                type: "bit",
                nullable: false,
                defaultValue: false
            );
            migrationBuilder.AddColumn<int>(name: "ResponseAgeSeconds", table: "ProviderResponses", type: "int", nullable: true);
            migrationBuilder.AddColumn<DateTimeOffset>(name: "ResponseDateAtUtc", table: "ProviderResponses", type: "datetimeoffset", nullable: true);
            migrationBuilder.CreateIndex(
                name: "IX_ProviderResponses_LastAccessedAtUtc",
                table: "ProviderResponses",
                column: "LastAccessedAtUtc"
            );
            migrationBuilder.AddCheckConstraint(
                name: "CK_ProviderResponses_Size",
                table: "ProviderResponses",
                sql: "DATALENGTH([BodyJson]) <= 4194304"
            );
            migrationBuilder.AddCheckConstraint(
                name: "CK_ProviderResponses_Time",
                table: "ProviderResponses",
                sql: "([FreshUntilUtc] IS NULL OR [HttpExpiresAtUtc] IS NULL OR [FreshUntilUtc] <= [HttpExpiresAtUtc]) AND ([ValidatedAtUtc] IS NULL OR [DownloadedAtUtc] IS NULL OR [ValidatedAtUtc] >= [DownloadedAtUtc]) AND ([ResponseAgeSeconds] IS NULL OR [ResponseAgeSeconds] >= 0)"

            );
        }

        /// <inheritdoc/>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The old schema cannot represent failure/in-flight records without a downloaded body.
            // Refuse a lossy downgrade instead of inventing JSON, download times or HTTP expiry.
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [ProviderResponses] WHERE [BodyJson] IS NULL OR
                    [DownloadedAtUtc] IS NULL OR [ValidatedAtUtc] IS NULL OR [HttpExpiresAtUtc] IS NULL)
                    THROW 51000, N'Відкат зупинено: стара схема не може зберегти неповні HTTP-метадані кешу. Спочатку відновіть стан кешу; дані не вилучено.', 1;
                """

            );
            migrationBuilder.DropIndex(name: "IX_ProviderResponses_LastAccessedAtUtc", table: "ProviderResponses");
            migrationBuilder.DropCheckConstraint(name: "CK_ProviderResponses_Size", table: "ProviderResponses");
            migrationBuilder.DropCheckConstraint(name: "CK_ProviderResponses_Time", table: "ProviderResponses");
            migrationBuilder.DropColumn(name: "FreshUntilUtc", table: "ProviderResponses");
            migrationBuilder.DropColumn(name: "LastAccessedAtUtc", table: "ProviderResponses");
            migrationBuilder.DropColumn(name: "LastFailure", table: "ProviderResponses");
            migrationBuilder.DropColumn(name: "LastHttpStatusCode", table: "ProviderResponses");
            migrationBuilder.DropColumn(name: "RequestPending", table: "ProviderResponses");
            migrationBuilder.DropColumn(name: "ResponseAgeSeconds", table: "ProviderResponses");
            migrationBuilder.DropColumn(name: "ResponseDateAtUtc", table: "ProviderResponses");
            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "ValidatedAtUtc",
                table: "ProviderResponses",
                type: "datetimeoffset",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetimeoffset",
                oldNullable: true

            );
            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "HttpExpiresAtUtc",
                table: "ProviderResponses",
                type: "datetimeoffset",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetimeoffset",
                oldNullable: true

            );
            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "DownloadedAtUtc",
                table: "ProviderResponses",
                type: "datetimeoffset",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                oldClrType: typeof(DateTimeOffset),
                oldType: "datetimeoffset",
                oldNullable: true

            );
            migrationBuilder.AlterColumn<string>(
                name: "BodyJson",
                table: "ProviderResponses",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true
            );
        }
    }
}