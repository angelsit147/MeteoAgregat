using Microsoft.EntityFrameworkCore.Migrations;
#nullable disable
namespace MeteoAgregat.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc/>
    public partial class RememberedSession : Migration
    {
        /// <inheritdoc/>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(name: "IsPersistent", table: "AuthTickets", type: "bit", nullable: false, defaultValue: false);
        }

        /// <inheritdoc/>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "IsPersistent", table: "AuthTickets");
        }
    }
}