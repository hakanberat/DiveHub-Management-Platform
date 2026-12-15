using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DiveHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMobilePushAndCancellation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CustomerNotifications_ReservationId_Kind",
                table: "CustomerNotifications");

            migrationBuilder.AddColumn<string>(
                name: "StatusReason",
                table: "Reservations",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DeviceRegistrations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InstallationId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Token = table.Column<string>(type: "nvarchar(max)", maxLength: 4096, nullable: false),
                    TokenHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    Platform = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeviceRegistrations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DeviceRegistrations_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PushDeliveries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    NotificationId = table.Column<long>(type: "bigint", nullable: false),
                    DeviceRegistrationId = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    AttemptCount = table.Column<int>(type: "int", nullable: false),
                    NextAttemptAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LockedUntilUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SentAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastError = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PushDeliveries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PushDeliveries_CustomerNotifications_NotificationId",
                        column: x => x.NotificationId,
                        principalTable: "CustomerNotifications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PushDeliveries_DeviceRegistrations_DeviceRegistrationId",
                        column: x => x.DeviceRegistrationId,
                        principalTable: "DeviceRegistrations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerNotifications_CustomerUserId_ReservationId_Kind",
                table: "CustomerNotifications",
                columns: new[] { "CustomerUserId", "ReservationId", "Kind" },
                unique: true,
                filter: "[ReservationId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerNotifications_ReservationId",
                table: "CustomerNotifications",
                column: "ReservationId");

            migrationBuilder.CreateIndex(
                name: "IX_DeviceRegistrations_InstallationId",
                table: "DeviceRegistrations",
                column: "InstallationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DeviceRegistrations_TokenHash",
                table: "DeviceRegistrations",
                column: "TokenHash",
                unique: true,
                filter: "[IsActive] = CAST(1 AS bit)");

            migrationBuilder.CreateIndex(
                name: "IX_DeviceRegistrations_UserId_IsActive",
                table: "DeviceRegistrations",
                columns: new[] { "UserId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_PushDeliveries_DeviceRegistrationId",
                table: "PushDeliveries",
                column: "DeviceRegistrationId");

            migrationBuilder.CreateIndex(
                name: "IX_PushDeliveries_NotificationId_DeviceRegistrationId",
                table: "PushDeliveries",
                columns: new[] { "NotificationId", "DeviceRegistrationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PushDeliveries_Status_NextAttemptAtUtc",
                table: "PushDeliveries",
                columns: new[] { "Status", "NextAttemptAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PushDeliveries");

            migrationBuilder.DropTable(
                name: "DeviceRegistrations");

            migrationBuilder.DropIndex(
                name: "IX_CustomerNotifications_CustomerUserId_ReservationId_Kind",
                table: "CustomerNotifications");

            migrationBuilder.DropIndex(
                name: "IX_CustomerNotifications_ReservationId",
                table: "CustomerNotifications");

            migrationBuilder.DropColumn(
                name: "StatusReason",
                table: "Reservations");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerNotifications_ReservationId_Kind",
                table: "CustomerNotifications",
                columns: new[] { "ReservationId", "Kind" },
                unique: true,
                filter: "[ReservationId] IS NOT NULL");
        }
    }
}
