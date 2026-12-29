using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PotionCraft.Contracts;
using PotionCraft.Contracts.Identity;
using PotionCraft.Contracts.Models;
using PotionCraft.Repository;
using PotionCraft.Repository.Repositories;
using PotionCraft.Server.Controllers;
using PotionCraft.Tests.Infrastructure;

namespace PotionCraft.Tests.Api;

/// <summary>Проверяет операции рюкзака с настоящим сохранением и аудитом SQLite.</summary>
public sealed class CharacterBagControllerTests : IDisposable
{
    /// <summary>Общая база данных теста.</summary>
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    /// <summary>Владелец персонажа.</summary>
    private readonly Guid _ownerId = Guid.NewGuid();

    /// <summary>Открывает временную базу.</summary>
    public CharacterBagControllerTests() => _connection.Open();

    /// <summary>Освобождает соединение.</summary>
    public void Dispose() => _connection.Dispose();

    /// <summary>Создаёт контекст с доверенной операцией аудита.</summary>
    private PotionCraftDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<PotionCraftDbContext>().UseSqlite(_connection).Options;
        return new PotionCraftDbContext(options) { CurrentAuditOperation = TestAudit.Create() };
    }

    /// <summary>Создаёт схему и владельца персонажа.</summary>
    private async Task CreateDatabase(PotionCraftDbContext db)
    {
        await db.Database.EnsureCreatedAsync();
        db.Users.Add(new ApplicationUser { Id = _ownerId, UserName = "owner" });
        await db.SaveChangesAsync();
    }

    /// <summary>Создаёт контроллер от имени указанного пользователя.</summary>
    private CharacterBagController CreateController(PotionCraftDbContext db, Guid userId)
        => new(new PlayerCharacterRepository(db), new HerbRepository(db))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Role, UserRoles.Player)], "test"))
                }
            }
        };

    /// <summary>Проверяет сохранение травы, её удаление и снимки аудита.</summary>
    [Fact]
    public async Task HerbChanges_ArePersistedAndAudited()
    {
        var character = new PlayerCharacter { Name = "Герой", OwnerId = _ownerId };
        var herb = new Herb { Name = "Мята" };
        await using (var db = CreateContext())
        {
            await CreateDatabase(db);
            db.PlayerCharacters.Add(character);
            db.Herbs.Add(herb);
            await db.SaveChangesAsync();
        }
        await using (var db = CreateContext())
        {
            var result = await CreateController(db, _ownerId).UpdateItem(character.Id,
                new("herb", herb.Id, null, 3, true), default);
            Assert.IsType<OkObjectResult>(result);
        }
        await using (var db = CreateContext())
        {
            var saved = await db.PlayerCharacters.SingleAsync();
            Assert.Equal(3, saved.Bag.Herbs[herb.Id].Quantity);
            Assert.Contains(await db.CharacterAuditEvents.ToListAsync(), e => e.Field == "Bag.Herbs" && e.NewValue!.Contains(herb.Id.ToString()));
            var result = await CreateController(db, _ownerId).UpdateItem(character.Id,
                new("herb", herb.Id, null, 3, false), default);
            Assert.IsType<OkObjectResult>(result);
        }
        await using (var db = CreateContext())
            Assert.Empty((await db.PlayerCharacters.SingleAsync()).Bag.Herbs);
    }

    /// <summary>Проверяет создание, повторное добавление и удаление зелья и яда.</summary>
    [Theory]
    [InlineData("potion")]
    [InlineData("poison")]
    public async Task PotionChanges_CreateAndUpdateStoredItem(string category)
    {
        var character = new PlayerCharacter { Name = "Герой", OwnerId = _ownerId };
        await using (var db = CreateContext())
        {
            await CreateDatabase(db);
            db.PlayerCharacters.Add(character);
            await db.SaveChangesAsync();
        }
        Guid itemId;
        await using (var db = CreateContext())
        {
            var result = await CreateController(db, _ownerId).UpdateItem(character.Id, new(category, null, "Настой", 2, true), default);
            var bag = Assert.IsType<CharacterBag>(Assert.IsType<OkObjectResult>(result).Value);
            itemId = Assert.Single(category == "potion" ? bag.Potions : bag.Poisons).Key;
        }
        await using (var db = CreateContext())
        {
            var controller = CreateController(db, _ownerId);
            Assert.IsType<OkObjectResult>(await controller.UpdateItem(character.Id, new(category, itemId, null, 1, true), default));
        }
        await using (var db = CreateContext())
        {
            var bag = (await db.PlayerCharacters.SingleAsync()).Bag;
            Assert.Equal(3, (category == "potion" ? bag.Potions : bag.Poisons)[itemId].Quantity);
            Assert.IsType<BadRequestObjectResult>(await CreateController(db, _ownerId).UpdateItem(character.Id, new(category, itemId, null, 4, false), default));
            Assert.IsType<OkObjectResult>(await CreateController(db, _ownerId).UpdateItem(character.Id, new(category, itemId, null, 3, false), default));
        }
        await using (var db = CreateContext())
        {
            var bag = (await db.PlayerCharacters.SingleAsync()).Bag;
            Assert.Empty(category == "potion" ? bag.Potions : bag.Poisons);
            Assert.Contains(await db.CharacterAuditEvents.ToListAsync(), e => e.Field == (category == "potion" ? "Bag.Potions" : "Bag.Poisons"));
        }
    }

    /// <summary>Проверяет отказ чужому пользователю и отклонение некорректного количества.</summary>
    [Fact]
    public async Task UpdateItem_RejectsUnauthorizedAndInvalidRequests()
    {
        var character = new PlayerCharacter { Name = "Герой", OwnerId = _ownerId };
        await using var db = CreateContext();
        await CreateDatabase(db);
        db.PlayerCharacters.Add(character);
        await db.SaveChangesAsync();
        Assert.IsType<NotFoundObjectResult>(await CreateController(db, Guid.NewGuid()).UpdateItem(character.Id, new("potion", null, "Зелье", 1, true), default));
        Assert.IsType<BadRequestObjectResult>(await CreateController(db, _ownerId).UpdateItem(character.Id, new("potion", null, "Зелье", 0, true), default));
        Assert.IsType<BadRequestObjectResult>(await CreateController(db, _ownerId).UpdateItem(character.Id, new("herb", Guid.NewGuid(), null, 1, true), default));
        Assert.Empty(character.Bag.Potions);
    }

    /// <summary>Проверяет запрет отрицательного баланса, отрицательных входных значений и переполнения.</summary>
    [Fact]
    public async Task UpdateCoins_ValidatesAmounts()
    {
        var character = new PlayerCharacter { Name = "Герой", OwnerId = _ownerId };
        character.Bag.Coins = 10;
        await using var db = CreateContext();
        await CreateDatabase(db);
        db.PlayerCharacters.Add(character);
        await db.SaveChangesAsync();
        var controller = new CharactersController(new PlayerCharacterRepository(db))
        {
            ControllerContext = CreateController(db, _ownerId).ControllerContext
        };
        Assert.IsType<BadRequestObjectResult>(await controller.UpdateCoins(character.Id, new() { Copper = -1, IsAdd = true }));
        Assert.IsType<BadRequestObjectResult>(await controller.UpdateCoins(character.Id, new() { Copper = 11, IsAdd = false }));
        Assert.IsType<BadRequestObjectResult>(await controller.UpdateCoins(character.Id, new() { Gold = int.MaxValue, IsAdd = true }));
        Assert.IsType<OkObjectResult>(await controller.UpdateCoins(character.Id, new() { Copper = 10, IsAdd = false }));
        Assert.Equal(0, character.Bag.Coins);
    }
}
