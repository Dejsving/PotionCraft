using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PotionCraft.Contracts.Identity;
using PotionCraft.Repository;

namespace PotionCraft.Tests.Repository;

/// <summary>
/// Проверки стартовой схемы связи игроков с Мастерами.
/// </summary>
public class PlayerMasterAssignmentMigrationTests
{
    /// <summary>
    /// Проверяет, что стартовая схема позволяет назначать Мастера и очищает ссылку при его удалении.
    /// </summary>
    [Fact]
    public async Task InitialMigration_MasterDeletionClearsPlayerAssignment()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<PotionCraftDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var context = new PotionCraftDbContext(options);
        await context.Database.MigrateAsync();
        Assert.Contains(context.Database.GetMigrations(), migration => migration.EndsWith("_InitialCreate"));

        var playerId = Guid.NewGuid();
        var masterId = Guid.NewGuid();
        await InsertUserAsync(connection, playerId);
        await InsertUserAsync(connection, masterId);

        Assert.Null(await ReadMasterIdAsync(connection, playerId));

        await using (var assign = connection.CreateCommand())
        {
            assign.CommandText = "UPDATE AspNetUsers SET MasterId = $masterId WHERE Id = $playerId;";
            assign.Parameters.AddWithValue("$masterId", masterId.ToString());
            assign.Parameters.AddWithValue("$playerId", playerId.ToString());
            await assign.ExecuteNonQueryAsync();
        }

        await using (var deleteMaster = connection.CreateCommand())
        {
            deleteMaster.CommandText = "DELETE FROM AspNetUsers WHERE Id = $masterId;";
            deleteMaster.Parameters.AddWithValue("$masterId", masterId.ToString());
            await deleteMaster.ExecuteNonQueryAsync();
        }

        Assert.Null(await ReadMasterIdAsync(connection, playerId));
    }

    /// <summary>Проверяет обновление существующей базы с сохранением назначения и созданием приглашений.</summary>
    [Fact]
    public async Task InvitationMigration_UpgradesExistingDatabaseWithoutLosingAssignments()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<PotionCraftDbContext>().UseSqlite(connection).Options;
        await using var context = new PotionCraftDbContext(options);
        await context.Database.GetService<IMigrator>().MigrateAsync("20261228181350_InitialCreate");
        var masterId = Guid.NewGuid();
        var playerId = Guid.NewGuid();
        context.Users.AddRange(new ApplicationUser { Id = masterId },
            new ApplicationUser { Id = playerId, MasterId = masterId });
        await context.SaveChangesAsync();

        await context.Database.MigrateAsync();
        context.MasterInvitations.Add(new MasterInvitation
        {
            Id = Guid.NewGuid(), MasterId = masterId, CodeHash = "test-hash", ExpiresAtUtcTicks = 1
        });
        await context.SaveChangesAsync();

        Assert.Equal(masterId, (await context.Users.SingleAsync(user => user.Id == playerId)).MasterId);
        Assert.Single(await context.MasterInvitations.ToListAsync());
    }

    /// <summary>
    /// Добавляет учетную запись в пустую стартовую схему.
    /// </summary>
    /// <param name="connection">Открытое соединение SQLite.</param>
    /// <param name="userId">Идентификатор учетной записи.</param>
    private static async Task InsertUserAsync(SqliteConnection connection, Guid userId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AspNetUsers (
                Id, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled,
                LockoutEnabled, AccessFailedCount, EmailConfirmationAttempts
            ) VALUES (
                $id, 0, 0, 0, 0, 0, 0
            );
            """;
        command.Parameters.AddWithValue("$id", userId.ToString());
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Читает идентификатор назначенного Мастера.
    /// </summary>
    /// <param name="connection">Открытое соединение SQLite.</param>
    /// <param name="playerId">Идентификатор игрока.</param>
    /// <returns>Идентификатор Мастера или <see langword="null"/>.</returns>
    private static async Task<string?> ReadMasterIdAsync(SqliteConnection connection, Guid playerId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT MasterId FROM AspNetUsers WHERE Id = $playerId;";
        command.Parameters.AddWithValue("$playerId", playerId.ToString());
        var result = await command.ExecuteScalarAsync();
        return result is DBNull ? null : (string?)result;
    }
}
