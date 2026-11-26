using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Freight.Api.Migrations
{
    /// <inheritdoc />
    public partial class LoadSpatialIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // EF Core cannot declare spatial indexes; nearby search filters on Loads.Pickup and Trucks.LastKnownLocation.
            migrationBuilder.Sql("CREATE SPATIAL INDEX IX_Loads_Pickup ON Loads(Pickup);");
            migrationBuilder.Sql("CREATE SPATIAL INDEX IX_Trucks_LastKnownLocation ON Trucks(LastKnownLocation);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IX_Loads_Pickup ON Loads;");
            migrationBuilder.Sql("DROP INDEX IX_Trucks_LastKnownLocation ON Trucks;");
        }
    }
}
