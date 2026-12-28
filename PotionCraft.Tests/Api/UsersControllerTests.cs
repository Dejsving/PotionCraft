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

/// <summary>
/// Тесты для UsersController (список пользователей и смена роли).
/// Используют реальные Identity-менеджеры поверх SQLite in-memory.
/// </summary>
public class UsersControllerTests : IDisposable
{
    /// <summary>Тестовое окружение Identity.</summary>
    private readonly IdentityTestHost _host;

    /// <summary>Тестируемый контроллер.</summary>
    private readonly UsersController _controller;

    /// <summary>Идентификатор администратора, от имени которого выполняются запросы.</summary>
    private readonly Guid _adminId;

    /// <summary>
    /// Инициализирует тестовое окружение, администратора и контроллер.
    /// </summary>
    public UsersControllerTests()
    {
        _host = new IdentityTestHost();
        var admin = _host.CreateUserAsync("admin", "admin@example.com", "password123", UserRoles.Admin).GetAwaiter().GetResult();
        _adminId = admin.Id;

        _controller = new UsersController(
            _host.UserManager,
            new PlayerCharacterRepository(_host.Services.GetRequiredService<PotionCraftDbContext>()),
            _host.Services.GetRequiredService<PotionCraftDbContext>())
        {
            ControllerContext = _host.CreateControllerContext(IdentityTestHost.CreatePrincipal(_adminId, UserRoles.Admin))
        };
    }

    /// <summary>
    /// Освобождает тестовое окружение.
    /// </summary>
    public void Dispose()
    {
        _host.Dispose();
    }

    // ─── GetAll ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Проверяет, что список пользователей отсортирован по имени и содержит роли.
    /// </summary>
    [Fact]
    public async Task GetAll_ReturnsUsersSortedByUserNameWithRoles()
    {
        await _host.CreateUserAsync("zed", "zed@example.com", "password123", UserRoles.Player);
        await _host.CreateUserAsync("bob", "bob@example.com", "password123", UserRoles.Master);

        var result = await _controller.GetAll();

        var ok = Assert.IsType<OkObjectResult>(result);
        var users = Assert.IsAssignableFrom<IEnumerable<UserSummary>>(ok.Value).ToList();
        Assert.Equal(new[] { "admin", "bob", "zed" }, users.Select(u => u.UserName).ToArray());
        Assert.Equal(new[] { UserRoles.Master }, users.Single(u => u.UserName == "bob").Roles);
    }

    // ─── SetRole ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Проверяет, что смена роли заменяет все роли пользователя единственной новой ролью.
    /// </summary>
    [Fact]
    public async Task SetRole_ValidRole_ReplacesRolesAndReturnsSummary()
    {
        var user = await _host.CreateUserAsync("hero", "hero@example.com", "password123", UserRoles.Player);

        var result = await _controller.SetRole(user.Id, new SetUserRoleRequest(UserRoles.Master));

        var ok = Assert.IsType<OkObjectResult>(result);
        var summary = Assert.IsType<UserSummary>(ok.Value);
        Assert.Equal(new[] { UserRoles.Master }, summary.Roles);
        Assert.Equal(new[] { UserRoles.Master }, await _host.UserManager.GetRolesAsync(user));
    }

    /// <summary>
    /// Проверяет, что недопустимая роль возвращает 400.
    /// </summary>
    [Fact]
    public async Task SetRole_InvalidRole_Returns400()
    {
        var user = await _host.CreateUserAsync("hero", "hero@example.com", "password123", UserRoles.Player);

        var result = await _controller.SetRole(user.Id, new SetUserRoleRequest("Wizard"));

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.NotNull(badRequest.Value);
    }

    /// <summary>
    /// Проверяет, что смена роли несуществующего пользователя возвращает 404.
    /// </summary>
    [Fact]
    public async Task SetRole_UnknownUser_Returns404()
    {
        var result = await _controller.SetRole(Guid.NewGuid(), new SetUserRoleRequest(UserRoles.Master));

        Assert.IsType<NotFoundObjectResult>(result);
    }

    /// <summary>
    /// Проверяет, что администратор не может снять с себя роль Admin.
    /// </summary>
    [Fact]
    public async Task SetRole_AdminDemotesSelf_Returns400()
    {
        var result = await _controller.SetRole(_adminId, new SetUserRoleRequest(UserRoles.Player));

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("Нельзя снять с себя роль администратора.", badRequest.Value?.ToString());
        Assert.Equal(new[] { UserRoles.Admin }, await _host.UserManager.GetRolesAsync(await _host.UserManager.FindByIdAsync(_adminId.ToString()) ?? throw new InvalidOperationException()));
    }

    /// <summary>
    /// Проверяет, что роль владельца нельзя изменить, пока у него есть персонажи.
    /// </summary>
    [Fact]
    public async Task SetRole_OwnerHasCharacters_Returns400AndKeepsPlayerRole()
    {
        var player = await _host.CreateUserAsync("hero", "hero@example.com", "password123", UserRoles.Player);
        var context = _host.Services.GetRequiredService<PotionCraftDbContext>();
        await context.PlayerCharacters.AddAsync(new PlayerCharacter
        {
            Id = Guid.NewGuid(),
            Name = "Герой",
            OwnerId = player.Id
        });
        await context.SaveChangesAsync();

        var result = await _controller.SetRole(player.Id, new SetUserRoleRequest(UserRoles.Master));

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal(new[] { UserRoles.Player }, await _host.UserManager.GetRolesAsync(player));
    }

    /// <summary>
    /// Проверяет, что Admin может назначить игроку существующего Мастера.
    /// </summary>
    [Fact]
    public async Task SetPlayerMaster_PlayerAndMaster_RelationshipIsSaved()
    {
        var player = await _host.CreateUserAsync("hero", "hero@example.com", "password123", UserRoles.Player);
        var master = await _host.CreateUserAsync("master", "master@example.com", "password123", UserRoles.Master);

        var result = await _controller.SetPlayerMaster(player.Id, new SetPlayerMasterRequest(master.Id));

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(master.Id, (await _host.UserManager.FindByIdAsync(player.Id.ToString()))!.MasterId);
    }

    /// <summary>
    /// Проверяет, что Admin получает назначения и список только допустимых ролей.
    /// </summary>
    [Fact]
    public async Task GetAssignments_ReturnsPlayersWithEligibleMasters()
    {
        var player = await _host.CreateUserAsync("hero", "hero@example.com", "password123", UserRoles.Player);
        var master = await _host.CreateUserAsync("master", "master@example.com", "password123", UserRoles.Master);
        var admin = await _host.CreateUserAsync("other-admin", "other-admin@example.com", "password123", UserRoles.Admin);
        await _controller.SetPlayerMaster(player.Id, new SetPlayerMasterRequest(master.Id));

        var result = await _controller.GetAssignments();

        var assignments = Assert.IsType<PlayerMasterAssignmentsResponse>(Assert.IsType<OkObjectResult>(result).Value);
        var playerSummary = Assert.Single(assignments.Players);
        Assert.Equal(player.Id, playerSummary.Id);
        Assert.Equal(master.Id, playerSummary.MasterId);
        Assert.Equal("master", playerSummary.MasterUserName);
        Assert.Equal(new[] { master.Id }, assignments.Masters.Select(option => option.Id));
        Assert.DoesNotContain(assignments.Players, item => item.Id == admin.Id);
    }

    /// <summary>
    /// Проверяет, что назначение игроку отсутствующего Мастера возвращает 404 и не меняет связь.
    /// </summary>
    [Fact]
    public async Task SetPlayerMaster_UnknownMaster_Returns404()
    {
        var player = await _host.CreateUserAsync("hero", "hero@example.com", "password123", UserRoles.Player);

        var result = await _controller.SetPlayerMaster(player.Id, new SetPlayerMasterRequest(Guid.NewGuid()));

        Assert.IsType<NotFoundObjectResult>(result);
        Assert.Null((await _host.UserManager.FindByIdAsync(player.Id.ToString()))!.MasterId);
    }

    /// <summary>
    /// Проверяет, что отсутствующего пользователя нельзя изменять как игрока.
    /// </summary>
    [Fact]
    public async Task SetPlayerMaster_UnknownPlayer_Returns404()
    {
        var result = await _controller.SetPlayerMaster(Guid.NewGuid(), new SetPlayerMasterRequest(null));

        Assert.IsType<NotFoundObjectResult>(result);
    }

    /// <summary>
    /// Проверяет отказ при назначении учетной записи, не имеющей исключительно роль Player.
    /// </summary>
    [Theory]
    [InlineData(UserRoles.Admin)]
    [InlineData(UserRoles.Master)]
    public async Task SetPlayerMaster_NonPlayerAccount_Returns400(string role)
    {
        var nonPlayer = await _host.CreateUserAsync("nonplayer", "nonplayer@example.com", "password123", role);
        var master = await _host.CreateUserAsync("master", "master@example.com", "password123", UserRoles.Master);

        var result = await _controller.SetPlayerMaster(nonPlayer.Id, new SetPlayerMasterRequest(master.Id));

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Null((await _host.UserManager.FindByIdAsync(nonPlayer.Id.ToString()))!.MasterId);
    }

    /// <summary>
    /// Проверяет отказ при назначении учетной записи, не имеющей исключительно роль Master.
    /// </summary>
    [Theory]
    [InlineData(UserRoles.Admin)]
    [InlineData(UserRoles.Player)]
    public async Task SetPlayerMaster_NonMasterAccount_Returns400(string role)
    {
        var player = await _host.CreateUserAsync("hero", "hero@example.com", "password123", UserRoles.Player);
        var nonMaster = await _host.CreateUserAsync("nonmaster", "nonmaster@example.com", "password123", role);

        var result = await _controller.SetPlayerMaster(player.Id, new SetPlayerMasterRequest(nonMaster.Id));

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Null((await _host.UserManager.FindByIdAsync(player.Id.ToString()))!.MasterId);
    }

    /// <summary>
    /// Проверяет повторное назначение того же Мастера как идемпотентную операцию.
    /// </summary>
    [Fact]
    public async Task SetPlayerMaster_RepeatedAssignment_KeepsRelationship()
    {
        var player = await _host.CreateUserAsync("hero", "hero@example.com", "password123", UserRoles.Player);
        var master = await _host.CreateUserAsync("master", "master@example.com", "password123", UserRoles.Master);
        await _controller.SetPlayerMaster(player.Id, new SetPlayerMasterRequest(master.Id));

        var result = await _controller.SetPlayerMaster(player.Id, new SetPlayerMasterRequest(master.Id));

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(master.Id, (await _host.UserManager.FindByIdAsync(player.Id.ToString()))!.MasterId);
    }

    /// <summary>
    /// Проверяет снятие назначения и его смену на другого Мастера.
    /// </summary>
    [Fact]
    public async Task SetPlayerMaster_UnassignsAndReassignsRelationship()
    {
        var player = await _host.CreateUserAsync("hero", "hero@example.com", "password123", UserRoles.Player);
        var master = await _host.CreateUserAsync("master", "master@example.com", "password123", UserRoles.Master);
        var otherMaster = await _host.CreateUserAsync("other", "other@example.com", "password123", UserRoles.Master);
        await _controller.SetPlayerMaster(player.Id, new SetPlayerMasterRequest(master.Id));

        var unassignResult = await _controller.SetPlayerMaster(player.Id, new SetPlayerMasterRequest(null));
        Assert.IsType<NoContentResult>(unassignResult);
        Assert.Null((await _host.UserManager.FindByIdAsync(player.Id.ToString()))!.MasterId);

        var reassignResult = await _controller.SetPlayerMaster(player.Id, new SetPlayerMasterRequest(otherMaster.Id));
        Assert.IsType<NoContentResult>(reassignResult);
        Assert.Equal(otherMaster.Id, (await _host.UserManager.FindByIdAsync(player.Id.ToString()))!.MasterId);
    }

    /// <summary>Проверяет освобождение только выборов Мастера при отзыве его доступа.</summary>
    [Theory]
    [InlineData("unassign")]
    [InlineData("reassign")]
    [InlineData("demote")]
    public async Task MasterAccessRevoked_ReleasesOnlyAffectedMasterSelections(string operation)
    {
        var player = await _host.CreateUserAsync("player", "player@example.com", "password123", UserRoles.Player);
        var otherPlayer = await _host.CreateUserAsync("other", "other@example.com", "password123", UserRoles.Player);
        var master = await _host.CreateUserAsync("master", "master@example.com", "password123", UserRoles.Master);
        var otherMaster = await _host.CreateUserAsync("othermaster", "othermaster@example.com", "password123", UserRoles.Master);
        await _controller.SetPlayerMaster(player.Id, new SetPlayerMasterRequest(master.Id));
        await _controller.SetPlayerMaster(otherPlayer.Id, new SetPlayerMasterRequest(master.Id));
        var db = _host.Services.GetRequiredService<PotionCraftDbContext>();
        var selectedByMaster = new PlayerCharacter { Id = Guid.NewGuid(), Name = "Первый", OwnerId = player.Id, SelectedBy = master.Id };
        var selectedByAdmin = new PlayerCharacter { Id = Guid.NewGuid(), Name = "Второй", OwnerId = player.Id, SelectedBy = _adminId };
        var otherSelected = new PlayerCharacter { Id = Guid.NewGuid(), Name = "Третий", OwnerId = otherPlayer.Id, SelectedBy = master.Id };
        db.PlayerCharacters.AddRange(selectedByMaster, selectedByAdmin, otherSelected);
        await db.SaveChangesAsync();
        var auditOperation = new CharacterAuditOperation(_adminId, "admin", "Admin", "Update", "Admin",
            Guid.NewGuid(), "Отзыв доступа Мастера");
        db.CurrentAuditOperation = auditOperation;

        var result = operation switch
        {
            "unassign" => await _controller.SetPlayerMaster(player.Id, new SetPlayerMasterRequest(null)),
            "reassign" => await _controller.SetPlayerMaster(player.Id, new SetPlayerMasterRequest(otherMaster.Id)),
            _ => await _controller.SetRole(master.Id, new SetUserRoleRequest(UserRoles.Player))
        };
        Assert.True(result is NoContentResult or OkObjectResult);
        db.ChangeTracker.Clear();
        Assert.Null((await db.PlayerCharacters.FindAsync(selectedByMaster.Id))!.SelectedBy);
        Assert.Equal(_adminId, (await db.PlayerCharacters.FindAsync(selectedByAdmin.Id))!.SelectedBy);
        Assert.Equal(operation == "demote" ? null : master.Id,
            (await db.PlayerCharacters.FindAsync(otherSelected.Id))!.SelectedBy);
        var events = await db.CharacterAuditEvents.AsNoTracking()
            .Where(item => item.OperationId == auditOperation.OperationId).ToListAsync();
        Assert.Equal(operation == "demote" ? 2 : 1, events.Count);
        Assert.All(events, item =>
        {
            Assert.Equal("SelectedBy", item.Field);
            Assert.Equal(_adminId, item.ActorId);
            Assert.Equal("null", item.NewValue);
            Assert.Equal(auditOperation.Reason, item.Reason);
        });
    }

    /// <summary>
    /// Проверяет, что при удалении Мастера внешний ключ игрока очищается.
    /// </summary>
    [Fact]
    public async Task DeleteMaster_ClearsAssignedPlayers()
    {
        var player = await _host.CreateUserAsync("hero", "hero@example.com", "password123", UserRoles.Player);
        var master = await _host.CreateUserAsync("master", "master@example.com", "password123", UserRoles.Master);
        await _controller.SetPlayerMaster(player.Id, new SetPlayerMasterRequest(master.Id));

        var deleteResult = await _host.UserManager.DeleteAsync(master);

        Assert.True(deleteResult.Succeeded);
        Assert.Null((await _host.UserManager.FindByIdAsync(player.Id.ToString()))!.MasterId);
    }

    /// <summary>
    /// Проверяет, что смена роли игрока или Мастера снимает все затронутые назначения.
    /// </summary>
    [Fact]
    public async Task SetRole_ChangingPlayerOrMasterRole_ClearsRelationships()
    {
        var player = await _host.CreateUserAsync("hero", "hero@example.com", "password123", UserRoles.Player);
        var master = await _host.CreateUserAsync("master", "master@example.com", "password123", UserRoles.Master);
        var assignedPlayer = await _host.CreateUserAsync("other", "other@example.com", "password123", UserRoles.Player);
        await _controller.SetPlayerMaster(player.Id, new SetPlayerMasterRequest(master.Id));
        await _controller.SetPlayerMaster(assignedPlayer.Id, new SetPlayerMasterRequest(master.Id));

        var changedPlayerResult = await _controller.SetRole(player.Id, new SetUserRoleRequest(UserRoles.Master));
        var changedMasterResult = await _controller.SetRole(master.Id, new SetUserRoleRequest(UserRoles.Player));

        Assert.IsType<OkObjectResult>(changedPlayerResult);
        Assert.IsType<OkObjectResult>(changedMasterResult);
        Assert.Null((await _host.UserManager.FindByIdAsync(player.Id.ToString()))!.MasterId);
        Assert.Null((await _host.UserManager.FindByIdAsync(assignedPlayer.Id.ToString()))!.MasterId);
    }

    /// <summary>
    /// Проверяет, что API назначений защищён атрибутом роли Admin.
    /// </summary>
    [Fact]
    public void SetPlayerMaster_RequiresAdminRole()
    {
        var authorizeAttribute = typeof(UsersController).GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>()
            .Single();

        Assert.Equal(UserRoles.Admin, authorizeAttribute.Roles);
    }
}
