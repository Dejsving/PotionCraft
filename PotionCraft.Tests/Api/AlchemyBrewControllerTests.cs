using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Moq;
using PotionCraft.Contracts;
using PotionCraft.Contracts.DiceRolls;
using PotionCraft.Contracts.Enums;
using PotionCraft.Contracts.Identity;
using PotionCraft.Contracts.Interfaces;
using PotionCraft.Contracts.Models;
using PotionCraft.Contracts.Services;
using PotionCraft.Repository.Abstraction;
using PotionCraft.Server.Controllers;
using PotionCraft.Server.Services.Alchemy;

namespace PotionCraft.Tests.Api;

/// <summary>
/// Тесты варки: списание ингредиентов, бросок и добавление результата в сумку.
/// </summary>
public class AlchemyBrewControllerTests
{
    /// <summary>Владелец персонажа.</summary>
    private readonly Guid _ownerId = Guid.NewGuid();

    /// <summary>Персонаж, варящий зелья.</summary>
    private readonly PlayerCharacter _character;

    /// <summary>Основа лечебного зелья.</summary>
    private readonly Herb _base = new()
    {
        Id = Guid.NewGuid(), Name = "Шалфей", HerbType = HerbTypeEnum.HealingBase, Difficulty = 0,
        FormulaDiceCount = 2, FormulaDiceType = DiceTypeEnum.D4
    };

    /// <summary>Основа яда.</summary>
    private readonly Herb _poisonBase = new()
    {
        Id = Guid.NewGuid(), Name = "Паслён", HerbType = HerbTypeEnum.PoisonBase,
        FormulaDiceCount = 1, FormulaDiceType = DiceTypeEnum.D6
    };

    /// <summary>Макет репозитория персонажей.</summary>
    private readonly Mock<IPlayerCharacterRepository> _characters = new();

    /// <summary>Макет справочника трав.</summary>
    private readonly Mock<IHerbRepository> _herbs = new();

    /// <summary>Макет бросков.</summary>
    private readonly Mock<IDiceRoller> _dice = new();

    /// <summary>Готовит окружение: персонаж с травами в сумке.</summary>
    public AlchemyBrewControllerTests()
    {
        _character = new PlayerCharacter { Id = Guid.NewGuid(), OwnerId = _ownerId };
        _character.Bag.AddOrUpdateHerb(_base.Id, _base, 2);
        _character.Bag.AddOrUpdateHerb(_poisonBase.Id, _poisonBase, 1);
        _characters.Setup(r => r.GetByIdAsync(_character.Id)).ReturnsAsync(_character);
        _herbs.Setup(r => r.GetByIdAsync(_base.Id)).ReturnsAsync(_base);
        _herbs.Setup(r => r.GetByIdAsync(_poisonBase.Id)).ReturnsAsync(_poisonBase);
    }

    /// <summary>Создаёт контроллер с заданным зарядом яда.</summary>
    private AlchemyBrewController CreateController(int charges = 3, Guid? userId = null) => new(
        _characters.Object, _herbs.Object, new PotionEffectResolver(),
        new AlchemyBrewingService(_dice.Object),
        Options.Create(new AlchemyOptions { PoisonCharges = charges }))
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, (userId ?? _ownerId).ToString()), new Claim(ClaimTypes.Role, UserRoles.Player)], "test"))
            }
        }
    };

    /// <summary>Создаёт запрос варки.</summary>
    private BrewPotionRequest Request(Herb baseHerb, AlchemyRollModeEnum mode = AlchemyRollModeEnum.Normal) =>
        new() { CharacterId = _character.Id, BaseHerbId = baseHerb.Id, RollMode = mode };

    /// <summary>Успешная варка списывает траву и добавляет зелье, одинаковые зелья складываются.</summary>
    [Fact]
    public async Task Brew_Success_ConsumesHerbAndStacksPotion()
    {
        _dice.Setup(d => d.Roll(It.IsAny<DiceRoll>())).Returns(15);
        var controller = CreateController();

        await controller.Brew(Request(_base));
        var ok = Assert.IsType<OkObjectResult>(await controller.Brew(Request(_base)));

        var result = Assert.IsType<BrewResult>(ok.Value);
        Assert.True(result.Roll.Success);
        Assert.DoesNotContain(_base.Id, _character.Bag.Herbs.Keys);
        var item = Assert.Single(_character.Bag.Potions.Values);
        Assert.Equal(2, item.Quantity);
        _characters.Verify(r => r.UpdateAsync(_character), Times.Exactly(2));
    }

    /// <summary>При провале ингредиенты списываются, зелье не создаётся.</summary>
    [Fact]
    public async Task Brew_Failure_ConsumesHerbWithoutPotion()
    {
        _dice.Setup(d => d.Roll(It.IsAny<DiceRoll>())).Returns(1);

        var ok = Assert.IsType<OkObjectResult>(await CreateController().Brew(Request(_base)));

        Assert.False(Assert.IsType<BrewResult>(ok.Value).Roll.Success);
        Assert.Null(((BrewResult)ok.Value!).Potion);
        Assert.Empty(_character.Bag.Potions);
        Assert.Equal(1, _character.Bag.Herbs[_base.Id].Quantity);
    }

    /// <summary>Яд получает заряды из конфигурации и попадает в раздел ядов.</summary>
    [Fact]
    public async Task Brew_Poison_UsesConfiguredCharges()
    {
        _dice.Setup(d => d.Roll(It.IsAny<DiceRoll>())).Returns(20);

        await CreateController(charges: 5).Brew(Request(_poisonBase));

        var poison = Assert.Single(_character.Bag.Poisons.Values).Potion!;
        Assert.Equal(5, poison.Charges);
        Assert.Empty(_character.Bag.Potions);
    }

    /// <summary>Недостаток ингредиента отклоняется без изменений сумки.</summary>
    [Fact]
    public async Task Brew_MissingIngredient_ReturnsBadRequest()
    {
        var request = Request(_base);
        request.ModifierHerbIds = [];
        _character.Bag.Herbs.Remove(_base.Id);

        var result = await CreateController().Brew(request);

        Assert.IsType<BadRequestObjectResult>(result);
        _characters.Verify(r => r.UpdateAsync(It.IsAny<PlayerCharacter>()), Times.Never);
    }

    /// <summary>Недопустимый состав отклоняется сервером.</summary>
    [Fact]
    public async Task Brew_InvalidComposition_ReturnsBadRequest()
    {
        var request = Request(_base);
        request.ModifierHerbIds = [_poisonBase.Id];

        var result = await CreateController().Brew(request);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    /// <summary>Чужой персонаж недоступен.</summary>
    [Fact]
    public async Task Brew_ForeignCharacter_ReturnsNotFound()
    {
        var result = await CreateController(userId: Guid.NewGuid()).Brew(Request(_base));

        Assert.IsType<NotFoundObjectResult>(result);
    }
}
