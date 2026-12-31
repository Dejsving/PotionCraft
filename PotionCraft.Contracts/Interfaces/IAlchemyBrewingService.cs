using PotionCraft.Contracts.Enums;
using PotionCraft.Contracts.Models;

namespace PotionCraft.Contracts.Interfaces;

/// <summary>
/// Проверка состава, расчёт сложности и бросок при варке зелий и ядов.
/// </summary>
public interface IAlchemyBrewingService
{
    /// <summary>
    /// Определяет тип получаемого зелья и проверяет допустимость состава.
    /// </summary>
    /// <param name="baseHerb">Основа.</param>
    /// <param name="modifiers">Модификаторы в порядке добавления.</param>
    /// <param name="error">Описание ошибки состава.</param>
    /// <param name="type">Тип получаемого зелья.</param>
    /// <returns>true, если состав допустим.</returns>
    bool TryValidateComposition(Herb baseHerb, IReadOnlyList<Herb> modifiers, out PotionTypeEnum type, out string? error);

    /// <summary>
    /// Считает сложность варки: базовая сложность плюс сложность каждого ингредиента.
    /// </summary>
    int CalculateDifficulty(Herb baseHerb, IReadOnlyList<Herb> modifiers);

    /// <summary>
    /// Делает бросок варки инструментом, соответствующим типу зелья.
    /// </summary>
    BrewRollResult Roll(PlayerCharacter character, PotionTypeEnum type, int difficultyClass, AlchemyRollModeEnum rollMode);

    /// <summary>
    /// Создаёт зелье или яд по составу и рассчитанному эффекту.
    /// </summary>
    /// <param name="poisonCharges">Количество зарядов яда.</param>
    Potion CreatePotion(Herb baseHerb, IReadOnlyList<Herb> modifiers, PotionTypeEnum type, PotionEffectResult effect, int difficultyClass, int poisonCharges);
}
