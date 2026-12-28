using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PotionCraft.Contracts.Identity;
using PotionCraft.Repository;

namespace PotionCraft.Server.Controllers;

/// <summary>Сведения о Мастере текущего игрока.</summary>
public sealed record AccountResponse(Guid? MasterId, string? MasterName);

/// <summary>Текущий и новый пароли пользователя.</summary>
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

/// <summary>Одноразовый код и срок его действия.</summary>
public sealed record MasterInvitationResponse(string Code, DateTimeOffset ExpiresAtUtc);

/// <summary>Код приглашения игрока.</summary>
public sealed record InvitationCodeRequest(string Code);

/// <summary>Сведения для подтверждения смены Мастера.</summary>
public sealed record InvitationPreviewResponse(string MasterName, Guid? CurrentMasterId, string? CurrentMasterName);

/// <summary>Подтверждённое приглашение и ожидаемое предыдущее назначение.</summary>
public sealed record AcceptInvitationRequest(string Code, Guid? ExpectedCurrentMasterId);

/// <summary>Личный кабинет и подключение игрока по приглашению Мастера.</summary>
[ApiController]
[Authorize]
[Route("api/account")]
public sealed class AccountController : ControllerBase
{
    /// <summary>Алфавит создаваемых кодов.</summary>
    private const string _codeAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    /// <summary>Длина одноразового кода.</summary>
    private const int _codeLength = 24;

    /// <summary>Менеджер пользователей.</summary>
    private readonly UserManager<ApplicationUser> _users;

    /// <summary>Менеджер входа.</summary>
    private readonly SignInManager<ApplicationUser> _signIn;

    /// <summary>Контекст данных.</summary>
    private readonly PotionCraftDbContext _dbContext;

    /// <summary>Источник текущего времени.</summary>
    private readonly TimeProvider _clock;

    /// <summary>Создаёт контроллер личного кабинета.</summary>
    public AccountController(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn,
        PotionCraftDbContext dbContext, TimeProvider clock)
    {
        _users = users;
        _signIn = signIn;
        _dbContext = dbContext;
        _clock = clock;
    }

    /// <summary>Возвращает назначенного текущему игроку Мастера.</summary>
    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var user = await _users.GetUserAsync(User);
        if (user == null)
            return Unauthorized();

        var master = user.MasterId.HasValue ? await _users.FindByIdAsync(user.MasterId.Value.ToString()) : null;
        return Ok(new AccountResponse(master?.Id, master?.UserName));
    }

    /// <summary>Изменяет пароль после проверки текущего пароля.</summary>
    [HttpPost("password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request)
    {
        var user = await _users.GetUserAsync(User);
        if (user == null)
            return Unauthorized();
        if (string.IsNullOrEmpty(request.CurrentPassword) || string.IsNullOrEmpty(request.NewPassword))
            return BadRequest(new { message = "Введите текущий и новый пароли." });

        var result = await _users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
            return BadRequest(new { message = string.Join(" ", result.Errors.Select(error => error.Description)) });

        await _signIn.RefreshSignInAsync(user);
        return NoContent();
    }

    /// <summary>Создаёт одноразовый код для подключения игрока.</summary>
    [HttpPost("invitations")]
    [Authorize(Roles = UserRoles.Master)]
    public async Task<IActionResult> CreateInvitation()
    {
        var master = await _users.GetUserAsync(User);
        if (master == null)
            return Unauthorized();
        if (!await HasExclusiveRoleAsync(master, UserRoles.Master))
            return Forbid();

        var code = new string(Enumerable.Range(0, _codeLength)
            .Select(_ => _codeAlphabet[RandomNumberGenerator.GetInt32(_codeAlphabet.Length)]).ToArray());
        var expiresAt = _clock.GetUtcNow().AddDays(7);
        _dbContext.MasterInvitations.Add(new MasterInvitation
        {
            Id = Guid.NewGuid(),
            MasterId = master.Id,
            CodeHash = HashCode(code),
            ExpiresAtUtcTicks = expiresAt.UtcTicks
        });
        await _dbContext.SaveChangesAsync();
        Response.Headers.CacheControl = "no-store";
        return Ok(new MasterInvitationResponse(code, expiresAt));
    }

    /// <summary>Показывает Мастера до подтверждения подключения.</summary>
    [HttpPost("invitations/preview")]
    [Authorize(Roles = UserRoles.Player)]
    public async Task<IActionResult> PreviewInvitation(InvitationCodeRequest request)
    {
        var player = await _users.GetUserAsync(User);
        if (player == null)
            return Unauthorized();
        if (!player.EmailConfirmed || !await HasExclusiveRoleAsync(player, UserRoles.Player))
            return Forbid();

        var invitation = await FindInvitationAsync(request.Code);
        if (invitation == null)
            return BadRequest(new { message = "Код недействителен, использован или срок его действия истёк." });

        var current = player.MasterId.HasValue ? await _users.FindByIdAsync(player.MasterId.Value.ToString()) : null;
        return Ok(new InvitationPreviewResponse(invitation.Master.UserName ?? string.Empty,
            player.MasterId, current?.UserName));
    }

    /// <summary>Подключает игрока к Мастеру и погашает код одной транзакцией.</summary>
    [HttpPost("invitations/accept")]
    [Authorize(Roles = UserRoles.Player)]
    public async Task<IActionResult> AcceptInvitation(AcceptInvitationRequest request)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync();
        var player = await _users.GetUserAsync(User);
        if (player == null)
            return Unauthorized();
        if (!player.EmailConfirmed || !await HasExclusiveRoleAsync(player, UserRoles.Player))
            return Forbid();
        if (player.MasterId != request.ExpectedCurrentMasterId)
            return Conflict(new { message = "Назначение изменилось. Проверьте код ещё раз." });

        var invitation = await FindInvitationAsync(request.Code);
        if (invitation == null)
            return BadRequest(new { message = "Код недействителен, использован или срок его действия истёк." });
        if (player.MasterId == invitation.MasterId)
            return Conflict(new { message = "Вы уже прикреплены к этому Мастеру." });

        var used = await _dbContext.MasterInvitations
            .Where(item => item.Id == invitation.Id && !item.IsUsed && item.ExpiresAtUtcTicks > _clock.GetUtcNow().UtcTicks)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.IsUsed, true));
        if (used != 1)
            return Conflict(new { message = "Код уже использован или срок его действия истёк." });

        if (player.MasterId is Guid previousMasterId)
        {
            var selected = await _dbContext.PlayerCharacters
                .Where(character => character.OwnerId == player.Id && character.SelectedBy == previousMasterId)
                .ToListAsync();
            foreach (var character in selected)
                character.SelectedBy = null;
        }

        player.MasterId = invitation.MasterId;
        await _dbContext.SaveAuditedChangesAsync(new CharacterAuditOperation(
            player.Id, player.UserName, "Owner", "Update", "Api", Guid.NewGuid(),
            "Смена Мастера игроком по приглашению"));
        await transaction.CommitAsync();
        return Ok(new AccountResponse(invitation.MasterId, invitation.Master.UserName));
    }

    /// <summary>Проверяет действующий код и текущую роль выдавшего его Мастера.</summary>
    private async Task<MasterInvitation?> FindInvitationAsync(string? code)
    {
        var normalized = code?.Trim().ToUpperInvariant();
        if (normalized == null || normalized.Length != _codeLength
            || normalized.Any(character => !_codeAlphabet.Contains(character)))
            return null;

        var hash = HashCode(normalized);
        var invitation = await _dbContext.MasterInvitations.AsNoTracking().Include(item => item.Master)
            .SingleOrDefaultAsync(item => item.CodeHash == hash && !item.IsUsed
                && item.ExpiresAtUtcTicks > _clock.GetUtcNow().UtcTicks);
        return invitation != null && await HasExclusiveRoleAsync(invitation.Master, UserRoles.Master)
            ? invitation : null;
    }

    /// <summary>Проверяет, что пользователь обладает единственной указанной ролью.</summary>
    private async Task<bool> HasExclusiveRoleAsync(ApplicationUser user, string role)
    {
        var roles = await _users.GetRolesAsync(user);
        return roles.Count == 1 && roles[0] == role;
    }

    /// <summary>Вычисляет проверочное значение случайного кода.</summary>
    private static string HashCode(string code)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
}
