using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PotionCraft.Contracts.Enums;
using PotionCraft.Contracts.Interfaces;
using PotionCraft.Contracts.Models;
using PotionCraft.Repository.Abstraction;
using PotionCraft.Server.Extensions;
using PotionCraft.Server.Services.Alchemy;

namespace PotionCraft.Server.Controllers;

/// <summary>
/// Варка зелий и ядов: списание ингредиентов из сумки, бросок и добавление результата.
/// </summary>
[ApiController]
[Route("api/alchemy/brew")]
public sealed class AlchemyBrewController : ControllerBase
{
    /// <summary>Репозиторий персонажей.</summary>
    private readonly IPlayerCharacterRepository _characters;

    /// <summary>Справочник трав.</summary>
    private readonly IHerbRepository _herbs;

    /// <summary>Расчёт итогового эффекта.</summary>
    private readonly IPotionEffectResolver _resolver;

    /// <summary>Правила варки.</summary>
    private readonly IAlchemyBrewingService _brewing;

    /// <summary>Настройки алхимии.</summary>
    private readonly AlchemyOptions _options;

    /// <summary>Создаёт контроллер варки.</summary>
    public AlchemyBrewController(
        IPlayerCharacterRepository characters,
        IHerbRepository herbs,
        IPotionEffectResolver resolver,
        IAlchemyBrewingService brewing,
        IOptions<AlchemyOptions> options)
    {
        _characters = characters;
        _herbs = herbs;
        _resolver = resolver;
        _brewing = brewing;
        _options = options.Value;
    }

    /// <summary>Варит зелье или яд из трав сумки выбранного персонажа.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(BrewResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Brew([FromBody] BrewPotionRequest request)
    {
        var character = await _characters.GetByIdAsync(request.CharacterId);
        if (character == null || !await User.CanAccessCharacterAsync(character, _characters))
            return NotFound(new { message = "Персонаж не найден." });
        if (!Enum.IsDefined(request.RollMode))
            return BadRequest(new { message = "Неизвестный режим броска." });

        var baseHerb = await _herbs.GetByIdAsync(request.BaseHerbId);
        if (baseHerb is null)
            return NotFound(new { message = $"Трава-основа с id '{request.BaseHerbId}' не найдена." });

        var modifiers = new List<Herb>();
        foreach (var modifierId in request.ModifierHerbIds)
        {
            var modifier = await _herbs.GetByIdAsync(modifierId);
            if (modifier is null)
                return NotFound(new { message = $"Трава-модификатор с id '{modifierId}' не найдена." });
            modifiers.Add(modifier);
        }

        if (!_brewing.TryValidateComposition(baseHerb, modifiers, out var type, out var error))
            return BadRequest(new { message = error });

        var bag = character.Bag;
        foreach (var group in modifiers.Prepend(baseHerb).GroupBy(h => h.Id))
        {
            if (!bag.Herbs.TryGetValue(group.Key, out var item) || item.Quantity < group.Count())
                return BadRequest(new { message = $"Недостаточно ингредиента «{group.First().Name}» в сумке." });
        }

        var difficulty = _brewing.CalculateDifficulty(baseHerb, modifiers);
        var roll = _brewing.Roll(character, type, difficulty, request.RollMode);

        foreach (var group in modifiers.Prepend(baseHerb).GroupBy(h => h.Id))
        {
            var item = bag.Herbs[group.Key];
            var left = item.Quantity - group.Count();
            if (left == 0) bag.Herbs.Remove(group.Key);
            else bag.Herbs[group.Key] = new GatheringResult { Herb = item.Herb, Quantity = left };
        }

        Potion? created = null;
        if (roll.Success)
        {
            var effect = _resolver.Resolve(baseHerb, modifiers);
            created = _brewing.CreatePotion(baseHerb, modifiers, type, effect, difficulty, Math.Max(1, _options.PoisonCharges));
            AddToBag(type == PotionTypeEnum.Poison ? bag.Poisons : bag.Potions, created);
        }

        try
        {
            await _characters.UpdateAsync(character);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { message = "Персонаж был изменён. Обновите страницу и повторите попытку." });
        }

        return Ok(new BrewResult { Roll = roll, Potion = created, Bag = bag });
    }

    /// <summary>Добавляет флакон, объединяя его с идентичным уже лежащим в сумке.</summary>
    private static void AddToBag(Dictionary<Guid, PotionBagItem> items, Potion potion)
    {
        var existing = items.FirstOrDefault(pair =>
            pair.Value.Potion is { } p && p.Type == potion.Type && p.Name == potion.Name
            && p.Description == potion.Description && p.Charges == potion.Charges);
        if (existing.Value is null)
        {
            items[potion.Id] = new PotionBagItem { Potion = potion, Quantity = 1 };
            return;
        }

        items[existing.Key] = new PotionBagItem { Potion = existing.Value.Potion, Quantity = existing.Value.Quantity + 1 };
    }
}
