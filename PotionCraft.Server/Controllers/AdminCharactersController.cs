using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using PotionCraft.Contracts;
using PotionCraft.Contracts.Identity;
using PotionCraft.Repository.Abstraction;
using PotionCraft.Server.Services.Identity;

namespace PotionCraft.Server.Controllers;

/// <summary>
/// Административное управление постоянными владельцами персонажей.
/// </summary>
[ApiController]
[Route("api/admin/characters")]
[Authorize(Roles = UserRoles.Admin)]
public class AdminCharactersController : ControllerBase
{
    private readonly IPlayerCharacterRepository _characterRepository;
    private readonly UserManager<ApplicationUser> _userManager;

    /// <summary>
    /// Создаёт контроллер назначения владельцев.
    /// </summary>
    /// <param name="characterRepository">Репозиторий персонажей.</param>
    /// <param name="userManager">Менеджер учетных записей.</param>
    public AdminCharactersController(
        IPlayerCharacterRepository characterRepository,
        UserManager<ApplicationUser> userManager)
    {
        _characterRepository = characterRepository;
        _userManager = userManager;
    }

    /// <summary>
    /// Назначает персонажу учетную запись пользователя постоянным владельцем.
    /// </summary>
    /// <param name="id">Идентификатор персонажа.</param>
    /// <param name="request">Идентификатор пользователя-владельца.</param>
    [HttpPut("{id:guid}/owner")]
    public async Task<IActionResult> SetOwner(Guid id, [FromBody] SetCharacterOwnerRequest request)
    {
        var owner = await _userManager.FindByIdAsync(request.OwnerId.ToString());
        if (owner == null || owner.Id == SystemAuditActor.Id
            || !(await _userManager.GetRolesAsync(owner)).Any(UserRoles.All.Contains))
            return BadRequest(new { message = "Владельцем можно назначить только игрока, мастера или администратора." });

        var updated = await _characterRepository.SetOwnerAsync(id, owner.Id);
        if (!updated)
            return NotFound(new { message = "Персонаж не найден." });

        return NoContent();
    }
}

/// <summary>
/// Запрос на назначение постоянного владельца персонажа.
/// </summary>
/// <param name="OwnerId">Идентификатор игрока, мастера или администратора.</param>
public record SetCharacterOwnerRequest(Guid OwnerId);
