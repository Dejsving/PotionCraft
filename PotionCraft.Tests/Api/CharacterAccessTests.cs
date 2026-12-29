using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Moq;
using PotionCraft.Contracts;
using PotionCraft.Contracts.DiceRolls;
using PotionCraft.Contracts.Enums;
using PotionCraft.Contracts.Identity;
using PotionCraft.Contracts.Interfaces;
using PotionCraft.Contracts.Models;
using PotionCraft.Repository;
using PotionCraft.Repository.Abstraction;
using PotionCraft.Repository.Repositories;
using PotionCraft.Server.Controllers;
using PotionCraft.Server.Services.Gathering;
using PotionCraft.Tests.Infrastructure;

namespace PotionCraft.Tests.Api;

/// <summary>Проверяет доступ к операциям с персонажами на реальной базе SQLite.</summary>
public class CharacterAccessTests : IDisposable
{
    /// <summary>Контекст тестовой базы.</summary>
    private readonly PotionCraftDbContext _db;
    /// <summary>Открытое соединение тестовой базы.</summary>
    private readonly SqliteConnection _connection;
    /// <summary>Репозиторий персонажей.</summary>
    private readonly PlayerCharacterRepository _repository;
    /// <summary>Игрок-владелец.</summary>
    private readonly ApplicationUser _owner = new() { Id = Guid.NewGuid(), UserName = "owner" };
    /// <summary>Посторонний игрок.</summary>
    private readonly ApplicationUser _other = new() { Id = Guid.NewGuid(), UserName = "other" };
    /// <summary>Мастер владельца.</summary>
    private readonly ApplicationUser _master = new() { Id = Guid.NewGuid(), UserName = "master" };
    /// <summary>Другой мастер.</summary>
    private readonly ApplicationUser _otherMaster = new() { Id = Guid.NewGuid(), UserName = "other-master" };
    /// <summary>Администратор.</summary>
    private readonly ApplicationUser _admin = new() { Id = Guid.NewGuid(), UserName = "admin" };
    /// <summary>Проверяемый персонаж с владельцем.</summary>
    private readonly PlayerCharacter _character = new() { Id = Guid.NewGuid(), Name = "Герой", Bag = new() { Coins = 10000 } };
    /// <summary>Персонаж без владельца.</summary>
    private readonly PlayerCharacter _orphan = new() { Id = Guid.NewGuid(), Name = "Без владельца", Bag = new() { Coins = 10000 } };
    /// <summary>Трава для сбора и торговли.</summary>
    private readonly Herb _herb = new() { Id = Guid.NewGuid(), Name = "Трава" };

    /// <summary>Создаёт пользователей, назначение мастера и персонажей.</summary>
    public CharacterAccessTests()
    {
        (_db, _connection) = TestDbContextFactory.Create();
        _repository = new PlayerCharacterRepository(_db);
        _owner.MasterId = _master.Id;
        _character.OwnerId = _owner.Id;
        _db.Users.AddRange(_owner, _other, _master, _otherMaster, _admin);
        _db.PlayerCharacters.AddRange(_character, _orphan);
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
    }

    /// <summary>Освобождает тестовую базу.</summary>
    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    /// <summary>Проверяет все операции для владельца, других пользователей и персонажа без владельца.</summary>
    [Theory]
    [InlineData("owner", false, true)]
    [InlineData("other", false, false)]
    [InlineData("master", false, true)]
    [InlineData("other-master", false, false)]
    [InlineData("admin", false, true)]
    [InlineData("owner", true, false)]
    [InlineData("master", true, false)]
    [InlineData("admin", true, true)]
    public async Task Operations_RespectAccessMatrix(string actor, bool orphan, bool allowed)
    {
        var (userId, role) = actor switch
        {
            "owner" => (_owner.Id, UserRoles.Player),
            "other" => (_other.Id, UserRoles.Player),
            "master" => (_master.Id, UserRoles.Master),
            "other-master" => (_otherMaster.Id, UserRoles.Master),
            _ => (_admin.Id, UserRoles.Admin)
        };
        var target = orphan ? _orphan : _character;
        if (!allowed)
        {
            var saved = await _repository.GetByIdAsync(target.Id);
            saved!.SelectedBy = userId;
            await _repository.UpdateAsync(saved);
            _db.ChangeTracker.Clear();
        }

        var principal = IdentityTestHost.CreatePrincipal(userId, role);
        var context = new ControllerContext
        {
            HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = principal }
        };
        var characters = new CharactersController(_repository) { ControllerContext = context };
        var herbs = new Mock<IHerbRepository>();
        herbs.Setup(repository => repository.GetAllAsync()).ReturnsAsync([_herb]);
        var dice = new Mock<IDiceRoller>();
        dice.Setup(roller => roller.Roll(It.IsAny<DiceRoll>())).Returns(20);
        var gatheringService = new Mock<IGatheringService>();
        gatheringService.Setup(service => service.GatherHerbAsync(It.IsAny<GatheringRequest>()))
            .ReturnsAsync(new GatheringResult { Herb = _herb, Quantity = 1 });
        var gathering = new GatheringController(_repository, gatheringService.Object, dice.Object) { ControllerContext = context };
        var price = new Mock<IPriceCalculator>();
        price.Setup(calculator => calculator.GetBuyPrice(It.IsAny<RarityEnum>(), It.IsAny<int>())).Returns(1);
        var shop = new ShopController(herbs.Object, _repository, price.Object,
            Mock.Of<IInventoryGenerator>(), _db) { ControllerContext = context };

        var list = Assert.IsType<OkObjectResult>(await characters.GetAll());
        var listed = Assert.IsType<List<PlayerCharacter>>(list.Value);
        Assert.Equal(allowed, listed.Any(character => character.Id == target.Id));
        if (role != UserRoles.Admin)
            Assert.DoesNotContain(listed, character => character.Id == _orphan.Id);

        var bag = await characters.GetBag(target.Id);
        var coins = await characters.UpdateCoins(target.Id, new CharactersController.CoinsUpdateRequest { Copper = 10, IsAdd = true });
        var select = await characters.Select(target.Id);
        var deselect = await characters.Deselect(target.Id);
        var gather = await gathering.Gather(target.Id, new GatheringApiRequest(TerrainEnum.Forest, false, false, false, false, 1, 1));
        var trade = await shop.ExecuteTrade(new TradeRequest
        {
            CharacterId = target.Id,
            ItemsToBuy = [new TradeItem { ItemId = _herb.Id, Quantity = 1 }]
        });

        if (allowed)
        {
            Assert.IsType<OkObjectResult>(bag);
            Assert.IsType<OkObjectResult>(coins);
            Assert.IsType<OkObjectResult>(select);
            Assert.IsType<OkResult>(deselect);
            Assert.IsType<OkObjectResult>(gather);
            Assert.IsType<OkObjectResult>(trade);
        }
        else
        {
            Assert.IsType<NotFoundObjectResult>(bag);
            Assert.IsType<NotFoundObjectResult>(coins);
            Assert.IsType<NotFoundObjectResult>(select);
            Assert.IsType<NotFoundObjectResult>(deselect);
            Assert.IsType<NotFoundObjectResult>(gather);
            Assert.IsType<NotFoundObjectResult>(trade);
            dice.Verify(roller => roller.Roll(It.IsAny<DiceRoll>()), Times.Never);
            herbs.Verify(repository => repository.GetAllAsync(), Times.Never);
        }

        _db.ChangeTracker.Clear();
        var persisted = await _repository.GetByIdAsync(target.Id);
        Assert.Equal(allowed ? 9910 : 10000, persisted!.Bag.Coins);
        Assert.Equal(allowed ? 2 : 0, persisted.Bag.Herbs.Values.Sum(result => result.Quantity));
        Assert.Equal(allowed ? null : userId, persisted.SelectedBy);
    }

    /// <summary>Проверяет немедленное применение смены мастера и назначения владельца.</summary>
    [Fact]
    public async Task AssignmentChanges_AreAppliedOnNextRequest()
    {
        var context = new ControllerContext
        {
            HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
            {
                User = IdentityTestHost.CreatePrincipal(_master.Id, UserRoles.Master)
            }
        };
        var controller = new CharactersController(_repository) { ControllerContext = context };

        Assert.IsType<OkObjectResult>(await controller.GetBag(_character.Id));
        Assert.IsType<NotFoundObjectResult>(await controller.GetBag(_orphan.Id));
        var owner = await _db.Users.FindAsync(_owner.Id);
        owner!.MasterId = _otherMaster.Id;
        await _db.SaveChangesAsync();
        Assert.IsType<NotFoundObjectResult>(await controller.GetBag(_character.Id));
        Assert.Empty(Assert.IsType<List<PlayerCharacter>>(Assert.IsType<OkObjectResult>(await controller.GetAll()).Value));

        owner.MasterId = _master.Id;
        await _db.SaveChangesAsync();
        Assert.True(await _repository.SetOwnerAsync(_orphan.Id, _owner.Id));
        Assert.IsType<OkObjectResult>(await controller.GetBag(_orphan.Id));
        Assert.Equal(2, Assert.IsType<List<PlayerCharacter>>(Assert.IsType<OkObjectResult>(await controller.GetAll()).Value).Count);
    }

    /// <summary>Проверяет доступ мастера к собственному персонажу и переключение между ним и персонажем игрока.</summary>
    [Fact]
    public async Task Master_OwnCharacter_IsAccessibleAndSwitchingReleasesPrevious()
    {
        var own = new PlayerCharacter { Id = Guid.NewGuid(), Name = "Персонаж мастера", OwnerId = _master.Id };
        _db.PlayerCharacters.Add(own);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        var controller = new CharactersController(_repository)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
                {
                    User = IdentityTestHost.CreatePrincipal(_master.Id, UserRoles.Master)
                }
            }
        };

        var listed = Assert.IsType<List<PlayerCharacter>>(Assert.IsType<OkObjectResult>(await controller.GetAll()).Value);
        Assert.Contains(listed, character => character.Id == own.Id);
        Assert.Contains(listed, character => character.Id == _character.Id);
        Assert.IsType<OkObjectResult>(await controller.GetBag(own.Id));
        Assert.IsType<OkObjectResult>(await controller.Select(own.Id));
        Assert.IsType<OkObjectResult>(await controller.Select(_character.Id));
        _db.ChangeTracker.Clear();
        Assert.Null((await _repository.GetByIdAsync(own.Id))!.SelectedBy);
        Assert.Equal(_master.Id, (await _repository.GetByIdAsync(_character.Id))!.SelectedBy);
        Assert.IsType<OkObjectResult>(await controller.Select(own.Id));
        _db.ChangeTracker.Clear();
        Assert.Null((await _repository.GetByIdAsync(_character.Id))!.SelectedBy);
        Assert.Equal(_master.Id, (await _repository.GetByIdAsync(own.Id))!.SelectedBy);
    }

    /// <summary>Проверяет, что созданный персонаж принадлежит мастеру или администратору и доступен создателю.</summary>
    [Theory]
    [InlineData(UserRoles.Master)]
    [InlineData(UserRoles.Admin)]
    public async Task Create_MasterOrAdmin_CreatesAccessibleOwnCharacter(string role)
    {
        var userId = role == UserRoles.Master ? _master.Id : _admin.Id;
        var controller = new CharactersController(_repository)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
                {
                    User = IdentityTestHost.CreatePrincipal(userId, role)
                }
            }
        };
        var request = new CreateCharacterRequest("Новый герой", 10, 10, 2, 0, 0, 0, 0, 0, 0);

        var character = Assert.IsType<PlayerCharacter>(Assert.IsType<OkObjectResult>(await controller.Create(request)).Value);
        Assert.Equal(userId, character.OwnerId);
        Assert.Contains(Assert.IsType<List<PlayerCharacter>>(Assert.IsType<OkObjectResult>(await controller.GetAll()).Value),
            item => item.Id == character.Id);
        Assert.IsType<OkObjectResult>(await controller.Select(character.Id));
    }

    /// <summary>Проверяет редактирование по общей матрице доступа и сохранение остальных данных.</summary>
    [Theory]
    [InlineData("owner", false, true)]
    [InlineData("other", false, false)]
    [InlineData("master", false, true)]
    [InlineData("other-master", false, false)]
    [InlineData("admin", false, true)]
    [InlineData("owner", true, false)]
    [InlineData("master", true, false)]
    [InlineData("admin", true, true)]
    public async Task Update_RespectsAccessAndPreservesBagAndOwnership(string actor, bool orphan, bool allowed)
    {
        var (userId, role) = actor switch
        {
            "owner" => (_owner.Id, UserRoles.Player),
            "other" => (_other.Id, UserRoles.Player),
            "master" => (_master.Id, UserRoles.Master),
            "other-master" => (_otherMaster.Id, UserRoles.Master),
            _ => (_admin.Id, UserRoles.Admin)
        };
        var target = orphan ? _orphan : _character;
        var saved = await _repository.GetByIdAsync(target.Id);
        saved!.SelectedBy = _owner.Id;
        saved.Bag.Herbs[_herb.Id] = new GatheringResult { Herb = _herb, Quantity = 4 };
        await _repository.UpdateAsync(saved);
        var bagId = saved.Bag.Id;
        _db.ChangeTracker.Clear();
        var controller = new CharactersController(_repository)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
                {
                    User = IdentityTestHost.CreatePrincipal(userId, role)
                }
            }
        };
        var request = new UpdateCharacterRequest(" Новое имя ", 100, 0, 6, 2, -3, 1, 0, 0, 3);

        var result = await controller.Update(target.Id, request);

        if (allowed)
            Assert.IsType<OkObjectResult>(result);
        else
            Assert.IsType<NotFoundObjectResult>(result);
        _db.ChangeTracker.Clear();
        var persisted = (await _repository.GetByIdAsync(target.Id))!;
        Assert.Equal(target.Id, persisted.Id);
        Assert.Equal(target.OwnerId, persisted.OwnerId);
        Assert.Equal(_owner.Id, persisted.SelectedBy);
        Assert.Equal(bagId, persisted.Bag.Id);
        Assert.Equal(10000, persisted.Bag.Coins);
        Assert.Equal(4, persisted.Bag.Herbs[_herb.Id].Quantity);
        Assert.Equal(allowed ? "Новое имя" : target.Name, persisted.Name);
        if (allowed)
        {
            Assert.Equal(100, persisted.Intelligence);
            Assert.Equal(0, persisted.Wisdom);
            Assert.Equal(6, persisted.ProficiencyBonus);
            Assert.True(persisted.HerbalismTool.Proficiency);
            Assert.True(persisted.HerbalismTool.Expertise);
            Assert.Equal(-3, persisted.HerbalismTool.Modifier);
            Assert.True(persisted.AlchemistTool.Proficiency);
            Assert.False(persisted.AlchemistTool.Expertise);
            Assert.Equal(0, persisted.AlchemistTool.Modifier);
            Assert.False(persisted.PoisonerTool.Proficiency);
            Assert.False(persisted.PoisonerTool.Expertise);
            Assert.Equal(3, persisted.PoisonerTool.Modifier);
        }
    }

    /// <summary>Проверяет список и изменение персонажей после переназначения игрока другому Мастеру.</summary>
    [Fact]
    public async Task MasterAssignmentChange_ImmediatelyChangesListAndUpdateAccess()
    {
        var otherPlayer = await _db.Users.FindAsync(_other.Id);
        otherPlayer!.MasterId = _otherMaster.Id;
        var otherCharacter = new PlayerCharacter { Id = Guid.NewGuid(), Name = "Другой герой", OwnerId = _other.Id };
        _db.PlayerCharacters.Add(otherCharacter);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var master = new CharactersController(_repository)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
                {
                    User = IdentityTestHost.CreatePrincipal(_master.Id, UserRoles.Master)
                }
            }
        };
        var otherMaster = new CharactersController(_repository)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
                {
                    User = IdentityTestHost.CreatePrincipal(_otherMaster.Id, UserRoles.Master)
                }
            }
        };
        var request = new UpdateCharacterRequest("Новое имя", 10, 10, 2, 0, 0, 0, 0, 0, 0);

        var initialList = Assert.IsType<List<PlayerCharacter>>(Assert.IsType<OkObjectResult>(await master.GetAll()).Value);
        Assert.Equal(_character.Id, Assert.Single(initialList).Id);
        Assert.IsType<NotFoundObjectResult>(await master.Update(otherCharacter.Id, request));
        Assert.IsType<OkObjectResult>(await master.Update(_character.Id, request));

        var owner = await _db.Users.FindAsync(_owner.Id);
        owner!.MasterId = _otherMaster.Id;
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        Assert.Empty(Assert.IsType<List<PlayerCharacter>>(Assert.IsType<OkObjectResult>(await master.GetAll()).Value));
        Assert.IsType<NotFoundObjectResult>(await master.Update(_character.Id, request));
        var newList = Assert.IsType<List<PlayerCharacter>>(Assert.IsType<OkObjectResult>(await otherMaster.GetAll()).Value);
        Assert.Equal(2, newList.Count);
        Assert.Contains(newList, character => character.Id == _character.Id);
        Assert.Contains(newList, character => character.Id == otherCharacter.Id);
        Assert.IsType<OkObjectResult>(await otherMaster.Update(_character.Id, request with { Name = "После назначения" }));
        _db.ChangeTracker.Clear();
        Assert.Equal(_owner.Id, (await _repository.GetByIdAsync(_character.Id))!.OwnerId);
        Assert.Equal(_otherMaster.Id, (await _db.Users.FindAsync(_owner.Id))!.MasterId);
    }

    /// <summary>Проверяет, что занятое имя возвращает конфликт и не меняет персонажа в базе.</summary>
    [Fact]
    public async Task Update_DuplicateName_ReturnsConflictAndDoesNotSave()
    {
        var controller = new CharactersController(_repository)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
                {
                    User = IdentityTestHost.CreatePrincipal(_owner.Id, UserRoles.Player)
                }
            }
        };
        var request = new UpdateCharacterRequest(_orphan.Name, 10, 10, 2, 0, 0, 0, 0, 0, 0);

        Assert.IsType<ConflictObjectResult>(await controller.Update(_character.Id, request));
        _db.ChangeTracker.Clear();
        Assert.Equal(_character.Name, (await _repository.GetByIdAsync(_character.Id))!.Name);
    }

    /// <summary>Проверяет, что выбор нового персонажа не изменяет ранее выбранного после отзыва доступа.</summary>
    [Fact]
    public async Task Select_PreviouslySelectedCharacterIsNoLongerAccessible_DoesNotChangeIt()
    {
        var oldCharacter = await _repository.GetByIdAsync(_character.Id);
        oldCharacter!.SelectedBy = _master.Id;
        await _repository.UpdateAsync(oldCharacter);
        var owner = await _db.Users.FindAsync(_owner.Id);
        var other = await _db.Users.FindAsync(_other.Id);
        owner!.MasterId = _otherMaster.Id;
        other!.MasterId = _master.Id;
        var newCharacter = new PlayerCharacter { Id = Guid.NewGuid(), Name = "Новый", OwnerId = _other.Id };
        _db.PlayerCharacters.Add(newCharacter);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var controller = new CharactersController(_repository)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
                {
                    User = IdentityTestHost.CreatePrincipal(_master.Id, UserRoles.Master)
                }
            }
        };
        Assert.IsType<OkObjectResult>(await controller.Select(newCharacter.Id));
        _db.ChangeTracker.Clear();
        Assert.Equal(_master.Id, (await _repository.GetByIdAsync(_character.Id))!.SelectedBy);
        Assert.Equal(_master.Id, (await _repository.GetByIdAsync(newCharacter.Id))!.SelectedBy);
    }

    /// <summary>Проверяет, что недоступная сделка не раскрывается даже при пустом запросе.</summary>
    [Fact]
    public async Task Trade_EmptyRequestForOtherCharacter_ReturnsNotFound()
    {
        var shop = new ShopController(Mock.Of<IHerbRepository>(), _repository,
            Mock.Of<IPriceCalculator>(), Mock.Of<IInventoryGenerator>(), _db)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
                {
                    User = IdentityTestHost.CreatePrincipal(_other.Id, UserRoles.Player)
                }
            }
        };

        Assert.IsType<NotFoundObjectResult>(await shop.ExecuteTrade(new TradeRequest { CharacterId = _character.Id }));
    }
}
