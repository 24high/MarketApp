using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Marketwatch.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddWatchAlertThresholds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AlertMinMarginBasisPoints",
                table: "watches",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "AlertMinProfitCents",
                table: "watches",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AlertsEnabled",
                table: "watches",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AlertMinMarginBasisPoints",
                table: "watches");

            migrationBuilder.DropColumn(
                name: "AlertMinProfitCents",
                table: "watches");

            migrationBuilder.DropColumn(
                name: "AlertsEnabled",
                table: "watches");
        }
    }
}
