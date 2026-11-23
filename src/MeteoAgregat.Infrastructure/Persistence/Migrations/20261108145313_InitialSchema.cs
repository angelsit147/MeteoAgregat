using System;
using Microsoft.EntityFrameworkCore.Migrations;
#nullable disable
namespace MeteoAgregat.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc/>
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc/>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AspNetRoles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    NormalizedName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table => {
                    table.PrimaryKey("PK_AspNetRoles", x => x.Id);
                }
            );
            migrationBuilder.CreateTable(
                name: "AspNetUsers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    TermsVersion = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    TermsAcceptedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UserName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    NormalizedUserName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: false),
                    NormalizedEmail = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: false),
                    EmailConfirmed = table.Column<bool>(type: "bit", nullable: false),
                    PasswordHash = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SecurityStamp = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    PhoneNumber = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    PhoneNumberConfirmed = table.Column<bool>(type: "bit", nullable: false),
                    TwoFactorEnabled = table.Column<bool>(type: "bit", nullable: false),
                    LockoutEnd = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LockoutEnabled = table.Column<bool>(type: "bit", nullable: false),
                    AccessFailedCount = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table => {
                    table.PrimaryKey("PK_AspNetUsers", x => x.Id);
                    table.CheckConstraint("CK_Users_DisplayName", "LEN([DisplayName]) BETWEEN 1 AND 80");
                    table.CheckConstraint("CK_Users_TermsVersion", "LEN([TermsVersion]) > 0");
                }
            );
            migrationBuilder.CreateTable(
                name: "ForecastSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CacheKey = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    Latitude = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: false),
                    Longitude = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: false),
                    TimeZoneId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    LocalStartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    AlgorithmVersion = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ProviderConfigVersion = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CollectionStartedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    AggregatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CoverageJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ProvenanceJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table => {
                    table.PrimaryKey("PK_ForecastSnapshots", x => x.Id);
                    table.CheckConstraint("CK_Snapshots_Coordinates", "[Latitude] BETWEEN -90 AND 90 AND [Longitude] BETWEEN -180 AND 180");
                    table.CheckConstraint(
                    "CK_Snapshots_Expiry",
                    "[AggregatedAtUtc] >= [CollectionStartedAtUtc] AND [ExpiresAtUtc] > [AggregatedAtUtc] AND [ExpiresAtUtc] <= DATEADD(minute, 60, [CollectionStartedAtUtc])"

                    );
                    table.CheckConstraint(
                    "CK_Snapshots_Key",
                    "LEN([CacheKey]) > 0 AND LEN([TimeZoneId]) > 0 AND LEN([AlgorithmVersion]) > 0 AND LEN([ProviderConfigVersion]) > 0"

                    );
                    table.CheckConstraint("CK_Snapshots_Metadata", "ISJSON([CoverageJson]) = 1 AND ISJSON([ProvenanceJson]) = 1");
                    table.CheckConstraint("CK_Snapshots_Status", "[Status] BETWEEN 0 AND 2");
                }

            );
            migrationBuilder.CreateTable(
                name: "Locations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GeocodingProvider = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    ExternalId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    CoordinateKey = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    AdminRegion = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CountryCode = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: true),
                    Latitude = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: false),
                    Longitude = table.Column<decimal>(type: "decimal(7,4)", precision: 7, scale: 4, nullable: false),
                    TimeZoneId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    TimeZoneSource = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table => {
                    table.PrimaryKey("PK_Locations", x => x.Id);
                    table.CheckConstraint("CK_Locations_CoordinateKey", "LEN([CoordinateKey]) > 0");
                    table.CheckConstraint("CK_Locations_Coordinates", "[Latitude] BETWEEN -90 AND 90 AND [Longitude] BETWEEN -180 AND 180");
                    table.CheckConstraint(
                    "CK_Locations_Identity",
                    "([GeocodingProvider] IS NULL AND [ExternalId] IS NULL) OR (LEN([GeocodingProvider]) > 0 AND LEN([ExternalId]) > 0 AND [GeocodingProvider] IS NOT NULL AND [ExternalId] IS NOT NULL)"

                    );
                }

            );
            migrationBuilder.CreateTable(
                name: "ProviderResponses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProviderId = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    EndpointVersion = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CoordinateKey = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    AltitudeKey = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    BodyJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    BodySchemaVersion = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    LastModifiedHeader = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    HttpExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PayloadUpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DownloadedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ValidatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    NextAllowedRequestAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table => {
                    table.PrimaryKey("PK_ProviderResponses", x => x.Id);
                    table.CheckConstraint("CK_ProviderResponses_Body", "ISJSON([BodyJson]) = 1");
                    table.CheckConstraint(
                    "CK_ProviderResponses_Key",
                    "LEN([ProviderId]) > 0 AND LEN([EndpointVersion]) > 0 AND LEN([CoordinateKey]) > 0 AND LEN([AltitudeKey]) > 0 AND LEN([BodySchemaVersion]) > 0"

                    );
                }

            );
            migrationBuilder.CreateTable(
                name: "AspNetRoleClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                    RoleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClaimType = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ClaimValue = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table => {
                    table.PrimaryKey("PK_AspNetRoleClaims", x => x.Id);
                    table.ForeignKey(
                    name: "FK_AspNetRoleClaims_AspNetRoles_RoleId",
                    column: x => x.RoleId,
                    principalTable: "AspNetRoles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade
                    );
                }
            );
            migrationBuilder.CreateTable(
                name: "AspNetUserClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClaimType = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ClaimValue = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table => {
                    table.PrimaryKey("PK_AspNetUserClaims", x => x.Id);
                    table.ForeignKey(
                    name: "FK_AspNetUserClaims_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade
                    );
                }
            );
            migrationBuilder.CreateTable(
                name: "AspNetUserLogins",
                columns: table => new
                {
                    LoginProvider = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    ProviderKey = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    ProviderDisplayName = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table => {
                    table.PrimaryKey("PK_AspNetUserLogins", x => new { x.LoginProvider, x.ProviderKey });
                    table.ForeignKey(
                    name: "FK_AspNetUserLogins_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade
                    );
                }
            );
            migrationBuilder.CreateTable(
                name: "AspNetUserRoles",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RoleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table => {
                    table.PrimaryKey("PK_AspNetUserRoles", x => new { x.UserId, x.RoleId });
                    table.ForeignKey(
                    name: "FK_AspNetUserRoles_AspNetRoles_RoleId",
                    column: x => x.RoleId,
                    principalTable: "AspNetRoles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade
                    );
                    table.ForeignKey(
                    name: "FK_AspNetUserRoles_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade
                    );
                }
            );
            migrationBuilder.CreateTable(
                name: "AspNetUserTokens",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LoginProvider = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Value = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table => {
                    table.PrimaryKey("PK_AspNetUserTokens", x => new { x.UserId, x.LoginProvider, x.Name });
                    table.ForeignKey(
                    name: "FK_AspNetUserTokens_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade
                    );
                }
            );
            migrationBuilder.CreateTable(
                name: "AuthTickets",
                columns: table => new
                {
                    KeyHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProtectedTicket = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastActivityAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    AbsoluteExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table => {
                    table.PrimaryKey("PK_AuthTickets", x => x.KeyHash);
                    table.CheckConstraint("CK_Tickets_KeyHash", "DATALENGTH([KeyHash]) = 64 AND [KeyHash] NOT LIKE '%[^0-9a-fA-F]%'");
                    table.CheckConstraint(
                    "CK_Tickets_Lifetime",
                    "[LastActivityAtUtc] >= [CreatedAtUtc] AND [AbsoluteExpiresAtUtc] > [LastActivityAtUtc]"
                    );
                    table.CheckConstraint("CK_Tickets_Payload", "DATALENGTH([ProtectedTicket]) > 0");
                    table.ForeignKey(
                    name: "FK_AuthTickets_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade
                    );
                }

            );
            migrationBuilder.CreateTable(
                name: "PasswordResetStates",
                columns: table => new
                {
                    TokenDigest = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ConsumedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)

                },
                constraints: table => {
                    table.PrimaryKey("PK_PasswordResetStates", x => x.TokenDigest);
                    table.CheckConstraint("CK_Reset_Digest", "DATALENGTH([TokenDigest]) = 64 AND [TokenDigest] NOT LIKE '%[^0-9a-fA-F]%'");
                    table.CheckConstraint(
                    "CK_Reset_Lifetime",
                    "[ExpiresAtUtc] > [CreatedAtUtc] AND ([ConsumedAtUtc] IS NULL OR [ConsumedAtUtc] >= [CreatedAtUtc])"
                    );
                    table.ForeignKey(
                    name: "FK_PasswordResetStates_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade
                    );
                }

            );
            migrationBuilder.CreateTable(
                name: "ForecastPoints",
                columns: table => new
                {
                    SnapshotId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ValidAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    TemperatureC = table.Column<double>(type: "float", nullable: true),
                    FeelsLikeC = table.Column<double>(type: "float", nullable: true),
                    WindSpeedMs = table.Column<double>(type: "float", nullable: true),
                    HumidityPct = table.Column<double>(type: "float", nullable: true),
                    CloudCoverPct = table.Column<double>(type: "float", nullable: true),
                    SeaLevelPressureHpa = table.Column<double>(type: "float", nullable: true),
                    VisibilityM = table.Column<double>(type: "float", nullable: true),
                    Condition = table.Column<int>(type: "int", nullable: true),
                    IsDay = table.Column<bool>(type: "bit", nullable: true),
                    ProvenanceJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    QualityFlagsJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table => {
                    table.PrimaryKey("PK_ForecastPoints", x => new { x.SnapshotId, x.ValidAtUtc });
                    table.CheckConstraint("CK_Points_Clouds", "[CloudCoverPct] IS NULL OR [CloudCoverPct] BETWEEN 0 AND 100");
                    table.CheckConstraint("CK_Points_Condition", "[Condition] IS NULL OR [Condition] BETWEEN 0 AND 8");
                    table.CheckConstraint("CK_Points_FeelsLike", "[FeelsLikeC] IS NULL OR [FeelsLikeC] BETWEEN -130 AND 100");
                    table.CheckConstraint("CK_Points_Humidity", "[HumidityPct] IS NULL OR [HumidityPct] BETWEEN 0 AND 100");
                    table.CheckConstraint("CK_Points_Metadata", "ISJSON([ProvenanceJson]) = 1 AND ISJSON([QualityFlagsJson]) = 1");
                    table.CheckConstraint(
                    "CK_Points_Pressure",
                    "[SeaLevelPressureHpa] IS NULL OR [SeaLevelPressureHpa] BETWEEN 800 AND 1100"
                    );
                    table.CheckConstraint("CK_Points_Temperature", "[TemperatureC] IS NULL OR [TemperatureC] BETWEEN -100 AND 70");
                    table.CheckConstraint("CK_Points_Visibility", "[VisibilityM] IS NULL OR [VisibilityM] BETWEEN 0 AND 200000");
                    table.CheckConstraint("CK_Points_Wind", "[WindSpeedMs] IS NULL OR [WindSpeedMs] BETWEEN 0 AND 150");
                    table.ForeignKey(
                    name: "FK_ForecastPoints_ForecastSnapshots_SnapshotId",
                    column: x => x.SnapshotId,
                    principalTable: "ForecastSnapshots",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade
                    );
                }

            );
            migrationBuilder.CreateTable(
                name: "FavoriteLocations",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table => {
                    table.PrimaryKey("PK_FavoriteLocations", x => new { x.UserId, x.LocationId });
                    table.ForeignKey(
                    name: "FK_FavoriteLocations_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade
                    );
                    table.ForeignKey(
                    name: "FK_FavoriteLocations_Locations_LocationId",
                    column: x => x.LocationId,
                    principalTable: "Locations",
                    principalColumn: "Id"
                    );
                }
            );
            migrationBuilder.CreateTable(
                name: "UserSettings",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TemperatureUnit = table.Column<string>(type: "nvarchar(1)", maxLength: 1, nullable: false),
                    DefaultLocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table => {
                    table.PrimaryKey("PK_UserSettings", x => x.UserId);
                    table.CheckConstraint("CK_Settings_Unit", "[TemperatureUnit] IN ('C','F')");
                    table.ForeignKey(
                    name: "FK_UserSettings_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade
                    );
                    table.ForeignKey(
                    name: "FK_UserSettings_Locations_DefaultLocationId",
                    column: x => x.DefaultLocationId,
                    principalTable: "Locations",
                    principalColumn: "Id"
                    );
                }
            );
            migrationBuilder.CreateIndex(name: "IX_AspNetRoleClaims_RoleId", table: "AspNetRoleClaims", column: "RoleId");
            migrationBuilder.CreateIndex(
                name: "RoleNameIndex",
                table: "AspNetRoles",
                column: "NormalizedName",
                unique: true,
                filter: "[NormalizedName] IS NOT NULL"
            );
            migrationBuilder.CreateIndex(name: "IX_AspNetUserClaims_UserId", table: "AspNetUserClaims", column: "UserId");
            migrationBuilder.CreateIndex(name: "IX_AspNetUserLogins_UserId", table: "AspNetUserLogins", column: "UserId");
            migrationBuilder.CreateIndex(name: "IX_AspNetUserRoles_RoleId", table: "AspNetUserRoles", column: "RoleId");
            migrationBuilder.CreateIndex(name: "EmailIndex", table: "AspNetUsers", column: "NormalizedEmail", unique: true);
            migrationBuilder.CreateIndex(
                name: "UserNameIndex",
                table: "AspNetUsers",
                column: "NormalizedUserName",
                unique: true,
                filter: "[NormalizedUserName] IS NOT NULL"
            );
            migrationBuilder.CreateIndex(name: "IX_AuthTickets_AbsoluteExpiresAtUtc", table: "AuthTickets", column: "AbsoluteExpiresAtUtc");
            migrationBuilder.CreateIndex(name: "IX_AuthTickets_UserId", table: "AuthTickets", column: "UserId");
            migrationBuilder.CreateIndex(name: "IX_FavoriteLocations_LocationId", table: "FavoriteLocations", column: "LocationId");
            migrationBuilder.CreateIndex(
                name: "IX_ForecastSnapshots_CacheKey",
                table: "ForecastSnapshots",
                column: "CacheKey",
                unique: true
            );
            migrationBuilder.CreateIndex(name: "IX_ForecastSnapshots_ExpiresAtUtc", table: "ForecastSnapshots", column: "ExpiresAtUtc");
            migrationBuilder.CreateIndex(
                name: "IX_Locations_CoordinateKey",
                table: "Locations",
                column: "CoordinateKey",
                unique: true,
                filter: "[GeocodingProvider] IS NULL AND [ExternalId] IS NULL"
            );
            migrationBuilder.CreateIndex(
                name: "IX_Locations_GeocodingProvider_ExternalId",
                table: "Locations",
                columns: new[] { "GeocodingProvider", "ExternalId" },
                unique: true,
                filter: "[GeocodingProvider] IS NOT NULL AND [ExternalId] IS NOT NULL"
            );
            migrationBuilder.CreateIndex(name: "IX_PasswordResetStates_ExpiresAtUtc", table: "PasswordResetStates", column: "ExpiresAtUtc");
            migrationBuilder.CreateIndex(name: "IX_PasswordResetStates_UserId", table: "PasswordResetStates", column: "UserId");
            migrationBuilder.CreateIndex(
                name: "IX_ProviderResponses_HttpExpiresAtUtc",
                table: "ProviderResponses",
                column: "HttpExpiresAtUtc"
            );
            migrationBuilder.CreateIndex(
                name: "IX_ProviderResponses_ProviderId_EndpointVersion_CoordinateKey_AltitudeKey",
                table: "ProviderResponses",
                columns: new[] { "ProviderId", "EndpointVersion", "CoordinateKey", "AltitudeKey" },
                unique: true
            );
            migrationBuilder.CreateIndex(name: "IX_UserSettings_DefaultLocationId", table: "UserSettings", column: "DefaultLocationId");
        }

        /// <inheritdoc/>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "AspNetRoleClaims");
            migrationBuilder.DropTable(name: "AspNetUserClaims");
            migrationBuilder.DropTable(name: "AspNetUserLogins");
            migrationBuilder.DropTable(name: "AspNetUserRoles");
            migrationBuilder.DropTable(name: "AspNetUserTokens");
            migrationBuilder.DropTable(name: "AuthTickets");
            migrationBuilder.DropTable(name: "FavoriteLocations");
            migrationBuilder.DropTable(name: "ForecastPoints");
            migrationBuilder.DropTable(name: "PasswordResetStates");
            migrationBuilder.DropTable(name: "ProviderResponses");
            migrationBuilder.DropTable(name: "UserSettings");
            migrationBuilder.DropTable(name: "AspNetRoles");
            migrationBuilder.DropTable(name: "ForecastSnapshots");
            migrationBuilder.DropTable(name: "AspNetUsers");
            migrationBuilder.DropTable(name: "Locations");
        }
    }
}