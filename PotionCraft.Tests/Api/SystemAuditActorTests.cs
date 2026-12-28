using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PotionCraft.Contracts;
using PotionCraft.Contracts.Identity;
using PotionCraft.Repository;
using PotionCraft.Server.Services.Identity;
using PotionCraft.Tests.Infrastructure;

namespace PotionCraft.Tests.Api;

/// <summary>Проверяет системную операцию освобождения персонажей.</summary>
public sealed class SystemAuditActorTests
{
    /// <summary>Проверяет служебного исполнителя и события для всех освобождённых персонажей.</summary>
    [Fact]
    public async Task ReleaseSelections_RecordsLockedServiceActorAndOneOperation()
    {
        using var host = new IdentityTestHost();
        var player = await host.CreateUserAsync("owner", "owner@example.test", "password", UserRoles.Player);
        var db = host.Services.GetRequiredService<PotionCraftDbContext>();
        db.PlayerCharacters.AddRange(
            new PlayerCharacter { Id = Guid.NewGuid(), Name = "Первый", OwnerId = player.Id, SelectedBy = player.Id },
            new PlayerCharacter { Id = Guid.NewGuid(), Name = "Второй", OwnerId = player.Id, SelectedBy = player.Id });
        await db.SaveChangesAsync();
        await SystemAuditActor.ReleaseSelectionsAsync(db, host.UserManager);

        var actor = await host.UserManager.FindByIdAsync(SystemAuditActor.Id.ToString());
        Assert.NotNull(actor);
        Assert.Null(actor.PasswordHash);
        Assert.True(await host.UserManager.IsLockedOutAsync(actor));
        Assert.True(await host.UserManager.IsInRoleAsync(actor, UserRoles.Admin));
        Assert.All(await db.PlayerCharacters.ToListAsync(), character => Assert.Null(character.SelectedBy));
        var events = await db.CharacterAuditEvents.AsNoTracking()
            .Where(item => item.Source == "Service" && item.Field == "SelectedBy").ToListAsync();
        Assert.Equal(2, events.Count);
        Assert.Single(events.Select(item => item.OperationId).Distinct());
        Assert.All(events, item =>
        {
            Assert.Equal(actor.Id, item.ActorId);
            Assert.Equal("Admin", item.AccessContext);
            Assert.Equal("Update", item.Action);
            Assert.False(string.IsNullOrWhiteSpace(item.Reason));
        });
        Assert.Equal(actor.Id, (await SystemAuditActor.GetOrCreateAsync(host.UserManager)).Id);
    }
}
