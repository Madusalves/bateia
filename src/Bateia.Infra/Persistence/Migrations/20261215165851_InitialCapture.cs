using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bateia.Infra.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCapture : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cursors",
                columns: table => new
                {
                    cnpj = table.Column<string>(type: "TEXT", maxLength: 14, nullable: false),
                    source = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    last_nsu = table.Column<long>(type: "INTEGER", nullable: false),
                    max_nsu = table.Column<long>(type: "INTEGER", nullable: false),
                    paused_until = table.Column<DateTime>(type: "TEXT", nullable: true),
                    point_queries_paused_until = table.Column<DateTime>(type: "TEXT", nullable: true),
                    last_success_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                    version = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cursors", x => new { x.cnpj, x.source });
                });

            migrationBuilder.CreateTable(
                name: "nsu_gaps",
                columns: table => new
                {
                    first_nsu = table.Column<long>(type: "INTEGER", nullable: false),
                    cnpj = table.Column<string>(type: "TEXT", maxLength: 14, nullable: false),
                    source = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    last_nsu = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_nsu_gaps", x => new { x.cnpj, x.source, x.first_nsu });
                    table.ForeignKey(
                        name: "FK_nsu_gaps_cursors_cnpj_source",
                        columns: x => new { x.cnpj, x.source },
                        principalTable: "cursors",
                        principalColumns: new[] { "cnpj", "source" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "raw_documents",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    cnpj = table.Column<string>(type: "TEXT", maxLength: 14, nullable: false),
                    source = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    nsu = table.Column<long>(type: "INTEGER", nullable: false),
                    schema = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    xml = table.Column<string>(type: "TEXT", nullable: false),
                    received_at = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_raw_documents", x => x.id);
                    table.ForeignKey(
                        name: "FK_raw_documents_cursors_cnpj_source",
                        columns: x => new { x.cnpj, x.source },
                        principalTable: "cursors",
                        principalColumns: new[] { "cnpj", "source" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_raw_documents_cnpj_source_nsu",
                table: "raw_documents",
                columns: new[] { "cnpj", "source", "nsu" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "nsu_gaps");

            migrationBuilder.DropTable(
                name: "raw_documents");

            migrationBuilder.DropTable(
                name: "cursors");
        }
    }
}
