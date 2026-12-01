using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SocialNetwork.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class M4RealtimeOutboxLease : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RealtimeOutboxMessages_DispatchedAtUtc_NextAttemptAtUtc_Cre~",
                table: "RealtimeOutboxMessages");

            migrationBuilder.AddColumn<DateTime>(
                name: "ProcessingUntilUtc",
                table: "RealtimeOutboxMessages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_RealtimeOutboxMessages_DispatchedAtUtc_ProcessingUntilUtc_N~",
                table: "RealtimeOutboxMessages",
                columns: new[] { "DispatchedAtUtc", "ProcessingUntilUtc", "NextAttemptAtUtc", "CreatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RealtimeOutboxMessages_DispatchedAtUtc_ProcessingUntilUtc_N~",
                table: "RealtimeOutboxMessages");

            migrationBuilder.DropColumn(
                name: "ProcessingUntilUtc",
                table: "RealtimeOutboxMessages");

            migrationBuilder.CreateIndex(
                name: "IX_RealtimeOutboxMessages_DispatchedAtUtc_NextAttemptAtUtc_Cre~",
                table: "RealtimeOutboxMessages",
                columns: new[] { "DispatchedAtUtc", "NextAttemptAtUtc", "CreatedAtUtc" });
        }
    }
}
