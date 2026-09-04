using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Marketwatch.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddGroupLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "group_links",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    GroupAId = table.Column<long>(type: "INTEGER", nullable: false),
                    GroupBId = table.Column<long>(type: "INTEGER", nullable: false),
                    Confidence = table.Column<double>(type: "REAL", nullable: false),
                    Status = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_group_links", x => x.Id);
                    table.ForeignKey(
                        name: "FK_group_links_watch_groups_GroupAId",
                        column: x => x.GroupAId,
                        principalTable: "watch_groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_group_links_watch_groups_GroupBId",
                        column: x => x.GroupBId,
                        principalTable: "watch_groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_group_links_GroupAId_GroupBId",
                table: "group_links",
                columns: new[] { "GroupAId", "GroupBId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_group_links_GroupBId",
                table: "group_links",
                column: "GroupBId");

            migrationBuilder.CreateIndex(
                name: "IX_group_links_Status",
                table: "group_links",
                column: "Status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "group_links");
        }
    }
}
