using PotionCraft.Contracts.DiceRolls;
using PotionCraft.Contracts.Enums;
using PotionCraft.Contracts.Interfaces;
using PotionCraft.Contracts.Models;

namespace PotionCraft.Contracts.Services;

/// <summary>
/// Реализация правил варки: состав, сложность, инструмент и бросок.
/// </summary>
public class AlchemyBrewingService : IAlchemyBrewingService
{
    /// <summary>Базовая сложность варки.</summary>
    public const int BaseDifficulty = 10;

    /// <summary>Максимальное количество модификаторов.</summary>
    public const int MaxModifiers = 3;

    /// <summary>Название травы, обязательной как основа магических зелий.</summary>
    public const string ElementalWaterName = "Элементальная вода";

    /// <summary>Генератор бросков.</summary>
    private readonly IDiceRoller _diceRoller;

    /// <summary>Создаёт сервис варки.</summary>
    public AlchemyBrewingService(IDiceRoller diceRoller)
    {
        _diceRoller = diceRoller;
    }

    /// <summary>Проверяет, является ли трава Элементальной водой.</summary>
    public static bool IsElementalWater(Herb herb) =>
        herb.HerbType.HasFlag(HerbTypeEnum.Magic)
        && string.Equals(herb.Name?.Trim(), ElementalWaterName, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public bool TryValidateComposition(Herb baseHerb, IReadOnlyList<Herb> modifiers, out PotionTypeEnum type, out string? error)
    {
        ArgumentNullException.ThrowIfNull(baseHerb);
        modifiers ??= [];
        type = PotionTypeEnum.Potion;
        error = null;

        if (modifiers.Count > MaxModifiers)
        {
            error = $"Допускается не более {MaxModifiers} модификаторов.";
            return false;
        }

        if (baseHerb.HerbType.HasFlag(HerbTypeEnum.HealingBase))
        {
            type = PotionTypeEnum.Potion;
            return AllHaveFlag(modifiers, HerbTypeEnum.HealingModifier, "лечебного зелья", out error);
        }

        if (baseHerb.HerbType.HasFlag(HerbTypeEnum.PoisonBase))
        {
            type = PotionTypeEnum.Poison;
            return AllHaveFlag(modifiers, HerbTypeEnum.PoisonModifier, "яда", out error);
        }

        if (baseHerb.HerbType.HasFlag(HerbTypeEnum.Magic))
        {
            type = PotionTypeEnum.Magic;
            if (!IsElementalWater(baseHerb))
            {
                error = "Основой магического зелья должна быть Элементальная вода.";
                return false;
            }

            if (modifiers.Count != 1 || !modifiers[0].HerbType.HasFlag(HerbTypeEnum.Magic) || IsElementalWater(modifiers[0]))
            {
                error = "Магическое зелье состоит из Элементальной воды и ровно одного магического ингредиента без модификаторов.";
                return false;
            }

            return true;
        }

        error = "Выбранная трава не может быть основой зелья.";
        return false;
    }

    /// <summary>Проверяет, что все модификаторы подходят основе.</summary>
    private static bool AllHaveFlag(IReadOnlyList<Herb> modifiers, HerbTypeEnum flag, string title, out string? error)
    {
        error = modifiers.All(m => m.HerbType.HasFlag(flag))
            ? null
            : $"Модификатор не подходит для {title}.";
        return error is null;
    }

    /// <inheritdoc />
    public int CalculateDifficulty(Herb baseHerb, IReadOnlyList<Herb> modifiers) =>
        BaseDifficulty + baseHerb.Difficulty + (modifiers ?? []).Sum(m => m.Difficulty);

    /// <inheritdoc />
    public BrewRollResult Roll(PlayerCharacter character, PotionTypeEnum type, int difficultyClass, AlchemyRollModeEnum rollMode)
    {
        ArgumentNullException.ThrowIfNull(character);

        // Не владение инструментом не запрещает варку, но бонус мастерства тогда не применяется.
        var tool = type == PotionTypeEnum.Poison ? character.PoisonerTool : character.AlchemistTool;
        var modifier = type == PotionTypeEnum.Poison ? character.PoisonerModify : character.AlchemistModify;

        var rolls = new List<int> { _diceRoller.Roll(DiceRoll.D20) };
        if (rollMode != AlchemyRollModeEnum.Normal)
            rolls.Add(_diceRoller.Roll(DiceRoll.D20));

        var chosen = rollMode switch
        {
            AlchemyRollModeEnum.Advantage => rolls.Max(),
            AlchemyRollModeEnum.Disadvantage => rolls.Min(),
            _ => rolls[0]
        };

        var total = chosen + modifier;
        return new BrewRollResult
        {
            RollMode = rollMode,
            Rolls = rolls,
            ChosenRoll = chosen,
            ToolModifier = modifier,
            HasProficiency = tool.Proficiency || tool.Expertise,
            Total = total,
            DifficultyClass = difficultyClass,
            Success = total >= difficultyClass
        };
    }

    /// <inheritdoc />
    public Potion CreatePotion(Herb baseHerb, IReadOnlyList<Herb> modifiers, PotionTypeEnum type, PotionEffectResult effect, int difficultyClass, int poisonCharges)
    {
        modifiers ??= [];
        var title = type switch
        {
            PotionTypeEnum.Poison => "Яд",
            PotionTypeEnum.Magic => "Магическое зелье",
            _ => "Зелье исцеления"
        };
        var name = $"{title}: {string.Join(" + ", new[] { baseHerb }.Concat(modifiers).Select(h => h.Name))}";
        var description = type == PotionTypeEnum.Magic ? modifiers[0].Effect : effect.GeneratedDescription;

        return new Potion
        {
            Name = name,
            Description = description,
            Type = type,
            FormulaText = type == PotionTypeEnum.Magic ? string.Empty : effect.FormulaText,
            BrewingDC = difficultyClass,
            IngredientIds = new[] { baseHerb }.Concat(modifiers).Select(h => h.Id).ToList(),
            Charges = type == PotionTypeEnum.Poison ? poisonCharges : 0,
            Recipe = new AlchemyRecipe
            {
                Name = name,
                Description = description,
                PotionType = type,
                BrewingDC = difficultyClass
            }
        };
    }
}
