using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TixHub.Ticketing.Migrations
{
    /// <inheritdoc />
    public partial class TraceIdsAndCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TraceId",
                schema: "ticketing",
                table: "Outbox",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CategoryId",
                schema: "ticketing",
                table: "OrderSeats",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "TraceId",
                schema: "ticketing",
                table: "Checkouts",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TraceId",
                schema: "ticketing",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "CategoryId",
                schema: "ticketing",
                table: "OrderSeats");

            migrationBuilder.DropColumn(
                name: "TraceId",
                schema: "ticketing",
                table: "Checkouts");
        }
    }
}
