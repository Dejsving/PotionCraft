using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PotionCraft.Repository;

namespace PotionCraft.Tests.Repository;

/// <summary>
/// Проверки миграции, добавляющей постоянного владельца персонажу.
/// </summary>
public class CharacterOwnershipMigrationTests
{
    /// <summary>
    /// Проверяет, что ранее созданные персонажи остаются без владельца после применения миграции.
    /// </summary>
    [Fact]
    public async Task AddCharacterOwnership_ExistingCharacterRemainsUnassigned()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<PotionCraftDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var context = new PotionCraftDbContext(options);
        var migrator = context.Database.GetService<IMigrator>();
        await migrator.MigrateAsync("20261022195245_AddEmailConfirmationCode");
        var characterId = Guid.NewGuid();
        await InsertLegacyCharacterAsync(connection, characterId);

        await migrator.MigrateAsync();

        var migratedCharacter = await context.PlayerCharacters.SingleAsync(character => character.Id == characterId);
        Assert.Null(migratedCharacter.OwnerId);
    }

    /// <summary>
    /// Добавляет строку персонажа в схему до появления столбца OwnerId.
    /// </summary>
    /// <param name="connection">Открытое соединение SQLite.</param>
    /// <param name="characterId">Идентификатор тестового персонажа.</param>
    private static async Task InsertLegacyCharacterAsync(SqliteConnection connection, Guid characterId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO PlayerCharacters (
                Id, Name, Intelligence, Wisdom, ProficiencyBonus, RowVersion,
                AlchemistTool_Proficiency, AlchemistTool_Expertise, AlchemistTool_Modifier,
                HerbalismTool_Proficiency, HerbalismTool_Expertise, HerbalismTool_Modifier,
                PoisonerTool_Proficiency, PoisonerTool_Expertise, PoisonerTool_Modifier,
                Bag_Id, Bag_Herbs, Bag_Potions, Bag_Poisons, Bag_Coins, SelectedBy
            ) VALUES (
                $id, 'Старый персонаж', 10, 10, 2, $rowVersion,
                0, 0, 0, 0, 0, 0, 0, 0, 0,
                $bagId, '{}', '{}', '{}', 0, NULL
            );
            """;
        command.Parameters.AddWithValue("$id", characterId);
        command.Parameters.AddWithValue("$bagId", characterId);
        command.Parameters.AddWithValue("$rowVersion", new byte[16]);
        await command.ExecuteNonQueryAsync();
    }
}
