using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using SocialNetwork.Infrastructure.Persistence;

#nullable disable

namespace SocialNetwork.Infrastructure.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261130150000_P17ReportingModeration")]
public partial class P17ReportingModeration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>("AssignedModeratorId", "Reports", type: "uuid", nullable: true);
        migrationBuilder.AddColumn<DateTime>("UpdatedAt", "Reports", type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP");
        migrationBuilder.AddColumn<string>("ResolutionDetails", "Reports", type: "character varying(2000)", maxLength: 2000, nullable: true);
        migrationBuilder.AddColumn<string>("PreviousState", "ModerationActions", type: "character varying(100)", maxLength: 100, nullable: true);
        migrationBuilder.AddColumn<string>("NewState", "ModerationActions", type: "character varying(100)", maxLength: 100, nullable: true);
        migrationBuilder.CreateIndex("IX_Reports_AssignedModeratorId", "Reports", "AssignedModeratorId");
        migrationBuilder.CreateIndex("IX_Reports_ReporterId_TargetType_TargetId", "Reports", new[] { "ReporterId", "TargetType", "TargetId" }, unique: true, filter: "\"Status\" IN ('PENDING', 'UNDER_REVIEW', 'ESCALATED')");
        migrationBuilder.CreateIndex("IX_Reports_Status_CreatedAt", "Reports", new[] { "Status", "CreatedAt" });
        migrationBuilder.AddForeignKey("FK_Reports_Users_AssignedModeratorId", "Reports", "AssignedModeratorId", "Users", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey("FK_Reports_Users_AssignedModeratorId", "Reports");
        migrationBuilder.DropIndex("IX_Reports_AssignedModeratorId", "Reports");
        migrationBuilder.DropIndex("IX_Reports_ReporterId_TargetType_TargetId", "Reports");
        migrationBuilder.DropIndex("IX_Reports_Status_CreatedAt", "Reports");
        migrationBuilder.DropColumn("AssignedModeratorId", "Reports");
        migrationBuilder.DropColumn("UpdatedAt", "Reports");
        migrationBuilder.DropColumn("ResolutionDetails", "Reports");
        migrationBuilder.DropColumn("PreviousState", "ModerationActions");
        migrationBuilder.DropColumn("NewState", "ModerationActions");
    }
}
