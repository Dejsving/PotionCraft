using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PotionCraft.Contracts;
using PotionCraft.Contracts.Models;
using PotionCraft.Repository;

namespace PotionCraft.Tests.Repository;

/// <summary>Проверяет атомарное сохранение снимков аудита в SQLite.</summary>
public sealed class CharacterAuditTests
{
    /// <summary>Создаёт контекст с открытым соединением SQLite.</summary>
    private static async Task<(PotionCraftDbContext Context, SqliteConnection Connection)> CreateContextAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<PotionCraftDbContext>().UseSqlite(connection).Options;
        var context = new PotionCraftDbContext(options);
        await context.Database.EnsureCreatedAsync();
        return (context, connection);
    }

    /// <summary>Создаёт проверенный контекст тестовой операции.</summary>
    private static CharacterAuditOperation Operation(string action = "Update", string reason = "Проверка")
        => new(Guid.NewGuid(), "Игрок", "Owner", action, "Api", Guid.NewGuid(), reason);

    /// <summary>Проверяет отсутствие событий выбора при создании и изменении персонажа.</summary>
    [Fact]
    public async Task SaveAuditedChanges_Selection_IsNotRecorded()
    {
        var (context, connection) = await CreateContextAsync();
        await using var ownedConnection = connection;
        await using var ownedContext = context;
        var character = new PlayerCharacter { Name = "Герой", SelectedBy = Guid.NewGuid() };
        context.PlayerCharacters.Add(character);
        await context.SaveAuditedChangesAsync(Operation("Create"));
        var count = await context.CharacterAuditEvents.CountAsync();
        character.SelectedBy = null;
        await context.SaveAuditedChangesAsync(Operation());
        Assert.Null((await context.PlayerCharacters.SingleAsync()).SelectedBy);
        Assert.Equal(count, await context.CharacterAuditEvents.CountAsync());
        Assert.DoesNotContain(await context.CharacterAuditEvents.ToListAsync(), item => item.Field == "SelectedBy");
    }

    /// <summary>Проверяет метаданные и неизменность старых снимков вложенных значений.</summary>
    [Fact]
    public async Task SaveAuditedChanges_PreservesMetadataAndOriginalBag()
    {
        var (context, connection) = await CreateContextAsync();
        await using var ownedConnection = connection;
        await using var ownedContext = context;
        var character = new PlayerCharacter { Id = Guid.NewGuid(), Name = "Герой" };
        var herbId = Guid.NewGuid();
        character.Bag.Herbs[herbId] = new GatheringResult { Quantity = 2 };
        context.PlayerCharacters.Add(character);
        var create = Operation("Create");
        await context.SaveAuditedChangesAsync(create);

        character.Bag.Herbs[herbId].Quantity = 5;
        character.Bag.Coins = 7;
        var update = Operation();
        var before = DateTimeOffset.UtcNow;
        await context.SaveAuditedChangesAsync(update);
        var after = DateTimeOffset.UtcNow;

        var events = await context.CharacterAuditEvents.AsNoTracking()
            .Where(item => item.OperationId == update.OperationId).ToListAsync();
        var herbs = Assert.Single(events, item => item.Field == "Bag.Herbs");
        Assert.Equal(character.Id, herbs.CharacterId);
        Assert.Equal(update.ActorId, herbs.ActorId);
        Assert.Equal(update.ActorName, herbs.ActorName);
        Assert.Equal(update.AccessContext, herbs.AccessContext);
        Assert.Equal(update.Action, herbs.Action);
        Assert.Equal(update.Source, herbs.Source);
        Assert.Equal(update.Reason, herbs.Reason);
        Assert.InRange(herbs.OccurredAtUtc, before, after);
        Assert.Contains("\"Quantity\":2", herbs.OldValue);
        Assert.Contains("\"Quantity\":5", herbs.NewValue);
        var coins = Assert.Single(events, item => item.Field == "Bag.Coins");
        Assert.Equal("0", coins.OldValue);
        Assert.Equal("7", coins.NewValue);
        Assert.DoesNotContain(events, item => item.Field == "RowVersion");

        character.Bag.Herbs[herbId].Quantity = 9;
        await context.SaveAuditedChangesAsync(Operation());
        var previous = await context.CharacterAuditEvents.AsNoTracking().SingleAsync(item => item.Id == herbs.Id);
        Assert.Contains("\"Quantity\":2", previous.OldValue);
        Assert.Contains("\"Quantity\":5", previous.NewValue);
    }

    /// <summary>Проверяет, что пустая причина не сохраняет состояние персонажа.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task SaveAuditedChanges_EmptyReason_RejectsChanges(string reason)
    {
        var (context, connection) = await CreateContextAsync();
        await using var ownedConnection = connection;
        await using var ownedContext = context;
        context.PlayerCharacters.Add(new PlayerCharacter { Id = Guid.NewGuid(), Name = "Герой" });
        await Assert.ThrowsAsync<ArgumentException>(() => context.SaveAuditedChangesAsync(Operation("Create", reason)));
        Assert.Empty(await context.PlayerCharacters.AsNoTracking().ToListAsync());
        Assert.Empty(await context.CharacterAuditEvents.AsNoTracking().ToListAsync());
    }

    /// <summary>Проверяет запрет изменения и удаления уже сохранённого события.</summary>
    [Fact]
    public async Task AuditEvents_CannotBeEditedOrDeletedViaContext()
    {
        var (context, connection) = await CreateContextAsync();
        await using var ownedConnection = connection;
        await using var ownedContext = context;
        context.PlayerCharacters.Add(new PlayerCharacter { Id = Guid.NewGuid(), Name = "Герой" });
        await context.SaveAuditedChangesAsync(Operation("Create"));
        var audit = await context.CharacterAuditEvents.FirstAsync();
        audit.Reason = "Подмена";
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        context.Entry(audit).State = EntityState.Unchanged;
        context.CharacterAuditEvents.Remove(audit);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
    }

    /// <summary>Проверяет, что ошибка записи журнала откатывает изменение персонажа.</summary>
    [Fact]
    public async Task SaveAuditedChanges_WhenAuditInsertFails_RollsBackCharacter()
    {
        var (context, connection) = await CreateContextAsync();
        await using var ownedConnection = connection;
        await using var ownedContext = context;
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TRIGGER reject_audit BEFORE INSERT ON CharacterAuditEvents
            BEGIN SELECT RAISE(ABORT, 'audit failure'); END;
            """;
        await command.ExecuteNonQueryAsync();
        context.PlayerCharacters.Add(new PlayerCharacter { Id = Guid.NewGuid(), Name = "Герой" });
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveAuditedChangesAsync(Operation("Create")));
        context.ChangeTracker.Clear();
        Assert.Empty(await context.PlayerCharacters.AsNoTracking().ToListAsync());
        Assert.Empty(await context.CharacterAuditEvents.AsNoTracking().ToListAsync());
    }

    /// <summary>Проверяет запрет изменения без доверенного контекста операции.</summary>
    [Fact]
    public async Task SaveChanges_WithoutOperation_RejectsCharacterChanges()
    {
        var (context, connection) = await CreateContextAsync();
        await using var ownedConnection = connection;
        await using var ownedContext = context;
        context.PlayerCharacters.Add(new PlayerCharacter { Id = Guid.NewGuid(), Name = "Герой" });
        await Assert.ThrowsAsync<ArgumentException>(() => context.SaveChangesAsync());
        Assert.Empty(await context.PlayerCharacters.AsNoTracking().ToListAsync());
    }

    /// <summary>Проверяет, что присоединённый экземпляр не подменяет прежние значения.</summary>
    [Fact]
    public async Task SaveChanges_DetachedCharacter_RejectsChanges()
    {
        var (context, connection) = await CreateContextAsync();
        await using var ownedConnection = connection;
        await using var ownedContext = context;
        var character = new PlayerCharacter { Id = Guid.NewGuid(), Name = "Герой" };
        context.PlayerCharacters.Add(character);
        await context.SaveAuditedChangesAsync(Operation("Create"));
        context.ChangeTracker.Clear();
        var detached = new PlayerCharacter
        {
            Id = character.Id, Name = "Подмена", RowVersion = character.RowVersion
        };
        context.PlayerCharacters.Update(detached);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveAuditedChangesAsync(Operation()));
        Assert.Equal("Герой", (await context.PlayerCharacters.AsNoTracking().SingleAsync()).Name);
    }

    /// <summary>Проверяет запрет повторного присоединения ранее отсоединённого экземпляра.</summary>
    [Fact]
    public async Task SaveChanges_ReattachedCharacter_RejectsChanges()
    {
        var (context, connection) = await CreateContextAsync();
        await using var ownedConnection = connection;
        await using var ownedContext = context;
        var character = new PlayerCharacter { Id = Guid.NewGuid(), Name = "Герой" };
        context.PlayerCharacters.Add(character);
        await context.SaveAuditedChangesAsync(Operation("Create"));
        context.ChangeTracker.Clear();
        character.Name = "Подмена";
        context.PlayerCharacters.Update(character);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveAuditedChangesAsync(Operation()));
    }

    /// <summary>Проверяет, что физическое удаление не обходит восстановление.</summary>
    [Fact]
    public async Task SaveChanges_PhysicalDelete_IsRejected()
    {
        var (context, connection) = await CreateContextAsync();
        await using var ownedConnection = connection;
        await using var ownedContext = context;
        var character = new PlayerCharacter { Id = Guid.NewGuid(), Name = "Герой" };
        context.PlayerCharacters.Add(character);
        await context.SaveAuditedChangesAsync(Operation("Create"));
        context.PlayerCharacters.Remove(character);
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveAuditedChangesAsync(Operation("Delete")));
        context.ChangeTracker.Clear();
        Assert.Single(await context.PlayerCharacters.ToListAsync());
    }

    /// <summary>Проверяет конкурентные изменения принадлежащей персонажу сумки.</summary>
    [Fact]
    public async Task SaveChanges_ConcurrentBagUpdates_RejectsStaleWrite()
    {
        var (first, connection) = await CreateContextAsync();
        await using var ownedConnection = connection;
        await using var firstContext = first;
        var character = new PlayerCharacter { Id = Guid.NewGuid(), Name = "Герой" };
        first.PlayerCharacters.Add(character);
        await first.SaveAuditedChangesAsync(Operation("Create"));

        var options = new DbContextOptionsBuilder<PotionCraftDbContext>().UseSqlite(connection).Options;
        await using var second = new PotionCraftDbContext(options);
        var stale = await second.PlayerCharacters.SingleAsync();
        character.Bag.Coins = 10;
        await first.SaveAuditedChangesAsync(Operation());
        stale.Bag.Coins = 20;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveAuditedChangesAsync(Operation()));
        second.ChangeTracker.Clear();
        Assert.Equal(10, (await second.PlayerCharacters.SingleAsync()).Bag.Coins);
    }

    /// <summary>Проверяет явную запись событий для доверенных скриптов и миграций.</summary>
    [Theory]
    [InlineData("Script")]
    [InlineData("Migration")]
    public async Task SaveAuditedChanges_TrustedOperation_PreservesSource(string source)
    {
        var (context, connection) = await CreateContextAsync();
        await using var ownedConnection = connection;
        await using var ownedContext = context;
        var operation = Operation("Create") with { Source = source, AccessContext = "Admin" };
        context.PlayerCharacters.Add(new PlayerCharacter { Id = Guid.NewGuid(), Name = "Герой" });
        await context.SaveAuditedChangesAsync(operation);
        var events = await context.CharacterAuditEvents.AsNoTracking().ToListAsync();
        Assert.NotEmpty(events);
        Assert.All(events, item =>
        {
            Assert.Equal(source, item.Source);
            Assert.Equal(operation.ActorId, item.ActorId);
            Assert.Equal(operation.OperationId, item.OperationId);
            Assert.Equal(operation.Reason, item.Reason);
        });
    }

    /// <summary>Проверяет, что неподдерживаемый прямой источник не подставляется в журнал.</summary>
    [Fact]
    public async Task SaveAuditedChanges_DirectDatabaseSource_IsRejected()
    {
        var (context, connection) = await CreateContextAsync();
        await using var ownedConnection = connection;
        await using var ownedContext = context;
        context.PlayerCharacters.Add(new PlayerCharacter { Id = Guid.NewGuid(), Name = "Герой" });
        await Assert.ThrowsAsync<ArgumentException>(() =>
            context.SaveAuditedChangesAsync(Operation("Create") with { Source = "Database" }));
        Assert.Empty(await context.CharacterAuditEvents.AsNoTracking().ToListAsync());
    }

    /// <summary>Проверяет откат изменения сумки при ошибке вставки события.</summary>
    [Fact]
    public async Task SaveAuditedChanges_FailedAuditInsert_PreservesPreviousBag()
    {
        var (context, connection) = await CreateContextAsync();
        await using var ownedConnection = connection;
        await using var ownedContext = context;
        var character = new PlayerCharacter { Id = Guid.NewGuid(), Name = "Герой" };
        context.PlayerCharacters.Add(character);
        await context.SaveAuditedChangesAsync(Operation("Create"));
        var previousCount = await context.CharacterAuditEvents.CountAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TRIGGER reject_update_audit BEFORE INSERT ON CharacterAuditEvents
            BEGIN SELECT RAISE(ABORT, 'audit failure'); END;
            """;
        await command.ExecuteNonQueryAsync();
        character.Bag.Coins = 10;
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveAuditedChangesAsync(Operation()));
        context.ChangeTracker.Clear();
        Assert.Equal(0, (await context.PlayerCharacters.SingleAsync()).Bag.Coins);
        Assert.Equal(previousCount, await context.CharacterAuditEvents.CountAsync());
    }

    /// <summary>Проверяет, что повторное применение стартовой миграции сохраняет признаки удаления и аудит.</summary>
    [Fact]
    public async Task InitialMigration_ReapplyingPreservesDeletedStateAndHistory()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<PotionCraftDbContext>().UseSqlite(connection).Options;
        await using var context = new PotionCraftDbContext(options);
        await context.Database.MigrateAsync();
        var character = new PlayerCharacter { Id = Guid.NewGuid(), Name = "Герой" };
        context.PlayerCharacters.Add(character);
        await context.SaveAuditedChangesAsync(Operation("Create"));
        character.IsDeleted = true;
        await context.SaveAuditedChangesAsync(Operation("Delete"));
        var count = await context.CharacterAuditEvents.CountAsync();

        await context.Database.MigrateAsync();

        context.ChangeTracker.Clear();
        Assert.True((await context.PlayerCharacters.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        Assert.Equal(count, await context.CharacterAuditEvents.CountAsync());
    }
}
