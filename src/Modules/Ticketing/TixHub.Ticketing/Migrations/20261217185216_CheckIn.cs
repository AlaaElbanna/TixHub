using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TixHub.Ticketing.Migrations
{
    /// <inheritdoc />
    public partial class CheckIn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AdmittedAt",
                schema: "ticketing",
                table: "Tickets",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AdmittedBy",
                schema: "ticketing",
                table: "Tickets",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AdmittedGate",
                schema: "ticketing",
                table: "Tickets",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TicketScans",
                schema: "ticketing",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EventId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TicketId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    StaffId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Gate = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    ScannedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Result = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TicketScans", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Tickets_EventId_AdmittedAt",
                schema: "ticketing",
                table: "Tickets",
                columns: new[] { "EventId", "AdmittedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_TicketScans_EventId_ScannedAt",
                schema: "ticketing",
                table: "TicketScans",
                columns: new[] { "EventId", "ScannedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TicketScans",
                schema: "ticketing");

            migrationBuilder.DropIndex(
                name: "IX_Tickets_EventId_AdmittedAt",
                schema: "ticketing",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "AdmittedAt",
                schema: "ticketing",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "AdmittedBy",
                schema: "ticketing",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "AdmittedGate",
                schema: "ticketing",
                table: "Tickets");
        }
    }
}
