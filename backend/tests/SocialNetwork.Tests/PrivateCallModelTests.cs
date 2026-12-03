using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Infrastructure.Persistence;
using System.Reflection;
using Xunit;

namespace SocialNetwork.Tests;

public sealed class PrivateCallModelTests
{
    [Fact]
    public void PrivateCallHasIndependentStorageAndParticipantForeignKeys()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=localhost;Database=ignore;Username=ignore").Options);
        var model = db.Model.FindEntityType(typeof(PrivateCall))!;
        Assert.Equal("PrivateCalls", model.GetTableName());
        Assert.Contains(model.GetIndexes(), x => x.Properties.Select(p => p.Name).SequenceEqual(["Status", "ExpiresAt"]));
        Assert.Contains(model.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(Conversation));
        Assert.Equal(2, model.GetForeignKeys().Count(x => x.PrincipalEntityType.ClrType == typeof(SocialNetwork.Domain.Identity.Entities.User)));
    }

    [Fact]
    public void PrivateCallMigrationOnlyCreatesPrivateCallStorage()
    {
        var migration = new SocialNetwork.Infrastructure.Migrations.PrivateAudioCalls();
        var up = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        typeof(Migration).GetMethod("Up", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(migration, [up]);
        Assert.Contains(up.Operations, x => x is CreateTableOperation t && t.Name == "PrivateCalls");
        Assert.DoesNotContain(up.Operations, x => x is DropTableOperation);
        var down = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        typeof(Migration).GetMethod("Down", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(migration, [down]);
        Assert.Contains(down.Operations, x => x is DropTableOperation t && t.Name == "PrivateCalls");
        Assert.DoesNotContain(down.Operations, x => x is DropTableOperation t && t.Name.StartsWith("GroupCall", StringComparison.Ordinal));
    }
}
