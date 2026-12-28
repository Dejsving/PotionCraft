using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PotionCraft.Repository;

namespace PotionCraft.Tests.Repository;

/// <summary>
/// Проверки стартовой миграции схемы персонажей.
/// </summary>
public class CharacterOwnershipMigrationTests
{
    /// <summary>
    /// Проверяет наличие стартовой миграции и итоговых полей персонажа.
    /// </summary>
    [Fact]
    public async Task InitialMigration_CreatesCurrentCharacterSchemaWithOptionalOwner()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<PotionCraftDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var context = new PotionCraftDbContext(options);
        await context.Database.MigrateAsync();

        Assert.Contains(context.Database.GetMigrations(), migration => migration.EndsWith("_InitialCreate"));

        await using var tablesCommand = connection.CreateCommand();
        tablesCommand.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table';";
        await using var tablesReader = await tablesCommand.ExecuteReaderAsync();
        var tables = new List<string>();
        while (await tablesReader.ReadAsync())
            tables.Add(tablesReader.GetString(0));
        await tablesReader.DisposeAsync();

        Assert.Contains("AspNetUsers", tables);
        Assert.Contains("AspNetRoles", tables);
        Assert.Contains("Herbs", tables);
        Assert.Contains("CharacterAuditEvents", tables);

        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info('PlayerCharacters');";
        await using var reader = await command.ExecuteReaderAsync();
        var columns = new List<string>();
        var ownerIsNullable = false;
        while (await reader.ReadAsync())
        {
            var columnName = reader.GetString(1);
            columns.Add(columnName);
            if (columnName == "OwnerId")
                ownerIsNullable = reader.GetInt32(3) == 0;
        }

        Assert.Contains("IsDeleted", columns);
        Assert.True(ownerIsNullable, "OwnerId must be nullable in the initial schema.");

        await reader.DisposeAsync();
        command.CommandText = "PRAGMA table_info('Herbs');";
        await using var herbsReader = await command.ExecuteReaderAsync();
        var herbColumns = new List<string>();
        while (await herbsReader.ReadAsync())
            herbColumns.Add(herbsReader.GetString(1));

        Assert.Contains("FormulaDiceCount", herbColumns);
        Assert.Contains("FormulaPrefix", herbColumns);
        Assert.Contains("RequiresDmJudgement", herbColumns);
    }
}
