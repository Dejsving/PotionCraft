using PotionCraft.Contracts.Enums;

namespace PotionCraft.Contracts.Models;

/// <summary>
/// Результат проверки варки: броски, модификатор, сложность и исход.
/// </summary>
public class BrewRollResult
{
    /// <summary>Режим броска.</summary>
    public AlchemyRollModeEnum RollMode { get; set; }

    /// <summary>Значения выпавших d20 (один или два).</summary>
    public List<int> Rolls { get; set; } = new();

    /// <summary>Учтённое значение d20.</summary>
    public int ChosenRoll { get; set; }

    /// <summary>Модификатор инструмента (набор алхимика или отравителя).</summary>
    public int ToolModifier { get; set; }

    /// <summary>Владеет ли персонаж использованным инструментом.</summary>
    public bool HasProficiency { get; set; }

    /// <summary>Итог проверки: d20 + модификатор.</summary>
    public int Total { get; set; }

    /// <summary>Сложность проверки.</summary>
    public int DifficultyClass { get; set; }

    /// <summary>Успешна ли варка.</summary>
    public bool Success { get; set; }
}

/// <summary>
/// Результат попытки варки, возвращаемый клиенту.
/// </summary>
public class BrewResult
{
    /// <summary>Проверка варки.</summary>
    public BrewRollResult Roll { get; set; } = new();

    /// <summary>Созданное зелье или яд. Null при провале.</summary>
    public Potion? Potion { get; set; }

    /// <summary>Сумка персонажа после списания ингредиентов и добавления результата.</summary>
    public CharacterBag Bag { get; set; } = new();
}
