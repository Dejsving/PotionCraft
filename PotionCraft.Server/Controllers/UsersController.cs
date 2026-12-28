using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PotionCraft.Contracts.Identity;
using PotionCraft.Repository;
using PotionCraft.Repository.Abstraction;
using PotionCraft.Server.Extensions;
using PotionCraft.Server.Services.Identity;

namespace PotionCraft.Server.Controllers
{
    /// <summary>
    /// Краткие данные пользователя для API (включая текущего пользователя).
    /// </summary>
    /// <param name="Id">Идентификатор пользователя.</param>
    /// <param name="UserName">Имя пользователя.</param>
    /// <param name="Email">Адрес электронной почты.</param>
    /// <param name="Roles">Роли пользователя.</param>
    public record UserSummary(Guid Id, string UserName, string Email, IReadOnlyList<string> Roles)
    {
        /// <summary>
        /// Создаёт краткое описание пользователя.
        /// </summary>
        /// <param name="user">Пользователь.</param>
        /// <param name="roles">Роли пользователя.</param>
        /// <returns>Краткое описание пользователя.</returns>
        public static UserSummary FromUser(ApplicationUser user, IEnumerable<string> roles)
            => new(user.Id, user.UserName ?? string.Empty, user.Email ?? string.Empty, roles.ToList());
    }

    /// <summary>
    /// Запрос на смену роли пользователя.
    /// </summary>
    /// <param name="Role">Новая роль (Admin, Master или Player).</param>
    public record SetUserRoleRequest(string Role);

    /// <summary>
    /// Краткие данные игрока и назначенного ему Мастера.
    /// </summary>
    /// <param name="Id">Идентификатор игрока.</param>
    /// <param name="UserName">Имя игрока.</param>
    /// <param name="MasterId">Идентификатор назначенного Мастера.</param>
    /// <param name="MasterUserName">Имя назначенного Мастера.</param>
    public record PlayerMasterAssignmentSummary(Guid Id, string UserName, Guid? MasterId, string? MasterUserName);

    /// <summary>
    /// Допустимая для назначения учетная запись Мастера.
    /// </summary>
    /// <param name="Id">Идентификатор Мастера.</param>
    /// <param name="UserName">Имя Мастера.</param>
    public record MasterOption(Guid Id, string UserName);

    /// <summary>
    /// Список игроков и доступных для назначения Мастеров.
    /// </summary>
    /// <param name="Players">Игроки и их текущие назначения.</param>
    /// <param name="Masters">Учетные записи с ролью Мастера.</param>
    public record PlayerMasterAssignmentsResponse(
        IReadOnlyList<PlayerMasterAssignmentSummary> Players,
        IReadOnlyList<MasterOption> Masters);

    /// <summary>
    /// Запрос на назначение или снятие назначения Мастера у игрока.
    /// </summary>
    /// <param name="MasterId">Идентификатор Мастера или <see langword="null"/> для снятия назначения.</param>
    public record SetPlayerMasterRequest(Guid? MasterId);

    /// <summary>
    /// Управление пользователями (только для администраторов).
    /// </summary>
    [ApiController]
    [Route("api/users")]
    [Authorize(Roles = UserRoles.Admin)]
    public class UsersController : ControllerBase
    {
        /// <summary>Менеджер пользователей.</summary>
        private readonly UserManager<ApplicationUser> _userManager;

        /// <summary>Репозиторий для проверки постоянных владельцев персонажей.</summary>
        private readonly IPlayerCharacterRepository _characterRepository;

        /// <summary>Контекст базы данных для связи игроков с Мастерами.</summary>
        private readonly PotionCraftDbContext _dbContext;

        /// <summary>
        /// Создаёт контроллер пользователей.
        /// </summary>
        /// <param name="userManager">Менеджер пользователей.</param>
        /// <param name="characterRepository">Репозиторий персонажей.</param>
        /// <param name="dbContext">Контекст базы данных.</param>
        public UsersController(
            UserManager<ApplicationUser> userManager,
            IPlayerCharacterRepository characterRepository,
            PotionCraftDbContext dbContext)
        {
            _userManager = userManager;
            _characterRepository = characterRepository;
            _dbContext = dbContext;
        }

        /// <summary>
        /// Возвращает всех пользователей, отсортированных по имени.
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            var users = await _userManager.Users
                .Where(user => user.Id != SystemAuditActor.Id)
                .OrderBy(u => u.UserName)
                .ToListAsync();

            var result = new List<UserSummary>(users.Count);
            foreach (var user in users)
            {
                var roles = await _userManager.GetRolesAsync(user);
                result.Add(UserSummary.FromUser(user, roles));
            }

            return Ok(result);
        }

        /// <summary>
        /// Возвращает список игроков и допустимых для назначения Мастеров.
        /// </summary>
        [HttpGet("assignments")]
        public async Task<IActionResult> GetAssignments()
        {
            var users = await _userManager.Users
                .OrderBy(user => user.UserName)
                .ToListAsync();
            var rolesByUserId = new Dictionary<Guid, IList<string>>();
            foreach (var user in users)
                rolesByUserId[user.Id] = await _userManager.GetRolesAsync(user);

            var masters = users
                .Where(user => HasExclusiveRole(rolesByUserId[user.Id], UserRoles.Master))
                .ToList();
            var masterIds = masters.Select(master => master.Id).ToHashSet();
            var masterNames = masters.ToDictionary(master => master.Id, master => master.UserName ?? string.Empty);
            var players = users
                .Where(user => HasExclusiveRole(rolesByUserId[user.Id], UserRoles.Player))
                .Select(player => new PlayerMasterAssignmentSummary(
                    player.Id,
                    player.UserName ?? string.Empty,
                    player.MasterId.HasValue && masterIds.Contains(player.MasterId.Value) ? player.MasterId : null,
                    player.MasterId.HasValue && masterNames.TryGetValue(player.MasterId.Value, out var masterName)
                        ? masterName
                        : null))
                .ToList();

            return Ok(new PlayerMasterAssignmentsResponse(
                players,
                masters.Select(master => new MasterOption(master.Id, master.UserName ?? string.Empty)).ToList()));
        }

        /// <summary>
        /// Назначает игроку Мастера, меняет его или снимает назначение.
        /// </summary>
        /// <param name="playerId">Идентификатор игрока.</param>
        /// <param name="request">Новое назначение или <see langword="null"/> для его снятия.</param>
        [HttpPut("{playerId:guid}/master")]
        public async Task<IActionResult> SetPlayerMaster(Guid playerId, [FromBody] SetPlayerMasterRequest request)
        {
            var player = await _userManager.FindByIdAsync(playerId.ToString());
            if (player == null)
                return NotFound(new { message = "Игрок не найден." });

            var playerRoles = await _userManager.GetRolesAsync(player);
            if (!HasExclusiveRole(playerRoles, UserRoles.Player))
                return BadRequest(new { message = "Назначение доступно только учетной записи с ролью игрока." });

            if (!request.MasterId.HasValue)
            {
                if (player.MasterId is Guid previousMasterId)
                    await ClearMasterSelectionsAsync(previousMasterId, player.Id);
                player.MasterId = null;
                await _dbContext.SaveChangesAsync();
                return NoContent();
            }

            var master = await _userManager.FindByIdAsync(request.MasterId.Value.ToString());
            if (master == null)
                return NotFound(new { message = "Мастер не найден." });

            var masterRoles = await _userManager.GetRolesAsync(master);
            if (!HasExclusiveRole(masterRoles, UserRoles.Master))
                return BadRequest(new { message = "Назначить можно только учетную запись с ролью Мастера." });

            if (player.MasterId != master.Id)
            {
                if (player.MasterId is Guid previousMasterId)
                    await ClearMasterSelectionsAsync(previousMasterId, player.Id);
                player.MasterId = master.Id;
                await _dbContext.SaveChangesAsync();
            }

            return NoContent();
        }

        /// <summary>
        /// Заменяет все роли пользователя единственной указанной ролью.
        /// Администратор не может снять с себя роль Admin.
        /// </summary>
        /// <param name="id">Идентификатор пользователя.</param>
        /// <param name="request">Новая роль.</param>
        [HttpPut("{id:guid}/role")]
        public async Task<IActionResult> SetRole(Guid id, [FromBody] SetUserRoleRequest request)
        {
            if (id == SystemAuditActor.Id)
                return NotFound(new { message = "Пользователь не найден." });

            if (!UserRoles.All.Contains(request.Role))
                return BadRequest(new { message = "Указана недопустимая роль." });

            var user = await _userManager.FindByIdAsync(id.ToString());
            if (user == null)
                return NotFound(new { message = "Пользователь не найден." });

            if (request.Role != UserRoles.Player
                && await _characterRepository.HasOwnedCharactersAsync(user.Id))
            {
                return BadRequest(new
                {
                    message = "Сначала переназначьте персонажей пользователя, прежде чем менять его роль."
                });
            }

            if (User.GetUserId() == id && request.Role != UserRoles.Admin)
                return BadRequest(new { message = "Нельзя снять с себя роль администратора." });

            var currentRoles = await _userManager.GetRolesAsync(user);
            await using var transaction = await _dbContext.Database.BeginTransactionAsync();
            if (currentRoles.Count > 0)
            {
                var removeResult = await _userManager.RemoveFromRolesAsync(user, currentRoles);
                if (!removeResult.Succeeded)
                    return BadRequest(new { message = string.Join(" ", removeResult.Errors.Select(e => e.Description)) });
            }

            var addResult = await _userManager.AddToRoleAsync(user, request.Role);
            if (!addResult.Succeeded)
                return BadRequest(new { message = string.Join(" ", addResult.Errors.Select(e => e.Description)) });

            if (request.Role != UserRoles.Player)
                user.MasterId = null;

            if (request.Role != UserRoles.Master)
            {
                await _dbContext.MasterInvitations
                    .Where(invitation => invitation.MasterId == user.Id && !invitation.IsUsed)
                    .ExecuteUpdateAsync(update => update.SetProperty(invitation => invitation.IsUsed, true));
                await ClearMasterSelectionsAsync(user.Id, null);
                var assignedPlayers = await _dbContext.Users
                    .Where(player => player.MasterId == user.Id)
                    .ToListAsync();
                foreach (var player in assignedPlayers)
                    player.MasterId = null;
            }

            await _dbContext.SaveChangesAsync();
            await transaction.CommitAsync();

            var roles = await _userManager.GetRolesAsync(user);
            return Ok(UserSummary.FromUser(user, roles));
        }

        /// <summary>
        /// Проверяет, что у пользователя есть только указанная роль.
        /// </summary>
        /// <param name="roles">Текущие роли пользователя.</param>
        /// <param name="expectedRole">Ожидаемая роль.</param>
        /// <returns><see langword="true"/>, если пользователь имеет ровно ожидаемую роль.</returns>
        private static bool HasExclusiveRole(IList<string> roles, string expectedRole)
            => roles.Count == 1 && roles[0] == expectedRole;

        /// <summary>
        /// Освобождает выбор Мастера у игроков, доступ к которым отзывается администратором.
        /// </summary>
        /// <param name="masterId">Идентификатор прежнего Мастера.</param>
        /// <param name="playerId">Игрок или <see langword="null"/> для всех назначенных игроков.</param>
        private async Task ClearMasterSelectionsAsync(Guid masterId, Guid? playerId)
        {
            var characters = await _dbContext.PlayerCharacters
                .Where(character => character.SelectedBy == masterId
                    && character.Owner != null
                    && character.Owner.MasterId == masterId
                    && (!playerId.HasValue || character.OwnerId == playerId))
                .ToListAsync();
            foreach (var character in characters)
                character.SelectedBy = null;
        }
    }
}
