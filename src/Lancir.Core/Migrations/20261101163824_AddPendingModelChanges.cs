using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lancir.Core.Migrations
{
    /// <inheritdoc />
    public partial class AddPendingModelChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GamePerformanceSnapshots",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    GameId = table.Column<int>(type: "INTEGER", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CpuPercent = table.Column<double>(type: "REAL", nullable: false),
                    CpuTemperatureCelsius = table.Column<double>(type: "REAL", nullable: true),
                    RamBytes = table.Column<long>(type: "INTEGER", nullable: false),
                    GpuPercent = table.Column<double>(type: "REAL", nullable: true),
                    GpuTemperatureCelsius = table.Column<double>(type: "REAL", nullable: true),
                    FramesPerSecond = table.Column<double>(type: "REAL", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GamePerformanceSnapshots", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GamePerformanceSnapshots_GameId_RecordedAtUtc",
                table: "GamePerformanceSnapshots",
                columns: new[] { "GameId", "RecordedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GamePerformanceSnapshots");
        }
    }
}
