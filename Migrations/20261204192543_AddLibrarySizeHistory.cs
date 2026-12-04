using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jellystat_API_Core.Migrations
{
    /// <inheritdoc />
    public partial class AddLibrarySizeHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LibrarySizeHistory",
                columns: table => new
                {
                    ServerId = table.Column<string>(type: "text", nullable: false),
                    LibraryId = table.Column<string>(type: "text", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    ItemCount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LibrarySizeHistory", x => new { x.ServerId, x.LibraryId, x.Date });
                    table.ForeignKey(
                        name: "FK_LibrarySizeHistory_Libraries_ServerId_LibraryId",
                        columns: x => new { x.ServerId, x.LibraryId },
                        principalTable: "Libraries",
                        principalColumns: new[] { "ServerId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LibrarySizeHistory");
        }
    }
}
