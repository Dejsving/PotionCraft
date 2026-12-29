using System.Security.Claims;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using System.Text.Json;
using System.Text;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using PotionCraft.Contracts;
using PotionCraft.Contracts.Identity;
using PotionCraft.Contracts.Models;
using PotionCraft.Server.Controllers;
using PotionCraft.Repository.Abstraction;

namespace PotionCraft.Tests.Api;

/// <summary>
/// Тесты для CharactersController (select/deselect).
/// </summary>
public class CharactersControllerTests
{
    /// <summary>Макет репозитория персонажей.</summary>
    private readonly Mock<IPlayerCharacterRepository> _mockRepo;

    /// <summary>Тестируемый контроллер.</summary>
    private readonly CharactersController _controller;

    /// <summary>Идентификатор текущего пользователя, от имени которого выполняются запросы.</summary>
    private readonly Guid _playerId = Guid.NewGuid();

    /// <summary>
    /// Инициализирует тестовое окружение.
    /// </summary>
    public CharactersControllerTests()
    {
        _mockRepo = new Mock<IPlayerCharacterRepository>();
        _controller = new CharactersController(_mockRepo.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [
                            new Claim(ClaimTypes.NameIdentifier, _playerId.ToString()),
                            new Claim(ClaimTypes.Role, UserRoles.Player)
                        ], "test"))
                }
            }
        };
    }

    // ─── Select ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Проверяет, что Select возвращает 200 OK с персонажем при успешном резервировании.
    /// </summary>
    [Fact]
    public async Task Select_SuccessfulReservation_Returns200WithCharacter()
    {
        var id = Guid.NewGuid();
        var playerId = _playerId;
        var character = new PlayerCharacter { Id = id, Name = "Герой", OwnerId = playerId, SelectedBy = playerId };
        _mockRepo.Setup(r => r.GetByIdAsync(id)).ReturnsAsync(character);
        _mockRepo.Setup(r => r.SelectCharacterAsync(id, playerId, false, false)).ReturnsAsync(true);

        var result = await _controller.Select(id);

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.Equal(character, okResult.Value);
    }

    /// <summary>
    /// Проверяет, что Select возвращает 409 Conflict, когда персонаж уже занят другим игроком.
    /// </summary>
    [Fact]
    public async Task Select_CharacterAlreadyTakenByOther_Returns409Conflict()
    {
        var id = Guid.NewGuid();
        var playerId = _playerId;
        _mockRepo.Setup(r => r.GetByIdAsync(id))
            .ReturnsAsync(new PlayerCharacter { Id = id, Name = "Герой", OwnerId = playerId });
        _mockRepo.Setup(r => r.SelectCharacterAsync(id, playerId, false, false)).ReturnsAsync(false);

        var result = await _controller.Select(id);

        Assert.IsType<ConflictObjectResult>(result);
    }

    /// <summary>
    /// Проверяет, что GetByIdAsync проверяет владение до попытки временного выбора.
    /// </summary>
    [Fact]
    public async Task Select_CharacterAlreadyTaken_DoesNotCallGetById()
    {
        var id = Guid.NewGuid();
        var playerId = _playerId;
        _mockRepo.Setup(r => r.GetByIdAsync(id))
            .ReturnsAsync(new PlayerCharacter { Id = id, Name = "Герой", OwnerId = playerId });
        _mockRepo.Setup(r => r.SelectCharacterAsync(id, playerId, false, false)).ReturnsAsync(false);

        await _controller.Select(id);

        _mockRepo.Verify(r => r.GetByIdAsync(id), Times.Once);
    }

    // ─── Deselect ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Проверяет, что Deselect возвращает 200 OK и вызывает DeselectCharacterAsync с правильным playerId.
    /// </summary>
    [Fact]
    public async Task Deselect_ValidRequest_Returns200AndCallsRepository()
    {
        var id = Guid.NewGuid();
        var playerId = _playerId;
        _mockRepo.Setup(r => r.GetByIdAsync(id))
            .ReturnsAsync(new PlayerCharacter { Id = id, Name = "Герой", OwnerId = playerId });
        _mockRepo.Setup(r => r.DeselectCharacterAsync(id, playerId)).Returns(Task.CompletedTask);

        var result = await _controller.Deselect(id);

        Assert.IsType<OkResult>(result);
        _mockRepo.Verify(r => r.DeselectCharacterAsync(id, playerId), Times.Once);
    }

    /// <summary>
    /// Проверяет, что Select возвращает 401, если идентификатор пользователя отсутствует в запросе.
    /// </summary>
    [Fact]
    public async Task Select_NoUserIdClaim_Returns401AndDoesNotCallRepository()
    {
        _controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

        var result = await _controller.Select(Guid.NewGuid());

        Assert.IsType<UnauthorizedObjectResult>(result);
        _mockRepo.Verify(r => r.SelectCharacterAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<bool>()), Times.Never);
    }

    /// <summary>
    /// Проверяет, что Select передаёт в репозиторий идентификатор текущего пользователя из claim.
    /// </summary>
    [Fact]
    public async Task Select_UsesCurrentUserIdFromClaims()
    {
        var id = Guid.NewGuid();
        _mockRepo.Setup(r => r.GetByIdAsync(id))
            .ReturnsAsync(new PlayerCharacter { Id = id, Name = "Герой", OwnerId = _playerId });
        _mockRepo.Setup(r => r.SelectCharacterAsync(id, _playerId, false, false)).ReturnsAsync(false);

        await _controller.Select(id);

        _mockRepo.Verify(r => r.SelectCharacterAsync(id, _playerId, false, false), Times.Once);
    }

    // ─── GetBag ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Проверяет, что GetBag возвращает 200 OK с содержимым сумки для существующего персонажа.
    /// </summary>
    [Fact]
    public async Task GetBag_ExistingCharacter_Returns200WithBag()
    {
        var id = Guid.NewGuid();
        var character = new PlayerCharacter { Id = id, Name = "Герой", OwnerId = _playerId };

        _mockRepo.Setup(r => r.GetByIdAsync(id)).ReturnsAsync(character);

        var result = await _controller.GetBag(id);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var bag = Assert.IsType<CharacterBag>(okResult.Value);
        Assert.NotNull(bag);
        Assert.Empty(bag.Herbs);
        Assert.Empty(bag.Potions);
        Assert.Empty(bag.Poisons);
    }

    /// <summary>
    /// Проверяет, что GetBag возвращает 404 NotFound для несуществующего персонажа.
    /// </summary>
    [Fact]
    public async Task GetBag_NonExistingCharacter_Returns404()
    {
        var id = Guid.NewGuid();

        _mockRepo.Setup(r => r.GetByIdAsync(id)).ReturnsAsync((PlayerCharacter?)null);

        var result = await _controller.GetBag(id);

        Assert.IsType<NotFoundObjectResult>(result);
    }

    /// <summary>
    /// Проверяет, что GetBag возвращает сумку с травами, если они есть.
    /// </summary>
    [Fact]
    public async Task GetBag_CharacterWithHerbs_ReturnsBagWithHerbs()
    {
        var id = Guid.NewGuid();
        var herb = new Herb { Id = Guid.NewGuid(), Name = "Тысячелистник" };
        var character = new PlayerCharacter { Id = id, Name = "Герой", OwnerId = _playerId };
        character.Bag.Herbs.Add(herb.Id, new GatheringResult { Herb = herb, Quantity = 5 });

        _mockRepo.Setup(r => r.GetByIdAsync(id)).ReturnsAsync(character);

        var result = await _controller.GetBag(id);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var bag = Assert.IsType<CharacterBag>(okResult.Value);
        Assert.Single(bag.Herbs);
        Assert.Equal(5, bag.Herbs[herb.Id].Quantity);
    }

    /// <summary>
    /// Проверяет, что игрок не может выбрать персонажа без владельца или с другим владельцем.
    /// </summary>
    [Fact]
    public async Task Select_CharacterNotOwnedByCurrentPlayer_Returns404()
    {
        var id = Guid.NewGuid();
        _mockRepo.Setup(r => r.GetByIdAsync(id))
            .ReturnsAsync(new PlayerCharacter { Id = id, Name = "Чужой персонаж" });

        var result = await _controller.Select(id);

        Assert.IsType<NotFoundObjectResult>(result);
        _mockRepo.Verify(r => r.SelectCharacterAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<bool>()), Times.Never);
    }

    /// <summary>
    /// Проверяет, что создание назначает текущего игрока владельцем и игнорирует переданный OwnerId.
    /// </summary>
    [Fact]
    public async Task Create_ClientSuppliedOwnerId_IsIgnoredAndCurrentPlayerBecomesOwner()
    {
        var spoofedOwnerId = Guid.NewGuid();
        var json = $$"""
            {
              "name": "Герой",
              "intelligence": 10,
              "wisdom": 12,
              "proficiencyBonus": 2,
              "herbalismProficiencyLevel": 0,
              "herbalismToolModifier": 0,
              "alchemistProficiencyLevel": 0,
              "alchemistToolModifier": 0,
              "poisonerProficiencyLevel": 0,
              "poisonerToolModifier": 0,
              "ownerId": "{{spoofedOwnerId}}"
            }
            """;
        var request = JsonSerializer.Deserialize<CreateCharacterRequest>(
            json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        var result = await _controller.Create(request);

        Assert.IsType<OkObjectResult>(result);
        _mockRepo.Verify(
            repository => repository.AddAsync(It.Is<PlayerCharacter>(character => character.OwnerId == _playerId)),
            Times.Once);
        Assert.DoesNotContain(
            typeof(CreateCharacterRequest).GetProperties(),
            property => property.Name == "OwnerId");
    }

    /// <summary>
    /// Проверяет, что создавать персонажей могут игрок, мастер и администратор.
    /// </summary>
    [Fact]
    public void Create_RequiresSupportedRole()
    {
        var authorizeAttribute = typeof(CharactersController)
            .GetMethod(nameof(CharactersController.Create))!
            .GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(authorizeAttribute);
        Assert.Equal(new[] { UserRoles.Player, UserRoles.Master, UserRoles.Admin },
            authorizeAttribute.Roles!.Split(','));
    }

    /// <summary>Создаёт корректный запрос с граничными значениями параметров.</summary>
    private static UpdateCharacterRequest ValidUpdate()
        => new("Герой", 0, 100, 2, 0, -3, 1, 0, 2, 3);

    /// <summary>Проверяет отказ при пропусках и недопустимых значениях без изменения персонажа.</summary>
    [Theory]
    [InlineData("empty-name")]
    [InlineData("long-name")]
    [InlineData("intelligence-low")]
    [InlineData("intelligence-high")]
    [InlineData("wisdom-missing")]
    [InlineData("wisdom-high")]
    [InlineData("bonus-low")]
    [InlineData("bonus-high")]
    [InlineData("herbalism-level")]
    [InlineData("alchemist-level")]
    [InlineData("poisoner-level")]
    [InlineData("herbalism-modifier")]
    [InlineData("alchemist-modifier")]
    [InlineData("poisoner-modifier")]
    public async Task Update_InvalidValues_Returns400WithoutChanges(string invalid)
    {
        var character = new PlayerCharacter { Id = Guid.NewGuid(), OwnerId = _playerId, Name = "Исходное имя" };
        _mockRepo.Setup(repository => repository.GetByIdAsync(character.Id)).ReturnsAsync(character);
        var valid = ValidUpdate();
        var request = invalid switch
        {
            "empty-name" => valid with { Name = "  " },
            "long-name" => valid with { Name = new string('a', 101) },
            "intelligence-low" => valid with { Intelligence = -1 },
            "intelligence-high" => valid with { Intelligence = 101 },
            "wisdom-missing" => valid with { Wisdom = null },
            "wisdom-high" => valid with { Wisdom = 101 },
            "bonus-low" => valid with { ProficiencyBonus = 1 },
            "bonus-high" => valid with { ProficiencyBonus = 7 },
            "herbalism-level" => valid with { HerbalismProficiencyLevel = -1 },
            "alchemist-level" => valid with { AlchemistProficiencyLevel = 3 },
            "poisoner-level" => valid with { PoisonerProficiencyLevel = null },
            "herbalism-modifier" => valid with { HerbalismToolModifier = -4 },
            "alchemist-modifier" => valid with { AlchemistToolModifier = 4 },
            _ => valid with { PoisonerToolModifier = null }
        };

        Assert.IsType<BadRequestObjectResult>(await _controller.Update(character.Id, request));
        Assert.Equal("Исходное имя", character.Name);
        _mockRepo.Verify(repository => repository.UpdateAsync(It.IsAny<PlayerCharacter>()), Times.Never);
    }

    /// <summary>Проверяет, что DTO отвергает защищённые поля, а не использует их при обновлении.</summary>
    [Theory]
    [InlineData("ownerId")]
    [InlineData("selectedBy")]
    [InlineData("id")]
    [InlineData("rowVersion")]
    [InlineData("bag")]
    [InlineData("userId")]
    [InlineData("masterId")]
    [InlineData("role")]
    public void UpdateRequest_ProtectedField_IsRejected(string field)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var validJson = JsonSerializer.Serialize(ValidUpdate(), options);
        var json = validJson[..^1] + $",\"{field}\":null" + "}";

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<UpdateCharacterRequest>(json, options));
    }

    /// <summary>Проверяет, что неизвестные ошибки сохранения не маскируются как ошибки имени.</summary>
    [Fact]
    public async Task Update_UnexpectedRepositoryError_IsPropagated()
    {
        var character = new PlayerCharacter { Id = Guid.NewGuid(), OwnerId = _playerId };
        _mockRepo.Setup(repository => repository.GetByIdAsync(character.Id)).ReturnsAsync(character);
        _mockRepo.Setup(repository => repository.UpdateAsync(character)).ThrowsAsync(new InvalidOperationException("Ошибка БД"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _controller.Update(character.Id, ValidUpdate()));
    }

    /// <summary>Проверяет явный отказ при конкурентном изменении персонажа.</summary>
    [Fact]
    public async Task Update_ConcurrentChange_ReturnsConflict()
    {
        var character = new PlayerCharacter { Id = Guid.NewGuid(), OwnerId = _playerId };
        _mockRepo.Setup(repository => repository.GetByIdAsync(character.Id)).ReturnsAsync(character);
        _mockRepo.Setup(repository => repository.UpdateAsync(character)).ThrowsAsync(new DbUpdateConcurrencyException());

        Assert.IsType<ConflictObjectResult>(await _controller.Update(character.Id, ValidUpdate()));
    }

    /// <summary>Проверяет реальную обработку JSON: системные поля отклоняются до вызова контроллера.</summary>
    [Fact]
    public async Task UpdateHttp_ProtectedField_Returns400WithoutSaving()
    {
        var character = new PlayerCharacter { Id = Guid.NewGuid(), OwnerId = _playerId };
        _mockRepo.Setup(repository => repository.GetByIdAsync(character.Id)).ReturnsAsync(character);
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(_mockRepo.Object);
        builder.Services.AddControllers().AddApplicationPart(typeof(CharactersController).Assembly);
        builder.Services.AddAuthorization();
        await using var app = builder.Build();
        app.Use(async (context, next) =>
        {
            context.User = _controller.User;
            await next();
        });
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var validJson = JsonSerializer.Serialize(ValidUpdate(), options);
        var invalidJson = validJson[..^1] + ",\"ownerId\":null}";

        using var invalidResponse = await client.PutAsync(
            $"api/characters/{character.Id}", new StringContent(invalidJson, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, invalidResponse.StatusCode);
        _mockRepo.Verify(repository => repository.UpdateAsync(It.IsAny<PlayerCharacter>()), Times.Never);

        using var validResponse = await client.PutAsJsonAsync($"api/characters/{character.Id}", ValidUpdate());
        Assert.Equal(HttpStatusCode.OK, validResponse.StatusCode);
        _mockRepo.Verify(repository => repository.UpdateAsync(character), Times.Once);
    }
}

