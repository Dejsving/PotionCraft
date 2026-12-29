using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PotionCraft.Contracts;
using PotionCraft.Contracts.Identity;
using PotionCraft.Contracts.Models;
using PotionCraft.Repository.Abstraction;
using PotionCraft.Server.Extensions;
using System.Text.Json.Serialization;

namespace PotionCraft.Server.Controllers
{
    public record CreateCharacterRequest(
        string Name,
        int Intelligence,
        int Wisdom,
        int ProficiencyBonus,
        int HerbalismProficiencyLevel,
        int HerbalismToolModifier,
        int AlchemistProficiencyLevel,
        int AlchemistToolModifier,
        int PoisonerProficiencyLevel,
        int PoisonerToolModifier
    );

    /// <summary>Допустимые для изменения параметры персонажа без системных полей и содержимого сумки.</summary>
    /// <param name="Name">Имя персонажа длиной до 100 символов.</param>
    /// <param name="Intelligence">Интеллект от 0 до 100.</param>
    /// <param name="Wisdom">Мудрость от 0 до 100.</param>
    /// <param name="ProficiencyBonus">Бонус мастерства от 2 до 6.</param>
    /// <param name="HerbalismProficiencyLevel">Уровень владения набором травника от 0 до 2.</param>
    /// <param name="HerbalismToolModifier">Модификатор набора травника от −3 до 3.</param>
    /// <param name="AlchemistProficiencyLevel">Уровень владения инструментами алхимика от 0 до 2.</param>
    /// <param name="AlchemistToolModifier">Модификатор инструментов алхимика от −3 до 3.</param>
    /// <param name="PoisonerProficiencyLevel">Уровень владения инструментами отравителя от 0 до 2.</param>
    /// <param name="PoisonerToolModifier">Модификатор инструментов отравителя от −3 до 3.</param>
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record UpdateCharacterRequest(
        string? Name,
        int? Intelligence,
        int? Wisdom,
        int? ProficiencyBonus,
        int? HerbalismProficiencyLevel,
        int? HerbalismToolModifier,
        int? AlchemistProficiencyLevel,
        int? AlchemistToolModifier,
        int? PoisonerProficiencyLevel,
        int? PoisonerToolModifier);

    [ApiController]
    [Route("api/characters")]
    public class CharactersController : ControllerBase
    {
        private readonly IPlayerCharacterRepository _characterRepository;

        public CharactersController(IPlayerCharacterRepository characterRepository)
        {
            _characterRepository = characterRepository;
        }

        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            List<PlayerCharacter> characters;
            if (User.IsInRole(UserRoles.Admin))
            {
                characters = await _characterRepository.GetAllAsync();
            }
            else if (User.IsInRole(UserRoles.Player) && User.GetUserId() is Guid ownerId)
            {
                characters = await _characterRepository.GetByOwnerIdAsync(ownerId);
            }
            else if (User.IsInRole(UserRoles.Master) && User.GetUserId() is Guid masterId)
            {
                characters = await _characterRepository.GetByMasterIdAsync(masterId);
            }
            else
            {
                characters = [];
            }

            return Ok(characters);
        }

        /// <summary>
        /// Создаёт персонажа, автоматически назначая его владельцем текущего пользователя.
        /// </summary>
        /// <param name="request">Характеристики и владения инструментами нового персонажа.</param>
        [HttpPost]
        [Authorize(Roles = UserRoles.Player + "," + UserRoles.Master + "," + UserRoles.Admin)]
        public async Task<IActionResult> Create([FromBody] CreateCharacterRequest request)
        {
            var ownerId = User.GetUserId();
            if (ownerId == null)
                return Unauthorized(new { message = "Необходимо войти в систему." });

            if (string.IsNullOrWhiteSpace(request.Name))
                return BadRequest(new { message = "Необходимо ввести имя персонажа." });

            var character = new PlayerCharacter
            {
                Id = Guid.NewGuid(),
                OwnerId = ownerId.Value,
                Name = request.Name,
                Intelligence = request.Intelligence,
                Wisdom = request.Wisdom,
                ProficiencyBonus = request.ProficiencyBonus,
                HerbalismTool = new Tool
                {
                    Proficiency = request.HerbalismProficiencyLevel >= 1,
                    Expertise = request.HerbalismProficiencyLevel == 2,
                    Modifier = request.HerbalismToolModifier
                },
                AlchemistTool = new Tool
                {
                    Proficiency = request.AlchemistProficiencyLevel >= 1,
                    Expertise = request.AlchemistProficiencyLevel == 2,
                    Modifier = request.AlchemistToolModifier
                },
                PoisonerTool = new Tool
                {
                    Proficiency = request.PoisonerProficiencyLevel >= 1,
                    Expertise = request.PoisonerProficiencyLevel == 2,
                    Modifier = request.PoisonerToolModifier
                }
            };

            try
            {
                await _characterRepository.AddAsync(character);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }

            return Ok(character);
        }

        /// <summary>Изменяет разрешённые параметры доступного пользователю персонажа.</summary>
        /// <param name="id">Идентификатор персонажа.</param>
        /// <param name="request">Новые параметры персонажа.</param>
        [HttpPut("{id:guid}")]
        public async Task<IActionResult> Update(Guid id, [FromBody] UpdateCharacterRequest request)
        {
            var character = await _characterRepository.GetByIdAsync(id);
            if (character == null || !await User.CanAccessCharacterAsync(character, _characterRepository))
                return NotFound(new { message = "Персонаж не найден." });

            var error = ValidateUpdate(request);
            if (error != null)
                return BadRequest(new { message = error });

            character.Name = request.Name!.Trim();
            character.Intelligence = request.Intelligence!.Value;
            character.Wisdom = request.Wisdom!.Value;
            character.ProficiencyBonus = request.ProficiencyBonus!.Value;
            UpdateTool(character.HerbalismTool, request.HerbalismProficiencyLevel!.Value, request.HerbalismToolModifier!.Value);
            UpdateTool(character.AlchemistTool, request.AlchemistProficiencyLevel!.Value, request.AlchemistToolModifier!.Value);
            UpdateTool(character.PoisonerTool, request.PoisonerProficiencyLevel!.Value, request.PoisonerToolModifier!.Value);

            try
            {
                await _characterRepository.UpdateAsync(character);
            }
            catch (DuplicateCharacterNameException)
            {
                return Conflict(new { message = "Персонаж с таким именем уже существует." });
            }
            catch (DbUpdateConcurrencyException)
            {
                return Conflict(new { message = "Персонаж был изменён. Обновите страницу и повторите попытку." });
            }

            return Ok(character);
        }

        /// <summary>Проверяет параметры редактирования согласно ограничениям формы создания.</summary>
        /// <param name="request">Параметры персонажа.</param>
        /// <returns>Сообщение об ошибке или <see langword="null"/> при корректных параметрах.</returns>
        private static string? ValidateUpdate(UpdateCharacterRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 100)
                return "Имя персонажа должно содержать от 1 до 100 символов.";
            if (request.Intelligence is not (>= 0 and <= 100) || request.Wisdom is not (>= 0 and <= 100))
                return "Интеллект и мудрость должны быть от 0 до 100.";
            if (request.ProficiencyBonus is not (>= 2 and <= 6))
                return "Бонус мастерства должен быть от 2 до 6.";
            if (request.HerbalismProficiencyLevel is not (>= 0 and <= 2)
                || request.AlchemistProficiencyLevel is not (>= 0 and <= 2)
                || request.PoisonerProficiencyLevel is not (>= 0 and <= 2))
                return "Уровень владения инструментом должен быть от 0 до 2.";
            if (request.HerbalismToolModifier is not (>= -3 and <= 3)
                || request.AlchemistToolModifier is not (>= -3 and <= 3)
                || request.PoisonerToolModifier is not (>= -3 and <= 3))
                return "Модификатор инструмента должен быть от -3 до 3.";
            return null;
        }

        /// <summary>Применяет уровень владения и модификатор к существующему инструменту.</summary>
        /// <param name="tool">Инструмент персонажа.</param>
        /// <param name="level">Уровень от отсутствия владения до мастерства.</param>
        /// <param name="modifier">Дополнительный модификатор.</param>
        private static void UpdateTool(Tool tool, int level, int modifier)
        {
            tool.Proficiency = level >= 1;
            tool.Expertise = level == 2;
            tool.Modifier = modifier;
        }

        /// <summary>
        /// Выбирает персонажа для текущего пользователя.
        /// </summary>
        /// <param name="id">Идентификатор персонажа.</param>
        [HttpPost("{id:guid}/select")]
        public async Task<IActionResult> Select(Guid id)
        {
            var playerId = User.GetUserId();
            if (playerId == null)
                return Unauthorized(new { message = "Необходимо войти в систему." });

            var existingCharacter = await _characterRepository.GetByIdAsync(id);
            if (existingCharacter == null || !await User.CanAccessCharacterAsync(existingCharacter, _characterRepository))
                return NotFound(new { message = "Персонаж не найден." });

            var success = await _characterRepository.SelectCharacterAsync(
                id, playerId.Value, User.IsInRole(UserRoles.Admin),
                User.IsInRole(UserRoles.Master) && !User.IsInRole(UserRoles.Player));
            if (!success)
                return Conflict(new { message = "Персонаж уже занят" });

            var character = await _characterRepository.GetByIdAsync(id);
            if (character == null || !await User.CanAccessCharacterAsync(character, _characterRepository))
                return NotFound(new { message = "Персонаж не найден." });

            return Ok(character);
        }

        /// <summary>
        /// Освобождает персонажа, если он выбран текущим пользователем.
        /// </summary>
        /// <param name="id">Идентификатор персонажа.</param>
        [HttpPost("{id:guid}/deselect")]
        public async Task<IActionResult> Deselect(Guid id)
        {
            var playerId = User.GetUserId();
            if (playerId == null)
                return Unauthorized(new { message = "Необходимо войти в систему." });

            var character = await _characterRepository.GetByIdAsync(id);
            if (character == null || !await User.CanAccessCharacterAsync(character, _characterRepository))
                return NotFound(new { message = "Персонаж не найден." });

            await _characterRepository.DeselectCharacterAsync(id, playerId.Value);
            return Ok();
        }

        [HttpGet("{id:guid}/bag")]
        public async Task<IActionResult> GetBag(Guid id)
        {
            var character = await _characterRepository.GetByIdAsync(id);
            if (character == null || !await User.CanAccessCharacterAsync(character, _characterRepository))
                return NotFound(new { message = "Персонаж не найден" });

            return Ok(character.Bag);
        }

        public class CoinsUpdateRequest
        {
            public int Gold { get; set; }
            public int Silver { get; set; }
            public int Copper { get; set; }
            public bool IsAdd { get; set; }
        }

        [HttpPost("{id:guid}/bag/coins")]
        public async Task<IActionResult> UpdateCoins(Guid id, [FromBody] CoinsUpdateRequest request)
        {
            var character = await _characterRepository.GetByIdAsync(id);
            if (character == null || !await User.CanAccessCharacterAsync(character, _characterRepository))
                return NotFound(new { message = "Персонаж не найден" });

            if (request.Gold < 0 || request.Silver < 0 || request.Copper < 0)
                return BadRequest(new { message = "Количество монет не может быть отрицательным." });

            long totalCopperChange = (long)request.Gold * 100 + (long)request.Silver * 10 + request.Copper;
            long result = request.IsAdd ? character.Bag.Coins + totalCopperChange : character.Bag.Coins - totalCopperChange;
            if (totalCopperChange == 0 || result < 0 || result > int.MaxValue)
                return BadRequest(new { message = "Недопустимое количество монет или недостаточно средств." });

            character.Bag.Coins = (int)result;

            try
            {
                await _characterRepository.UpdateAsync(character);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Conflict(new { message = "Персонаж был изменён. Обновите страницу и повторите попытку." });
            }
            return Ok(character.Bag);
        }
    }
}
