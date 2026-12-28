using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using PotionCraft.Contracts.Identity;
using PotionCraft.Contracts;
using PotionCraft.Repository;
using PotionCraft.Server.Services;
using PotionCraft.Tests.Infrastructure;
using System.Text.Json;

namespace PotionCraft.Tests.Api;

/// <summary>Проверяет получение контекста аудита из проверенной учётной записи.</summary>
public sealed class CharacterAuditFilterTests
{
    /// <summary>Проверяет серверные actor и идентификатор при разных метках канала.</summary>
    [Theory]
    [InlineData("", "Api")]
    [InlineData("front", "Front")]
    [InlineData("admin", "Admin")]
    public async Task Filter_BuildsTrustedContext(string channel, string expectedSource)
    {
        using var host = new IdentityTestHost();
        var user = await host.CreateUserAsync("owner", "owner@example.test", "password", UserRoles.Player);
        var db = host.Services.GetRequiredService<PotionCraftDbContext>();
        var character = new PlayerCharacter { Id = Guid.NewGuid(), OwnerId = user.Id, Name = "Герой" };
        db.PlayerCharacters.Add(character);
        await db.SaveChangesAsync();
        db.CurrentAuditOperation = null;
        var filter = new CharacterAuditFilter(db, host.UserManager);
        var request = CreateAction(host, user.Id, UserRoles.Player);
        request.HttpContext.Request.Headers["X-Character-Change-Reason"] = Uri.EscapeDataString(" Исправление ");
        request.HttpContext.Request.Headers["X-Character-Channel"] = channel;
        request.HttpContext.Request.Headers["X-Actor-Id"] = Guid.NewGuid().ToString();
        var forgedOperation = Guid.NewGuid();
        request.HttpContext.Request.Headers["X-Request-Id"] = forgedOperation.ToString();
        CharacterAuditOperation? captured = null;
        await filter.OnActionExecutionAsync(request, async () =>
        {
            captured = db.CurrentAuditOperation;
            character.Name = "Исправленный герой";
            await db.SaveChangesAsync();
            return new ActionExecutedContext(request, [], new object());
        });
        Assert.NotNull(captured);
        Assert.Equal(user.Id, captured.ActorId);
        Assert.Equal("owner", captured.ActorName);
        Assert.Equal("Owner", captured.AccessContext);
        Assert.Equal(expectedSource, captured.Source);
        Assert.Equal("Исправление", captured.Reason);
        Assert.NotEqual(Guid.Empty, captured.OperationId);
        Assert.NotEqual(forgedOperation, captured.OperationId);
        Assert.Null(db.CurrentAuditOperation);
        var saved = Assert.Single(db.CharacterAuditEvents.Where(item => item.OperationId == captured.OperationId));
        Assert.Equal(expectedSource, saved.Source);
        Assert.Equal(user.Id, saved.ActorId);
        Assert.Equal("Герой", JsonSerializer.Deserialize<string>(saved.OldValue!));
        Assert.Equal("Исправленный герой", JsonSerializer.Deserialize<string>(saved.NewValue!));
    }

    /// <summary>Проверяет отклонение пустой причины и произвольной метки канала.</summary>
    [Theory]
    [InlineData("", "front")]
    [InlineData("%20%20", "front")]
    [InlineData("reason", "database")]
    public async Task Filter_RejectsInvalidReasonOrChannel(string reason, string channel)
    {
        using var host = new IdentityTestHost();
        var user = await host.CreateUserAsync("owner", "owner@example.test", "password", UserRoles.Player);
        var db = host.Services.GetRequiredService<PotionCraftDbContext>();
        var filter = new CharacterAuditFilter(db, host.UserManager);
        var request = CreateAction(host, user.Id, UserRoles.Player);
        request.HttpContext.Request.Headers["X-Character-Change-Reason"] = reason;
        request.HttpContext.Request.Headers["X-Character-Channel"] = channel;
        var invoked = false;
        await filter.OnActionExecutionAsync(request, () =>
        {
            invoked = true;
            return Task.FromResult(new ActionExecutedContext(request, [], new object()));
        });
        Assert.False(invoked);
        Assert.IsType<BadRequestObjectResult>(request.Result);
    }

    /// <summary>Проверяет отклонение роли, отсутствующей в базе данных.</summary>
    [Fact]
    public async Task Filter_RejectsForgedOrRevokedRole()
    {
        using var host = new IdentityTestHost();
        var user = await host.CreateUserAsync("owner", "owner@example.test", "password", UserRoles.Player);
        var db = host.Services.GetRequiredService<PotionCraftDbContext>();
        var filter = new CharacterAuditFilter(db, host.UserManager);
        var request = CreateAction(host, user.Id, UserRoles.Admin);
        request.HttpContext.Request.Headers["X-Character-Change-Reason"] = "reason";
        await filter.OnActionExecutionAsync(request, () =>
            Task.FromResult(new ActionExecutedContext(request, [], new object())));
        Assert.IsType<ForbidResult>(request.Result);
    }

    /// <summary>Создаёт контекст действия редактирования персонажа.</summary>
    private static ActionExecutingContext CreateAction(IdentityTestHost host, Guid actorId, string role)
    {
        var http = host.CreateHttpContext(IdentityTestHost.CreatePrincipal(actorId, role));
        var descriptor = new ControllerActionDescriptor { ControllerName = "Characters", ActionName = "Update" };
        var action = new ActionContext(http, new RouteData(), descriptor);
        return new ActionExecutingContext(action, [], new Dictionary<string, object?>(), new object());
    }
}
