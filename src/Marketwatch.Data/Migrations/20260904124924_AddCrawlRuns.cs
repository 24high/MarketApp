using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Marketwatch.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCrawlRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "crawl_runs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    WatchId = table.Column<long>(type: "INTEGER", nullable: true),
                    Marketplace = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    State = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    ResultCount = table.Column<int>(type: "INTEGER", nullable: false),
                    NewListingCount = table.Column<int>(type: "INTEGER", nullable: false),
                    UpdatedListingCount = table.Column<int>(type: "INTEGER", nullable: false),
                    DisappearedListingCount = table.Column<int>(type: "INTEGER", nullable: false),
                    PriceChangeCount = table.Column<int>(type: "INTEGER", nullable: false),
                    ErrorMessage = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    WasComplete = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_crawl_runs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_crawl_runs_watches_WatchId",
                        column: x => x.WatchId,
                        principalTable: "watches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_crawl_runs_Marketplace_StartedAt",
                table: "crawl_runs",
                columns: new[] { "Marketplace", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_crawl_runs_WatchId_StartedAt",
                table: "crawl_runs",
                columns: new[] { "WatchId", "StartedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "crawl_runs");
        }
    }
}
