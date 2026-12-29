using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PotionCraft.Contracts.Enums;
using PotionCraft.Contracts.Models;
using PotionCraft.Repository.Abstraction;
using PotionCraft.Server.Extensions;

namespace PotionCraft.Server.Controllers;

/// <summary>Изменение количества предмета или создание зелья либо яда по названию.</summary>
public sealed record UpdateBagItemRequest(string? Category, Guid? ItemId, string? Name, int Quantity, bool IsAdd);

/// <summary>Управление содержимым рюкзака доступного персонажа.</summary>
[ApiController]
[Route("api/characters/{id:guid}/bag")]
public sealed class CharacterBagController : ControllerBase
{
    /// <summary>Репозиторий персонажей.</summary>
    private readonly IPlayerCharacterRepository _characters;
    /// <summary>Справочник трав.</summary>
    private readonly IHerbRepository _herbs;

    /// <summary>Создаёт контроллер рюкзака.</summary>
    public CharacterBagController(IPlayerCharacterRepository characters, IHerbRepository herbs)
    {
        _characters = characters;
        _herbs = herbs;
    }

    /// <summary>Добавляет или удаляет указанное количество предметов.</summary>
    [HttpPost("items")]
    [ProducesResponseType(typeof(CharacterBag), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateItem(Guid id, [FromBody] UpdateBagItemRequest request, CancellationToken cancellationToken)
    {
        var character = await _characters.GetByIdAsync(id);
        if (character == null || !await User.CanAccessCharacterAsync(character, _characters))
            return NotFound(new { message = "Персонаж не найден." });
        if (request.Quantity <= 0 || request.Category is not ("herb" or "potion" or "poison"))
            return BadRequest(new { message = "Укажите категорию и положительное количество." });

        var bag = character.Bag;
        if (request.Category == "herb")
        {
            if (!request.ItemId.HasValue)
                return BadRequest(new { message = "Выберите траву." });
            var herbId = request.ItemId.Value;
            bag.Herbs.TryGetValue(herbId, out var item);
            if (request.IsAdd)
            {
                var herb = await _herbs.GetByIdAsync(herbId);
                if (herb == null)
                    return BadRequest(new { message = "Трава не найдена в справочнике." });
                if ((long)(item?.Quantity ?? 0) + request.Quantity > int.MaxValue)
                    return BadRequest(new { message = "Слишком большое количество." });
                bag.Herbs[herbId] = new GatheringResult { Herb = herb, Quantity = (item?.Quantity ?? 0) + request.Quantity };
            }
            else
            {
                if (item == null || item.Quantity < request.Quantity)
                    return BadRequest(new { message = "Недостаточно трав в рюкзаке." });
                if (item.Quantity == request.Quantity) bag.Herbs.Remove(herbId);
                else bag.Herbs[herbId] = new GatheringResult { Herb = item.Herb, Quantity = item.Quantity - request.Quantity };
            }
        }
        else
        {
            var items = request.Category == "potion" ? bag.Potions : bag.Poisons;
            if (request.ItemId.HasValue)
            {
                if (!items.TryGetValue(request.ItemId.Value, out var item) || item.Potion == null)
                    return BadRequest(new { message = "Предмет не найден в рюкзаке." });
                var quantity = (long)item.Quantity + (request.IsAdd ? (long)request.Quantity : -(long)request.Quantity);
                if (quantity < 0 || quantity > int.MaxValue)
                    return BadRequest(new { message = "Недопустимое количество или недостаточно предметов." });
                if (quantity == 0) items.Remove(request.ItemId.Value);
                else items[request.ItemId.Value] = new PotionBagItem { Potion = item.Potion, Quantity = (int)quantity };
            }
            else
            {
                var name = request.Name?.Trim();
                if (!request.IsAdd || string.IsNullOrWhiteSpace(name) || name.Length > 100)
                    return BadRequest(new { message = "Укажите название предмета длиной от 1 до 100 символов." });
                if (items.Values.Any(item => string.Equals(item.Potion?.Name, name, StringComparison.OrdinalIgnoreCase)))
                    return BadRequest(new { message = "Такой предмет уже есть в рюкзаке. Выберите его в поиске." });
                var type = request.Category == "potion" ? PotionTypeEnum.Potion : PotionTypeEnum.Poison;
                var potion = new Potion { Name = name, Type = type, Recipe = new AlchemyRecipe { Name = name, PotionType = type } };
                items.Add(potion.Id, new PotionBagItem { Potion = potion, Quantity = request.Quantity });
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await _characters.UpdateAsync(character);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { message = "Персонаж был изменён. Обновите страницу и повторите попытку." });
        }
        return Ok(bag);
    }
}
