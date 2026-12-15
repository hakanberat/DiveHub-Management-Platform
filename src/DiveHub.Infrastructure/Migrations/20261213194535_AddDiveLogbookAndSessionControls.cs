using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DiveHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDiveLogbookAndSessionControls : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                table: "AspNetUsers",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "DiveLogEntries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DiveNumber = table.Column<int>(type: "int", nullable: false),
                    DiveDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DiveSite = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Location = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    EntryTime = table.Column<TimeOnly>(type: "time", nullable: true),
                    ExitTime = table.Column<TimeOnly>(type: "time", nullable: true),
                    MaxDepthMeters = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    BottomTimeMinutes = table.Column<int>(type: "int", nullable: false),
                    SurfaceIntervalMinutes = table.Column<int>(type: "int", nullable: true),
                    WaterTemperatureCelsius = table.Column<decimal>(type: "decimal(4,1)", precision: 4, scale: 1, nullable: true),
                    VisibilityMeters = table.Column<decimal>(type: "decimal(6,1)", precision: 6, scale: 1, nullable: true),
                    GasMixture = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    CylinderStartPressureBar = table.Column<int>(type: "int", nullable: true),
                    CylinderEndPressureBar = table.Column<int>(type: "int", nullable: true),
                    SuitType = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    SuitLength = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    SuitThicknessMm = table.Column<decimal>(type: "decimal(4,1)", precision: 4, scale: 1, nullable: true),
                    WeightKg = table.Column<decimal>(type: "decimal(5,1)", precision: 5, scale: 1, nullable: true),
                    EquipmentConfiguration = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    DiveBuddy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    DiveInstructor = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    DiveConditions = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DiveLogEntries", x => x.Id);
                    table.CheckConstraint("CK_DiveLogEntries_BottomTime", "[BottomTimeMinutes] > 0 AND [BottomTimeMinutes] <= 1440");
                    table.CheckConstraint("CK_DiveLogEntries_CylinderPressure", "([CylinderStartPressureBar] IS NULL OR ([CylinderStartPressureBar] >= 0 AND [CylinderStartPressureBar] <= 500)) AND ([CylinderEndPressureBar] IS NULL OR ([CylinderEndPressureBar] >= 0 AND [CylinderEndPressureBar] <= 500)) AND ([CylinderStartPressureBar] IS NULL OR [CylinderEndPressureBar] IS NULL OR [CylinderEndPressureBar] <= [CylinderStartPressureBar])");
                    table.CheckConstraint("CK_DiveLogEntries_DiveNumber", "[DiveNumber] > 0");
                    table.CheckConstraint("CK_DiveLogEntries_MaxDepth", "[MaxDepthMeters] >= 0 AND [MaxDepthMeters] <= 400");
                    table.CheckConstraint("CK_DiveLogEntries_SuitThickness", "[SuitThicknessMm] IS NULL OR ([SuitThicknessMm] >= 0 AND [SuitThicknessMm] <= 30)");
                    table.CheckConstraint("CK_DiveLogEntries_SurfaceInterval", "[SurfaceIntervalMinutes] IS NULL OR ([SurfaceIntervalMinutes] >= 0 AND [SurfaceIntervalMinutes] <= 10080)");
                    table.CheckConstraint("CK_DiveLogEntries_Visibility", "[VisibilityMeters] IS NULL OR ([VisibilityMeters] >= 0 AND [VisibilityMeters] <= 1000)");
                    table.CheckConstraint("CK_DiveLogEntries_WaterTemperature", "[WaterTemperatureCelsius] IS NULL OR ([WaterTemperatureCelsius] >= -5 AND [WaterTemperatureCelsius] <= 60)");
                    table.CheckConstraint("CK_DiveLogEntries_Weight", "[WeightKg] IS NULL OR ([WeightKg] >= 0 AND [WeightKg] <= 300)");
                    table.ForeignKey(
                        name: "FK_DiveLogEntries_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DiveLogEntries_UserId_DiveDate",
                table: "DiveLogEntries",
                columns: new[] { "UserId", "DiveDate" });

            migrationBuilder.CreateIndex(
                name: "IX_DiveLogEntries_UserId_DiveNumber",
                table: "DiveLogEntries",
                columns: new[] { "UserId", "DiveNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DiveLogEntries");

            migrationBuilder.DropColumn(
                name: "IsActive",
                table: "AspNetUsers");
        }
    }
}
