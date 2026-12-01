using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SocialNetwork.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class M4G2NotificationSuppression : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "SuppressedAt",
                table: "Notifications",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_ReferenceType_ReferenceId_SuppressedAt",
                table: "Notifications",
                columns: new[] { "ReferenceType", "ReferenceId", "SuppressedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Notifications_ReferenceType_ReferenceId_SuppressedAt",
                table: "Notifications");

            migrationBuilder.DropColumn(
                name: "SuppressedAt",
                table: "Notifications");
        }
    }
}
