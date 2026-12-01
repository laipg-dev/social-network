using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SocialNetwork.Infrastructure.Persistence;

#nullable disable
namespace SocialNetwork.Infrastructure.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261130120000_P14GroupVoiceCalls")]
public sealed class P14GroupVoiceCalls : Migration
{
    protected override void Up(MigrationBuilder m)
    {
        m.CreateTable("GroupCalls", t => new
        {
            Id = t.Column<Guid>("uuid", nullable: false), ConversationId = t.Column<Guid>("uuid", nullable: false),
            LiveKitRoomName = t.Column<string>("character varying(100)", maxLength: 100, nullable: false),
            CreatedByUserId = t.Column<Guid>("uuid", nullable: false), StartedAt = t.Column<DateTime>("timestamp with time zone", nullable: false),
            EndedAt = t.Column<DateTime>("timestamp with time zone", nullable: true), Status = t.Column<string>("character varying(20)", maxLength: 20, nullable: false)
        }, constraints: t => t.PrimaryKey("PK_GroupCalls", x => x.Id));
        m.CreateTable("GroupCallParticipants", t => new
        {
            CallId = t.Column<Guid>("uuid", nullable: false), UserId = t.Column<Guid>("uuid", nullable: false),
            JoinedAt = t.Column<DateTime>("timestamp with time zone", nullable: false), LeftAt = t.Column<DateTime>("timestamp with time zone", nullable: true)
        }, constraints: t => { t.PrimaryKey("PK_GroupCallParticipants", x => new { x.CallId, x.UserId }); t.ForeignKey("FK_GroupCallParticipants_GroupCalls_CallId", x => x.CallId, "GroupCalls", "Id", onDelete: ReferentialAction.Cascade); });
        m.CreateIndex("IX_GroupCalls_ConversationId", "GroupCalls", "ConversationId", unique: true, filter: "\"Status\" = 'ACTIVE'");
        m.CreateIndex("IX_GroupCallParticipants_CallId_LeftAt", "GroupCallParticipants", new[] { "CallId", "LeftAt" });
    }
    protected override void Down(MigrationBuilder m) { m.DropTable("GroupCallParticipants"); m.DropTable("GroupCalls"); }
}
