using PotionCraft.Contracts.Enums;

namespace PotionCraft.Server.Controllers;

/// <summary>
/// Запрос на варку зелья или яда персонажем.
/// </summary>
public class BrewPotionRequest
{
    /// <summary>Идентификатор варящего персонажа.</summary>
    public Guid CharacterId { get; set; }

    /// <summary>Идентификатор травы-основы.</summary>
    public Guid BaseHerbId { get; set; }

    /// <summary>Идентификаторы модификаторов в порядке добавления.</summary>
    public List<Guid> ModifierHerbIds { get; set; } = [];

    /// <summary>Режим броска: обычный, преимущество или помеха.</summary>
    public AlchemyRollModeEnum RollMode { get; set; }
}
