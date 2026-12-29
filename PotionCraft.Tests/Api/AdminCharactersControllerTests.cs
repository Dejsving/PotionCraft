using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PotionCraft.Contracts;
using PotionCraft.Contracts.Identity;
using PotionCraft.Repository;
using PotionCraft.Repository.Repositories;
using PotionCraft.Server.Controllers;
using PotionCraft.Server.Services.Identity;
using PotionCraft.Tests.Infrastructure;
using System.Text.Json;

namespace PotionCraft.Tests.Api;

/// <summary>
/// Тесты назначения владельцев персонажей администратором.
/// </summary>
public class AdminCharactersControllerTests : IDisposable
{
    /// <summary>Тестовая база данных Identity и персонажей.</summary>
    private readonly IdentityTestHost _host;

    /// <summary>Репозиторий персонажей.</summary>
    private readonly PlayerCharacterRepository _characterRepository;

    /// <summary>Проверяемый административный контроллер.</summary>
    private readonly AdminCharactersController _controller;

    /// <summary>Пользователь с ролью администратора.</summary>
    private readonly ApplicationUser _admin;

    /// <summary>Первый пользователь с ролью игрока.</summary>
    private readonly ApplicationUser _player;

    /// <summary>Второй пользователь с ролью игрока.</summary>
    private readonly ApplicationUser _otherPlayer;

    /// <summary>Пользователь с ролью мастера.</summary>
    private readonly ApplicationUser _master;

    /// <summary>Создаёт тестовых пользователей и административный контроллер.</summary>
    public AdminCharactersControllerTests()
    {
        _host = new IdentityTestHost();
        _admin = _host.CreateUserAsync("admin", "admin@example.com", "password123", UserRoles.Admin).GetAwaiter().GetResult();
        _player = _host.CreateUserAsync("player", "player@example.com", "password123", UserRoles.Player).GetAwaiter().GetResult();
        _otherPlayer = _host.CreateUserAsync("other", "other@example.com", "password123", UserRoles.Player).GetAwaiter().GetResult();
        _master = _host.CreateUserAsync("master", "master@example.com", "password123", UserRoles.Master).GetAwaiter().GetResult();
        _characterRepository = new PlayerCharacterRepository(_host.Services.GetRequiredService<PotionCraftDbContext>());
        _controller = new AdminCharactersController(_characterRepository, _host.UserManager)
        {
            ControllerContext = _host.CreateControllerContext(
                IdentityTestHost.CreatePrincipal(_admin.Id, UserRoles.Admin))
        };
    }

    /// <summary>Освобождает тестовую базу данных.</summary>
    public void Dispose()
    {
        _host.Dispose();
    }

    /// <summary>
    /// Проверяет назначение и переназначение владельца на учетную запись игрока без сохранения старого временного выбора.
    /// </summary>
    [Fact]
    public async Task SetOwner_PlayerCanBeAssignedAndReassigned()
    {
        var character = new PlayerCharacter
        {
            Id = Guid.NewGuid(),
            Name = "Герой",
            SelectedBy = _player.Id
        };
        await _characterRepository.AddAsync(character);
        var db = _host.Services.GetRequiredService<PotionCraftDbContext>();
        var firstOperation = new CharacterAuditOperation(_admin.Id, _admin.UserName, "Admin", "ChangeOwner",
            "Admin", Guid.NewGuid(), "Назначение владельца");
        db.CurrentAuditOperation = firstOperation;

        var firstResult = await _controller.SetOwner(character.Id, new SetCharacterOwnerRequest(_player.Id));
        var secondOperation = firstOperation with { OperationId = Guid.NewGuid(), Reason = "Смена владельца" };
        db.CurrentAuditOperation = secondOperation;
        var secondResult = await _controller.SetOwner(character.Id, new SetCharacterOwnerRequest(_otherPlayer.Id));

        Assert.IsType<NoContentResult>(firstResult);
        Assert.IsType<NoContentResult>(secondResult);
        var savedCharacter = await _characterRepository.GetByIdAsync(character.Id);
        Assert.Equal(_otherPlayer.Id, savedCharacter!.OwnerId);
        Assert.Null(savedCharacter.SelectedBy);
        var firstEvents = await db.CharacterAuditEvents.AsNoTracking()
            .Where(item => item.OperationId == firstOperation.OperationId).ToListAsync();
        var firstOwner = Assert.Single(firstEvents, item => item.Field == "OwnerId");
        Assert.Equal("null", firstOwner.OldValue);
        Assert.Equal(JsonSerializer.Serialize(_player.Id), firstOwner.NewValue);
        Assert.DoesNotContain(firstEvents, item => item.Field == "SelectedBy");
        var secondOwner = await db.CharacterAuditEvents.AsNoTracking()
            .SingleAsync(item => item.OperationId == secondOperation.OperationId && item.Field == "OwnerId");
        Assert.Equal(JsonSerializer.Serialize(_player.Id), secondOwner.OldValue);
        Assert.Equal(JsonSerializer.Serialize(_otherPlayer.Id), secondOwner.NewValue);
        Assert.Equal("ChangeOwner", secondOwner.Action);
        Assert.Equal(_admin.Id, secondOwner.ActorId);
    }

    /// <summary>
    /// Проверяет назначение персонажа мастеру или администратору.
    /// </summary>
    [Theory]
    [InlineData(UserRoles.Master)]
    [InlineData(UserRoles.Admin)]
    public async Task SetOwner_MasterOrAdmin_AssignsOwner(string role)
    {
        var character = new PlayerCharacter { Id = Guid.NewGuid(), Name = "Герой" };
        await _characterRepository.AddAsync(character);
        var owner = role == UserRoles.Master ? _master : _admin;

        var result = await _controller.SetOwner(character.Id, new SetCharacterOwnerRequest(owner.Id));

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(owner.Id, (await _characterRepository.GetByIdAsync(character.Id))!.OwnerId);
    }

    /// <summary>Проверяет отказ при назначении несуществующего, служебного пользователя или пользователя без роли.</summary>
    [Theory]
    [InlineData("unknown")]
    [InlineData("system")]
    [InlineData("no-role")]
    public async Task SetOwner_IneligibleUser_Returns400(string kind)
    {
        var character = new PlayerCharacter { Id = Guid.NewGuid(), Name = "Герой" };
        await _characterRepository.AddAsync(character);
        var ownerId = kind switch
        {
            "system" => (await SystemAuditActor.GetOrCreateAsync(_host.UserManager)).Id,
            "no-role" => (await _host.CreateUserAsync("no-role", "no-role@example.com", "password123")).Id,
            _ => Guid.NewGuid()
        };

        var result = await _controller.SetOwner(character.Id, new SetCharacterOwnerRequest(ownerId));

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Null((await _characterRepository.GetByIdAsync(character.Id))!.OwnerId);
    }

    /// <summary>
    /// Проверяет, что попытка назначить владельца отсутствующему персонажу возвращает 404.
    /// </summary>
    [Fact]
    public async Task SetOwner_UnknownCharacter_Returns404()
    {
        var result = await _controller.SetOwner(Guid.NewGuid(), new SetCharacterOwnerRequest(_player.Id));

        Assert.IsType<NotFoundObjectResult>(result);
    }

    /// <summary>
    /// Проверяет, что API назначения владельца защищён ролью Admin на сервере.
    /// </summary>
    [Fact]
    public void SetOwner_RequiresAdminRole()
    {
        var authorizeAttribute = typeof(AdminCharactersController).GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(authorizeAttribute);
        Assert.Equal(UserRoles.Admin, authorizeAttribute.Roles);
    }
}
