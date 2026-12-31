using Moq;
using PotionCraft.Contracts;
using PotionCraft.Contracts.DiceRolls;
using PotionCraft.Contracts.Enums;
using PotionCraft.Contracts.Interfaces;
using PotionCraft.Contracts.Models;
using PotionCraft.Contracts.Services;

namespace PotionCraft.Tests.Services;

/// <summary>
/// Тесты правил варки: состав, сложность, инструмент и броски.
/// </summary>
public class AlchemyBrewingServiceTests
{
    /// <summary>Подменяемый генератор бросков.</summary>
    private readonly Mock<IDiceRoller> _dice = new();

    /// <summary>Создаёт сервис с подменённым генератором.</summary>
    private AlchemyBrewingService CreateService() => new(_dice.Object);

    /// <summary>Создаёт траву указанного типа.</summary>
    private static Herb Herb(HerbTypeEnum type, string name = "Трава", int difficulty = 0) =>
        new() { Name = name, HerbType = type, Difficulty = difficulty };

    /// <summary>Настраивает последовательность значений d20.</summary>
    private void SetupRolls(params int[] values)
    {
        var queue = new Queue<int>(values);
        _dice.Setup(d => d.Roll(It.IsAny<DiceRoll>())).Returns(() => queue.Dequeue());
    }

    /// <summary>Лечебный состав допустим только с лечебными модификаторами.</summary>
    [Fact]
    public void Validate_HealingWithPoisonModifier_Fails()
    {
        var ok = CreateService().TryValidateComposition(
            Herb(HerbTypeEnum.HealingBase), [Herb(HerbTypeEnum.PoisonModifier)], out _, out var error);

        Assert.False(ok);
        Assert.NotNull(error);
    }

    /// <summary>Не более трёх модификаторов.</summary>
    [Fact]
    public void Validate_FourModifiers_Fails()
    {
        var mods = Enumerable.Range(0, 4).Select(_ => Herb(HerbTypeEnum.PoisonModifier)).ToList();

        Assert.False(CreateService().TryValidateComposition(Herb(HerbTypeEnum.PoisonBase), mods, out _, out _));
    }

    /// <summary>Яд определяется как тип Poison.</summary>
    [Fact]
    public void Validate_PoisonBase_ReturnsPoisonType()
    {
        Assert.True(CreateService().TryValidateComposition(Herb(HerbTypeEnum.PoisonBase), [], out var type, out _));
        Assert.Equal(PotionTypeEnum.Poison, type);
    }

    /// <summary>Магическое зелье: вода и ровно один магический ингредиент.</summary>
    [Fact]
    public void Validate_Magic_RequiresWaterAndExactlyOneIngredient()
    {
        var service = CreateService();
        var water = Herb(HerbTypeEnum.Magic, AlchemyBrewingService.ElementalWaterName);
        var magic = Herb(HerbTypeEnum.Magic, "Гибискус");

        Assert.True(service.TryValidateComposition(water, [magic], out var type, out _));
        Assert.Equal(PotionTypeEnum.Magic, type);
        Assert.False(service.TryValidateComposition(magic, [water], out _, out _));
        Assert.False(service.TryValidateComposition(water, [], out _, out _));
        Assert.False(service.TryValidateComposition(water, [magic, Herb(HerbTypeEnum.Magic, "Другой")], out _, out _));
        Assert.False(service.TryValidateComposition(water, [Herb(HerbTypeEnum.HealingModifier)], out _, out _));
    }

    /// <summary>Сложность — 10 плюс сложность всех ингредиентов.</summary>
    [Fact]
    public void CalculateDifficulty_SumsIngredients()
    {
        var dc = CreateService().CalculateDifficulty(
            Herb(HerbTypeEnum.HealingBase, difficulty: 2), [Herb(HerbTypeEnum.HealingModifier, difficulty: 3)]);

        Assert.Equal(15, dc);
    }

    /// <summary>Преимущество берёт больший бросок, помеха — меньший.</summary>
    [Theory]
    [InlineData(AlchemyRollModeEnum.Advantage, 17)]
    [InlineData(AlchemyRollModeEnum.Disadvantage, 4)]
    public void Roll_AdvantageAndDisadvantage_PickCorrectDie(AlchemyRollModeEnum mode, int expected)
    {
        SetupRolls(4, 17);

        var result = CreateService().Roll(new PlayerCharacter(), PotionTypeEnum.Potion, 10, mode);

        Assert.Equal(2, result.Rolls.Count);
        Assert.Equal(expected, result.ChosenRoll);
    }

    /// <summary>Зелья используют набор алхимика, яды — набор отравителя.</summary>
    [Fact]
    public void Roll_UsesToolMatchingPotionType()
    {
        var character = new PlayerCharacter
        {
            Intelligence = 14, Wisdom = 10, ProficiencyBonus = 2,
            AlchemistTool = new Tool { Proficiency = true },
            PoisonerTool = new Tool { Modifier = 1 }
        };
        SetupRolls(10, 10);
        var service = CreateService();

        var potion = service.Roll(character, PotionTypeEnum.Magic, 10, AlchemyRollModeEnum.Normal);
        var poison = service.Roll(character, PotionTypeEnum.Poison, 10, AlchemyRollModeEnum.Normal);

        Assert.Equal(4, potion.ToolModifier);
        Assert.True(potion.HasProficiency);
        Assert.Equal(1, poison.ToolModifier);
        Assert.False(poison.HasProficiency);
    }

    /// <summary>Итог равный СЛ — успех, меньше — провал.</summary>
    [Fact]
    public void Roll_TotalCompareWithDifficulty()
    {
        SetupRolls(10, 9);
        var service = CreateService();
        var character = new PlayerCharacter { Intelligence = 10 };

        Assert.True(service.Roll(character, PotionTypeEnum.Potion, 10, AlchemyRollModeEnum.Normal).Success);
        Assert.False(service.Roll(character, PotionTypeEnum.Potion, 10, AlchemyRollModeEnum.Normal).Success);
    }

    /// <summary>Яд получает заряды, зелье — нет.</summary>
    [Fact]
    public void CreatePotion_PoisonGetsCharges()
    {
        var service = CreateService();
        var effect = new PotionEffectResult { GeneratedDescription = "эффект", FormulaText = "2к4." };

        var poison = service.CreatePotion(Herb(HerbTypeEnum.PoisonBase), [], PotionTypeEnum.Poison, effect, 10, 3);
        var potion = service.CreatePotion(Herb(HerbTypeEnum.HealingBase), [], PotionTypeEnum.Potion, effect, 10, 3);

        Assert.Equal(3, poison.Charges);
        Assert.Equal(0, potion.Charges);
    }
}
