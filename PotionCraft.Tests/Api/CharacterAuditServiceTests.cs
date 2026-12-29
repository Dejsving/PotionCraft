using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PotionCraft.Contracts;
using PotionCraft.Contracts.Identity;
using PotionCraft.Repository;
using PotionCraft.Repository.Repositories;
using PotionCraft.Server.Services;
using PotionCraft.Tests.Infrastructure;

namespace PotionCraft.Tests.Api;

/// <summary>Проверяет доступ к истории и операции с удалённым персонажем.</summary>
public sealed class CharacterAuditServiceTests
{
    /// <summary>Проверяет скрытие старых событий выбора и откат остальных полей операции.</summary>
    [Fact]
    public async Task History_LegacySelection_IsHiddenAndDoesNotBlockRollback()
    {
        using var host = new IdentityTestHost();
        var owner = await host.CreateUserAsync("owner", "owner@example.test", "password", UserRoles.Player);
        var admin = await host.CreateUserAsync("admin", "admin@example.test", "password", UserRoles.Admin);
        var db = host.Services.GetRequiredService<PotionCraftDbContext>();
        var character = new PlayerCharacter { OwnerId = owner.Id, Name = "Герой" };
        db.PlayerCharacters.Add(character);
        await db.SaveChangesAsync();
        var operation = Operation(owner.Id, "Update");
        db.CurrentAuditOperation = operation;
        character.Bag.Coins = 20;
        await db.SaveChangesAsync();
        var legacyId = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO CharacterAuditEvents
                (Id, CharacterId, ActorId, ActorName, AccessContext, Action, Source, OperationId, Reason, OccurredAtUtc, Field, OldValue, NewValue)
            SELECT {legacyId}, CharacterId, ActorId, ActorName, AccessContext, Action, Source, OperationId, Reason, OccurredAtUtc, 'SelectedBy', 'null', 'null'
            FROM CharacterAuditEvents WHERE OperationId = {operation.OperationId}
            """);
        var service = new CharacterAuditService(db, new PlayerCharacterRepository(db), host.UserManager);
        var principal = IdentityTestHost.CreatePrincipal(owner.Id, UserRoles.Player);
        var adminPrincipal = IdentityTestHost.CreatePrincipal(admin.Id, UserRoles.Admin);

        Assert.DoesNotContain((await service.GetHistoryAsync(principal, character.Id, default))!, item => item.Field == "SelectedBy");
        Assert.DoesNotContain((await service.GetAllAsync(adminPrincipal, default))!, item => item.Field == "SelectedBy");
        Assert.True(await db.CharacterAuditEvents.AnyAsync(item => item.Id == legacyId));
        db.CurrentAuditOperation = Operation(owner.Id, "Rollback");
        Assert.Equal(CharacterAuditResult.Success, await service.RollbackAsync(principal, character.Id, operation.OperationId, default));
        Assert.Equal(0, character.Bag.Coins);
    }

    /// <summary>Проверяет актуальное владение и назначение Мастера при чтении журнала.</summary>
    [Fact]
    public async Task History_EnforcesCurrentOwnershipAndMasterAssignment()
    {
        using var host = new IdentityTestHost();
        var owner = await host.CreateUserAsync("owner", "owner@example.test", "password", UserRoles.Player);
        var other = await host.CreateUserAsync("other", "other@example.test", "password", UserRoles.Player);
        var master = await host.CreateUserAsync("master", "master@example.test", "password", UserRoles.Master);
        var stranger = await host.CreateUserAsync("stranger", "stranger@example.test", "password", UserRoles.Master);
        var admin = await host.CreateUserAsync("admin", "admin@example.test", "password", UserRoles.Admin);
        var db = host.Services.GetRequiredService<PotionCraftDbContext>();
        owner.MasterId = master.Id;
        var character = new PlayerCharacter { Id = Guid.NewGuid(), OwnerId = owner.Id, Name = "Герой" };
        db.PlayerCharacters.Add(character);
        await db.SaveChangesAsync();
        var service = new CharacterAuditService(db, new PlayerCharacterRepository(db), host.UserManager);

        var ownerPrincipal = IdentityTestHost.CreatePrincipal(owner.Id, UserRoles.Player);
        var otherPrincipal = IdentityTestHost.CreatePrincipal(other.Id, UserRoles.Player);
        var masterPrincipal = IdentityTestHost.CreatePrincipal(master.Id, UserRoles.Master);
        var strangerPrincipal = IdentityTestHost.CreatePrincipal(stranger.Id, UserRoles.Master);
        var adminPrincipal = IdentityTestHost.CreatePrincipal(admin.Id, UserRoles.Admin);
        Assert.NotEmpty((await service.GetHistoryAsync(ownerPrincipal, character.Id, default))!);
        Assert.NotEmpty((await service.GetHistoryAsync(masterPrincipal, character.Id, default))!);
        Assert.NotEmpty((await service.GetHistoryAsync(adminPrincipal, character.Id, default))!);
        Assert.Null(await service.GetHistoryAsync(otherPrincipal, character.Id, default));
        Assert.Null(await service.GetHistoryAsync(strangerPrincipal, character.Id, default));
        Assert.Null(await service.GetAllAsync(ownerPrincipal, default));
        Assert.NotEmpty((await service.GetAllAsync(adminPrincipal, default))!);

        character.OwnerId = other.Id;
        await db.SaveChangesAsync();
        Assert.Null(await service.GetHistoryAsync(ownerPrincipal, character.Id, default));
        Assert.Null(await service.GetHistoryAsync(masterPrincipal, character.Id, default));
        Assert.NotEmpty((await service.GetHistoryAsync(otherPrincipal, character.Id, default))!);
        await host.UserManager.RemoveFromRoleAsync(admin, UserRoles.Admin);
        Assert.Null(await service.GetAllAsync(adminPrincipal, default));
    }

    /// <summary>Проверяет, что удаление и восстановление сохраняют прежние события.</summary>
    [Fact]
    public async Task DeleteAndRestore_PreserveHistoryAndAddSeparateEvents()
    {
        using var host = new IdentityTestHost();
        var owner = await host.CreateUserAsync("owner", "owner@example.test", "password", UserRoles.Player);
        var principal = IdentityTestHost.CreatePrincipal(owner.Id, UserRoles.Player);
        var db = host.Services.GetRequiredService<PotionCraftDbContext>();
        var character = new PlayerCharacter { Id = Guid.NewGuid(), OwnerId = owner.Id, Name = "Герой" };
        db.PlayerCharacters.Add(character);
        await db.SaveChangesAsync();
        var service = new CharacterAuditService(db, new PlayerCharacterRepository(db), host.UserManager);
        var before = (await service.GetHistoryAsync(principal, character.Id, default))!.Select(item => item.Id).ToHashSet();
        db.CurrentAuditOperation = Operation(owner.Id, "Delete");
        Assert.Equal(CharacterAuditResult.Success, await service.DeleteAsync(principal, character.Id, default));
        Assert.Empty(await db.PlayerCharacters.AsNoTracking().ToListAsync());
        Assert.Contains((await service.GetDeletedAsync(principal, default))!, item => item.Id == character.Id);
        var deletedHistory = (await service.GetHistoryAsync(principal, character.Id, default))!;
        Assert.Contains(deletedHistory, item => item.Action == "Delete" && item.Field == "IsDeleted"
            && item.OldValue == "false" && item.NewValue == "true");
        db.CurrentAuditOperation = Operation(owner.Id, "Restore");
        Assert.Equal(CharacterAuditResult.Success, await service.RestoreAsync(principal, character.Id, default));
        Assert.Single(await db.PlayerCharacters.AsNoTracking().ToListAsync());
        Assert.Empty((await service.GetDeletedAsync(principal, default))!);
        var restoredHistory = (await service.GetHistoryAsync(principal, character.Id, default))!;
        Assert.All(before, id => Assert.Contains(restoredHistory, item => item.Id == id));
        Assert.Contains(restoredHistory, item => item.Action == "Restore" && item.Field == "IsDeleted"
            && item.OldValue == "true" && item.NewValue == "false");
    }

    /// <summary>Проверяет историю, удаление и восстановление собственного персонажа мастера.</summary>
    [Fact]
    public async Task Master_OwnCharacter_CanReadHistoryDeleteAndRestore()
    {
        using var host = new IdentityTestHost();
        var master = await host.CreateUserAsync("master", "master@example.test", "password", UserRoles.Master);
        var stranger = await host.CreateUserAsync("stranger", "stranger@example.test", "password", UserRoles.Master);
        var db = host.Services.GetRequiredService<PotionCraftDbContext>();
        var character = new PlayerCharacter { Id = Guid.NewGuid(), OwnerId = master.Id, Name = "Герой мастера" };
        db.PlayerCharacters.Add(character);
        await db.SaveChangesAsync();
        var service = new CharacterAuditService(db, new PlayerCharacterRepository(db), host.UserManager);
        var principal = IdentityTestHost.CreatePrincipal(master.Id, UserRoles.Master);
        var other = IdentityTestHost.CreatePrincipal(stranger.Id, UserRoles.Master);

        Assert.NotEmpty((await service.GetHistoryAsync(principal, character.Id, default))!);
        Assert.Null(await service.GetHistoryAsync(other, character.Id, default));
        db.CurrentAuditOperation = Operation(master.Id, "Delete");
        Assert.Equal(CharacterAuditResult.Success, await service.DeleteAsync(principal, character.Id, default));
        Assert.Contains((await service.GetDeletedAsync(principal, default))!, item => item.Id == character.Id);
        Assert.DoesNotContain((await service.GetDeletedAsync(other, default))!, item => item.Id == character.Id);
        db.CurrentAuditOperation = Operation(master.Id, "Restore");
        Assert.Equal(CharacterAuditResult.Success, await service.RestoreAsync(principal, character.Id, default));
    }

    /// <summary>Проверяет отдельную запись отката и защиту от перезаписи последующих изменений.</summary>
    [Fact]
    public async Task Rollback_CreatesNewEventsAndRejectsChangedCurrentState()
    {
        using var host = new IdentityTestHost();
        var owner = await host.CreateUserAsync("owner", "owner@example.test", "password", UserRoles.Player);
        var principal = IdentityTestHost.CreatePrincipal(owner.Id, UserRoles.Player);
        var db = host.Services.GetRequiredService<PotionCraftDbContext>();
        var character = new PlayerCharacter { Id = Guid.NewGuid(), OwnerId = owner.Id, Name = "Герой" };
        db.PlayerCharacters.Add(character);
        await db.SaveChangesAsync();
        var service = new CharacterAuditService(db, new PlayerCharacterRepository(db), host.UserManager);
        var update = Operation(owner.Id, "Update");
        db.CurrentAuditOperation = update;
        character.Bag.Coins = 20;
        await db.SaveChangesAsync();

        var rollback = Operation(owner.Id, "Rollback");
        db.CurrentAuditOperation = rollback;
        Assert.Equal(CharacterAuditResult.Success, await service.RollbackAsync(principal, character.Id, update.OperationId, default));
        Assert.Equal(0, character.Bag.Coins);
        var history = (await service.GetHistoryAsync(principal, character.Id, default))!;
        Assert.Contains(history, item => item.OperationId == update.OperationId && item.OldValue == "0" && item.NewValue == "20");
        Assert.Contains(history, item => item.OperationId == rollback.OperationId && item.OldValue == "20" && item.NewValue == "0");
        Assert.Equal(CharacterAuditResult.Conflict, await service.RollbackAsync(principal, character.Id, update.OperationId, default));
    }

    /// <summary>Проверяет, что удаление пользователя не меняет владельца отслеживаемого персонажа.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteTrackedOwner_DoesNotChangeCharacter(bool hasAuditContext)
    {
        using var host = new IdentityTestHost();
        var owner = await host.CreateUserAsync("owner", "owner@example.test", "password", UserRoles.Player);
        var db = host.Services.GetRequiredService<PotionCraftDbContext>();
        var character = new PlayerCharacter { Id = Guid.NewGuid(), OwnerId = owner.Id, Name = "Герой" };
        db.PlayerCharacters.Add(character);
        await db.SaveChangesAsync();
        var eventCount = await db.CharacterAuditEvents.CountAsync();
        db.CurrentAuditOperation = hasAuditContext ? Operation(owner.Id, "Update") : null;
        db.Users.Remove(owner);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        Assert.Equal(owner.Id, (await db.PlayerCharacters.SingleAsync()).OwnerId);
        Assert.NotNull(await db.Users.FindAsync(owner.Id));
        Assert.Equal(eventCount, await db.CharacterAuditEvents.CountAsync());
    }

    /// <summary>Создаёт контекст изменения для пользователя теста.</summary>
    private static CharacterAuditOperation Operation(Guid actorId, string action)
        => new(actorId, "owner", "Owner", action, "Api", Guid.NewGuid(), "Причина теста");
}
