using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PotionCraft.Repository;

namespace PotionCraft.Tests.Repository;

/// <summary>
/// Проверки миграции связи игроков с Мастерами.
/// </summary>
public class PlayerMasterAssignmentMigrationTests
{
    /// <summary>
    /// Проверяет, что миграция оставляет старые назначения пустыми и очищает ссылку после удаления Мастера.
    /// </summary>
    [Fact]
    public async Task AssignPlayersToMasters_ExistingUsersRemainUnassignedAndMasterDeletionClearsLink()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<PotionCraftDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var context = new PotionCraftDbContext(options);
        var migrator = context.Database.GetService<IMigrator>();
        await migrator.MigrateAsync("20261228165619_AddCharacterOwnership");

        var playerId = Guid.NewGuid();
        var masterId = Guid.NewGuid();
        await InsertLegacyUserAsync(connection, playerId);
        await InsertLegacyUserAsync(connection, masterId);

        await migrator.MigrateAsync();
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

    /// <summary>
    /// Добавляет учетную запись в схему до появления связи с Мастером.
    /// </summary>
    /// <param name="connection">Открытое соединение SQLite.</param>
    /// <param name="userId">Идентификатор учетной записи.</param>
    private static async Task InsertLegacyUserAsync(SqliteConnection connection, Guid userId)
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
