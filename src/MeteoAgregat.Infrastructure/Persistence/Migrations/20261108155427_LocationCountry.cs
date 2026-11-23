using Microsoft.EntityFrameworkCore.Migrations;
#nullable disable
namespace MeteoAgregat.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc/>
    public partial class LocationCountry : Migration
    {
        /// <inheritdoc/>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(name: "Country", table: "Locations", type: "nvarchar(200)", maxLength: 200, nullable: true);
        }

        /// <inheritdoc/>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "Country", table: "Locations");
        }
    }
}