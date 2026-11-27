using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Freight.Api.Migrations
{
    /// <inheritdoc />
    public partial class DisputeMoneyFinish : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "MoneyFinishedAt",
                table: "Disputes",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "MoneyFinishedBy",
                table: "Disputes",
                type: "uniqueidentifier",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MoneyFinishedAt",
                table: "Disputes");

            migrationBuilder.DropColumn(
                name: "MoneyFinishedBy",
                table: "Disputes");
        }
    }
}
