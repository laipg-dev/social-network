using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SocialNetwork.Infrastructure.Persistence;

#nullable disable
namespace SocialNetwork.Infrastructure.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261130130000_P15PersistUserLastSeen")]
public sealed class P15PersistUserLastSeen : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.AddColumn<DateTime>(
        name: "LastSeenAtUtc", table: "Users", type: "timestamp with time zone", nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn(name: "LastSeenAtUtc", table: "Users");
}
