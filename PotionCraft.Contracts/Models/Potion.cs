using PotionCraft.Contracts.Enums;

namespace PotionCraft.Contracts.Models;

/// <summary>
/// Готовое зелье — результат успешной варки по рецепту.
/// </summary>
public class Potion
{
    /// <summary>
    /// Уникальный идентификатор зелья.
    /// </summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>
    /// Название зелья.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Описание эффекта зелья.
    /// </summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Тип зелья.
    /// </summary>
    public PotionTypeEnum Type { get; set; }

    /// <summary>
    /// Рецепт, по которому было сварено зелье.
    /// </summary>
    public required AlchemyRecipe Recipe { get; set; }

    /// <summary>
    /// Продолжительность действия в раундах (0 = мгновенное).
    /// </summary>
    public int DurationRounds { get; set; }

    /// <summary>
    /// Готовая формула эффекта (кости, мод. Алхимии, тип урона). Пусто для эффектов без формулы.
    /// </summary>
    public string FormulaText { get; set; } = string.Empty;

    /// <summary>
    /// Сложность (СЛ), с которой было сварено зелье.
    /// </summary>
    public int BrewingDC { get; set; }

    /// <summary>
    /// Идентификаторы ингредиентов: сначала основа, затем модификаторы в порядке добавления.
    /// </summary>
    public List<Guid> IngredientIds { get; set; } = new();

    /// <summary>
    /// Оставшееся количество применений одного флакона. Заполняется только для ядов.
    /// </summary>
    public int Charges { get; set; }
}
