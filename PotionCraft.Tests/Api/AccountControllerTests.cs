using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PotionCraft.Contracts;
using PotionCraft.Contracts.Identity;
using PotionCraft.Repository;
using PotionCraft.Repository.Repositories;
using PotionCraft.Server.Controllers;
using PotionCraft.Tests.Infrastructure;

namespace PotionCraft.Tests.Api;

/// <summary>Проверяет личный кабинет и одноразовые приглашения на SQLite.</summary>
public sealed class AccountControllerTests : IDisposable
{
    /// <summary>Окружение пользователей и базы данных.</summary>
    private readonly IdentityTestHost _host = new();

    /// <summary>Контекст данных.</summary>
    private PotionCraftDbContext Db => _host.Services.GetRequiredService<PotionCraftDbContext>();

    /// <summary>Освобождает тестовое окружение.</summary>
    public void Dispose() => _host.Dispose();

    /// <summary>Создаёт контроллер от имени указанного пользователя.</summary>
    private AccountController Controller(ApplicationUser user, string role)
        => new(_host.UserManager, _host.SignInManager, Db, _host.Clock)
        {
            ControllerContext = _host.CreateControllerContext(IdentityTestHost.CreatePrincipal(user.Id, role))
        };

    /// <summary>Создаёт Мастера и возвращает его новый код.</summary>
    private async Task<(ApplicationUser Master, string Code)> CreateInvitationAsync()
    {
        var master = await _host.CreateUserAsync("master", "master@example.com", "password123", UserRoles.Master);
        var result = Assert.IsType<OkObjectResult>(await Controller(master, UserRoles.Master).CreateInvitation());
        var invitation = Assert.IsType<MasterInvitationResponse>(result.Value);
        return (master, invitation.Code);
    }

    /// <summary>Проверяет формат кода и отсутствие его открытого значения в базе.</summary>
    [Fact]
    public async Task CreateInvitation_StoresOnlyHashAndExpiresAfterSevenDays()
    {
        var master = await _host.CreateUserAsync("master", "master@example.com", "password123", UserRoles.Master);
        var controller = Controller(master, UserRoles.Master);
        var response = Assert.IsType<OkObjectResult>(await controller.CreateInvitation());
        var code = Assert.IsType<MasterInvitationResponse>(response.Value).Code;
        var stored = await Db.MasterInvitations.SingleAsync();

        Assert.Matches("^[A-Z0-9]{24}$", code);
        Assert.NotEqual(code, stored.CodeHash);
        Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());
        Assert.Equal(_host.Clock.GetUtcNow().AddDays(7).UtcTicks, stored.ExpiresAtUtcTicks);
        Assert.False(stored.IsUsed);
    }

    /// <summary>Проверяет подключение и запрет повторного использования кода.</summary>
    [Fact]
    public async Task AcceptInvitation_AssignsMasterOnceAndReturnsProfile()
    {
        var (master, code) = await CreateInvitationAsync();
        var player = await _host.CreateUserAsync("player", "player@example.com", "password123", UserRoles.Player);
        var another = await _host.CreateUserAsync("other", "other@example.com", "password123", UserRoles.Player);
        var controller = Controller(player, UserRoles.Player);

        var preview = Assert.IsType<OkObjectResult>(await controller.PreviewInvitation(new(code.ToLowerInvariant())));
        Assert.Equal(master.UserName, Assert.IsType<InvitationPreviewResponse>(preview.Value).MasterName);
        var result = Assert.IsType<OkObjectResult>(await controller.AcceptInvitation(new(code, null)));

        Assert.Equal(master.UserName, Assert.IsType<AccountResponse>(result.Value).MasterName);
        Assert.Equal(master.Id, (await _host.UserManager.FindByIdAsync(player.Id.ToString()))!.MasterId);
        Assert.IsType<BadRequestObjectResult>(
            await Controller(another, UserRoles.Player).AcceptInvitation(new(code, null)));
        Assert.Null((await _host.UserManager.FindByIdAsync(another.Id.ToString()))!.MasterId);
    }

    /// <summary>Проверяет истечение кода и недействительную текущую роль Мастера.</summary>
    [Fact]
    public async Task PreviewInvitation_RejectsExpiredOrDemotedMaster()
    {
        var (master, code) = await CreateInvitationAsync();
        var player = await _host.CreateUserAsync("player", "player@example.com", "password123", UserRoles.Player);
        var controller = Controller(player, UserRoles.Player);
        await _host.UserManager.RemoveFromRoleAsync(master, UserRoles.Master);
        Assert.IsType<BadRequestObjectResult>(await controller.PreviewInvitation(new(code)));

        await _host.UserManager.AddToRoleAsync(master, UserRoles.Master);
        _host.Clock.Advance(TimeSpan.FromDays(7));
        Assert.IsType<BadRequestObjectResult>(await controller.PreviewInvitation(new(code)));
        Assert.IsType<BadRequestObjectResult>(await controller.AcceptInvitation(new(code, null)));
    }

    /// <summary>Проверяет защиту от смены назначения после предпросмотра приглашения.</summary>
    [Fact]
    public async Task AcceptInvitation_ChangedAssignmentDoesNotConsumeCode()
    {
        var (_, code) = await CreateInvitationAsync();
        var player = await _host.CreateUserAsync("player", "player@example.com", "password123", UserRoles.Player);
        var previous = await _host.CreateUserAsync("previous", "previous@example.com", "password123", UserRoles.Master);
        player.MasterId = previous.Id;
        await Db.SaveChangesAsync();

        Assert.IsType<ConflictObjectResult>(await Controller(player, UserRoles.Player).AcceptInvitation(new(code, null)));
        Assert.False((await Db.MasterInvitations.SingleAsync()).IsUsed);
        Assert.Equal(previous.Id, player.MasterId);
    }

    /// <summary>Проверяет смену Мастера и аудит освобождения выбранного персонажа.</summary>
    [Fact]
    public async Task AcceptInvitation_ChangesMasterAndAuditsReleasedCharacter()
    {
        var (master, code) = await CreateInvitationAsync();
        var player = await _host.CreateUserAsync("player", "player@example.com", "password123", UserRoles.Player);
        var previous = await _host.CreateUserAsync("previous", "previous@example.com", "password123", UserRoles.Master);
        player.MasterId = previous.Id;
        var character = new PlayerCharacter { Id = Guid.NewGuid(), Name = "Герой", OwnerId = player.Id, SelectedBy = previous.Id };
        Db.PlayerCharacters.Add(character);
        await Db.SaveChangesAsync();

        var result = await Controller(player, UserRoles.Player).AcceptInvitation(new(code, previous.Id));

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal(master.Id, player.MasterId);
        Assert.Null(character.SelectedBy);
        Assert.Contains(await Db.CharacterAuditEvents.ToListAsync(),
            item => item.CharacterId == character.Id && item.Field == "SelectedBy" && item.ActorId == player.Id);
    }

    /// <summary>Проверяет, что запись роли в базе важнее устаревшей роли в cookie.</summary>
    [Fact]
    public async Task CreateInvitation_RejectsFormerMaster()
    {
        var master = await _host.CreateUserAsync("master", "master@example.com", "password123", UserRoles.Master);
        var controller = Controller(master, UserRoles.Master);
        await _host.UserManager.RemoveFromRoleAsync(master, UserRoles.Master);
        await _host.UserManager.AddToRoleAsync(master, UserRoles.Player);

        Assert.IsType<ForbidResult>(await controller.CreateInvitation());
        Assert.Empty(await Db.MasterInvitations.ToListAsync());
    }

    /// <summary>Проверяет отзыв кодов при снятии роли Мастера администратором.</summary>
    [Fact]
    public async Task SetRole_RevokesInvitationsEvenIfMasterRoleIsRestored()
    {
        var (master, code) = await CreateInvitationAsync();
        var admin = await _host.CreateUserAsync("admin", "admin@example.com", "password123", UserRoles.Admin);
        var controller = new UsersController(_host.UserManager, new PlayerCharacterRepository(Db), Db)
        {
            ControllerContext = _host.CreateControllerContext(IdentityTestHost.CreatePrincipal(admin.Id, UserRoles.Admin))
        };
        Assert.IsType<OkObjectResult>(await controller.SetRole(master.Id, new SetUserRoleRequest(UserRoles.Player)));
        Assert.IsType<OkObjectResult>(await controller.SetRole(master.Id, new SetUserRoleRequest(UserRoles.Master)));
        var player = await _host.CreateUserAsync("player", "player@example.com", "password123", UserRoles.Player);

        Assert.IsType<BadRequestObjectResult>(await Controller(player, UserRoles.Player).PreviewInvitation(new(code)));
    }

    /// <summary>Проверяет, что ошибка аудита отменяет назначение и погашение приглашения.</summary>
    [Fact]
    public async Task AcceptInvitation_AuditFailureRollsBackAssignmentAndCode()
    {
        var (_, code) = await CreateInvitationAsync();
        var player = await _host.CreateUserAsync("player", "player@example.com", "password123", UserRoles.Player);
        var previous = await _host.CreateUserAsync("previous", "previous@example.com", "password123", UserRoles.Master);
        player.MasterId = previous.Id;
        var character = new PlayerCharacter { Id = Guid.NewGuid(), Name = "Герой", OwnerId = player.Id, SelectedBy = previous.Id };
        Db.PlayerCharacters.Add(character);
        await Db.SaveChangesAsync();
        await Db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_invitation_audit BEFORE INSERT ON CharacterAuditEvents
            BEGIN SELECT RAISE(ABORT, 'audit failure'); END;
            """);

        await Assert.ThrowsAsync<DbUpdateException>(
            () => Controller(player, UserRoles.Player).AcceptInvitation(new(code, previous.Id)));
        Db.ChangeTracker.Clear();
        Assert.False((await Db.MasterInvitations.SingleAsync()).IsUsed);
        Assert.Equal(previous.Id, (await Db.Users.SingleAsync(user => user.Id == player.Id)).MasterId);
        Assert.Equal(previous.Id, (await Db.PlayerCharacters.SingleAsync()).SelectedBy);
    }

    /// <summary>Проверяет, что игрок с неподтверждённой почтой не может применить код.</summary>
    [Fact]
    public async Task AcceptInvitation_RejectsUnconfirmedPlayer()
    {
        var (_, code) = await CreateInvitationAsync();
        var player = await _host.CreateUserAsync("player", "player@example.com", "password123",
            UserRoles.Player, emailConfirmed: false);

        Assert.IsType<ForbidResult>(await Controller(player, UserRoles.Player).AcceptInvitation(new(code, null)));
        Assert.False((await Db.MasterInvitations.SingleAsync()).IsUsed);
    }

    /// <summary>Проверяет обязательную проверку старого пароля и применение нового.</summary>
    [Fact]
    public async Task ChangePassword_RequiresCurrentPasswordAndUpdatesPassword()
    {
        var user = await _host.CreateUserAsync("player", "player@example.com", "password123", UserRoles.Player);
        var controller = Controller(user, UserRoles.Player);
        Assert.IsType<BadRequestObjectResult>(await controller.ChangePassword(new("wrong", "newpassword")));
        Assert.IsType<BadRequestObjectResult>(await controller.ChangePassword(new("password123", "short")));
        Assert.True(await _host.UserManager.CheckPasswordAsync(user, "password123"));

        Assert.IsType<NoContentResult>(await controller.ChangePassword(new("password123", "newpassword")));
        Assert.False(await _host.UserManager.CheckPasswordAsync(user, "password123"));
        Assert.True(await _host.UserManager.CheckPasswordAsync(user, "newpassword"));
    }

    /// <summary>Проверяет, что выдача и применение кода защищены соответствующими ролями.</summary>
    [Fact]
    public void InvitationEndpoints_RequireExpectedRoles()
    {
        var create = typeof(AccountController).GetMethod(nameof(AccountController.CreateInvitation))!;
        var accept = typeof(AccountController).GetMethod(nameof(AccountController.AcceptInvitation))!;
        Assert.Equal(UserRoles.Master, Assert.Single(create.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>()).Roles);
        Assert.Equal(UserRoles.Player, Assert.Single(accept.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>()).Roles);
    }
}
