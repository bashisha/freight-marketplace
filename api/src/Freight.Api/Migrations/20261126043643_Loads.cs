using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Freight.Api.Migrations
{
    /// <inheritdoc />
    public partial class Loads : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CargoTypes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Active = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CargoTypes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Loads",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ShipperOrgId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PostedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Pickup = table.Column<Point>(type: "geography", nullable: false),
                    PickupLandmark = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Dropoff = table.Column<Point>(type: "geography", nullable: false),
                    DropoffLandmark = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    DistanceKm = table.Column<double>(type: "float", nullable: false),
                    CargoTypeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CargoOther = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    WeightTonnes = table.Column<decimal>(type: "decimal(8,2)", precision: 8, scale: 2, nullable: false),
                    RequiredTruckTypeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PickupWindowStart = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PickupWindowEnd = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    TargetPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    BidDeadline = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    PhotoKeys = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    AwardedBidId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LockedCommissionPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                    LockedCollectionFeePercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                    LockedTransferFeePercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                    LockedTransferFeeFlat = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    AwardedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PaidAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PickedUpAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeliveredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Loads", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Loads_CargoTypes_CargoTypeId",
                        column: x => x.CargoTypeId,
                        principalTable: "CargoTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Loads_TruckTypes_RequiredTruckTypeId",
                        column: x => x.RequiredTruckTypeId,
                        principalTable: "TruckTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "CargoTypes",
                columns: new[] { "Id", "Active", "Code", "Name" },
                values: new object[,]
                {
                    { new Guid("7c000000-0000-4000-8000-000000000001"), true, "grain", "Grain" },
                    { new Guid("7c000000-0000-4000-8000-000000000002"), true, "cement", "Cement" },
                    { new Guid("7c000000-0000-4000-8000-000000000003"), true, "building_materials", "Building materials" },
                    { new Guid("7c000000-0000-4000-8000-000000000004"), true, "livestock", "Livestock" },
                    { new Guid("7c000000-0000-4000-8000-000000000005"), true, "fuel", "Fuel" },
                    { new Guid("7c000000-0000-4000-8000-000000000006"), true, "household_goods", "Household goods" },
                    { new Guid("7c000000-0000-4000-8000-000000000007"), true, "other", "Other" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_CargoTypes_Code",
                table: "CargoTypes",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Loads_CargoTypeId",
                table: "Loads",
                column: "CargoTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_Loads_RequiredTruckTypeId",
                table: "Loads",
                column: "RequiredTruckTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_Loads_ShipperOrgId",
                table: "Loads",
                column: "ShipperOrgId");

            migrationBuilder.CreateIndex(
                name: "IX_Loads_Status_BidDeadline",
                table: "Loads",
                columns: new[] { "Status", "BidDeadline" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Loads");

            migrationBuilder.DropTable(
                name: "CargoTypes");
        }
    }
}
