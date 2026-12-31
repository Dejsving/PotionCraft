namespace PotionCraft.Contracts.Enums;

/// <summary>
/// Режим броска проверки варки.
/// </summary>
public enum AlchemyRollModeEnum
{
    /// <summary>Обычный бросок одного d20.</summary>
    Normal = 0,

    /// <summary>Преимущество: два d20, берётся больший.</summary>
    Advantage = 1,

    /// <summary>Помеха: два d20, берётся меньший.</summary>
    Disadvantage = 2
}
