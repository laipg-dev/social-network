using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SocialNetwork.Infrastructure.Persistence;

#nullable disable
namespace SocialNetwork.Infrastructure.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261130140000_P16NotificationCenter")]
public sealed class P16NotificationCenter : Migration
{
    protected override void Up(MigrationBuilder m)
    {
        m.AddColumn<string>(name: "DeduplicationKey", table: "Notifications", type: "character varying(200)", maxLength: 200, nullable: true);
        m.CreateIndex(name: "IX_Notifications_DeduplicationKey", table: "Notifications", column: "DeduplicationKey", unique: true);
        m.CreateIndex(name: "IX_Notifications_UserId_CreatedAt", table: "Notifications", columns: new[] { "UserId", "CreatedAt" });
    }

    protected override void Down(MigrationBuilder m)
    {
        m.DropIndex(name: "IX_Notifications_DeduplicationKey", table: "Notifications");
        m.DropIndex(name: "IX_Notifications_UserId_CreatedAt", table: "Notifications");
        m.DropColumn(name: "DeduplicationKey", table: "Notifications");
    }
}
