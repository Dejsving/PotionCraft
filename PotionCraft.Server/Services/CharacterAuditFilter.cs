using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Identity;
using PotionCraft.Contracts.Identity;
using PotionCraft.Repository;
using PotionCraft.Server.Extensions;

namespace PotionCraft.Server.Services;

/// <summary>Создаёт доверенный контекст аудита для операций изменения персонажей.</summary>
public sealed class CharacterAuditFilter : IAsyncActionFilter
{
    /// <summary>Контекст текущей транзакции.</summary>
    private readonly PotionCraftDbContext _dbContext;

    /// <summary>Менеджер проверенных учётных записей.</summary>
    private readonly UserManager<ApplicationUser> _users;

    /// <summary>Создаёт фильтр аудита.</summary>
    /// <param name="dbContext">Контекст базы текущего запроса.</param>
    /// <param name="users">Менеджер пользователей.</param>
    public CharacterAuditFilter(PotionCraftDbContext dbContext, UserManager<ApplicationUser> users)
    {
        _dbContext = dbContext;
        _users = users;
    }

    /// <summary>Проверяет причину и устанавливает контекст перед выполнением действия.</summary>
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.ActionDescriptor is not ControllerActionDescriptor descriptor
            || !IsCharacterWrite(descriptor.ControllerName, descriptor.ActionName))
        {
            await next();
            return;
        }

        var user = context.HttpContext.User;
        var actorId = user.GetUserId();
        var actor = actorId.HasValue ? await _users.FindByIdAsync(actorId.Value.ToString()) : null;
        if (actor == null)
        {
            context.Result = new UnauthorizedResult();
            return;
        }

        var roles = await _users.GetRolesAsync(actor);
        var access = user.IsInRole(UserRoles.Admin) && roles.Contains(UserRoles.Admin) ? "Admin"
            : user.IsInRole(UserRoles.Player) && roles.Contains(UserRoles.Player) ? "Owner"
            : user.IsInRole(UserRoles.Master) && roles.Contains(UserRoles.Master) ? "Master" : null;
        if (access == null || (user.IsInRole(UserRoles.Admin) && access != "Admin")
            || (user.IsInRole(UserRoles.Player) && !roles.Contains(UserRoles.Player))
            || (user.IsInRole(UserRoles.Master) && !roles.Contains(UserRoles.Master)))
        {
            context.Result = new ForbidResult();
            return;
        }

        var request = context.HttpContext.Request;
        var reason = (descriptor.ControllerName, descriptor.ActionName) switch
        {
            ("Characters", "Create") => "Создание персонажа",
            ("Characters", "Select" or "Deselect") => "Выбор персонажа",
            ("Gathering", "Gather") => "Сбор трав",
            ("Shop", "ExecuteTrade") => "Купля/продажа",
            ("AlchemyBrew", "Brew") => "Варка зелья",
            _ => null
        };
        if (reason == null)
        {
            if (!request.Headers.TryGetValue("X-Character-Change-Reason", out var reasonHeader)
                || reasonHeader.Count != 1 || reasonHeader[0] == null)
            {
                context.Result = new BadRequestObjectResult(new { message = "Укажите причину изменения персонажа." });
                return;
            }

            reason = Uri.UnescapeDataString(reasonHeader[0]!).Trim();
            if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500)
            {
                context.Result = new BadRequestObjectResult(new { message = "Причина должна содержать от 1 до 500 символов." });
                return;
            }
        }

        var channel = request.Headers["X-Character-Channel"].ToString();
        var source = channel switch
        {
            "" => "Api",
            "front" => "Front",
            "admin" => "Admin",
            _ => null
        };
        if (source == null)
        {
            context.Result = new BadRequestObjectResult(new { message = "Неизвестная метка канала." });
            return;
        }

        var action = (descriptor.ControllerName, descriptor.ActionName) switch
        {
            ("Characters", "Create") => "Create",
            ("AdminCharacters", "SetOwner") => "ChangeOwner",
            ("CharacterAudit", "Delete") => "Delete",
            ("CharacterAudit", "Restore") => "Restore",
            ("CharacterAudit", "Rollback") => "Rollback",
            _ => "Update"
        };
        _dbContext.CurrentAuditOperation = new CharacterAuditOperation(
            actor.Id, actor.UserName, access, action, source, Guid.NewGuid(), reason);
        try
        {
            await next();
        }
        finally
        {
            _dbContext.CurrentAuditOperation = null;
        }
    }

    /// <summary>Определяет действия, которые могут изменить состояние персонажа.</summary>
    private static bool IsCharacterWrite(string controller, string action)
        => (controller, action) switch
        {
            ("Characters", "Create" or "Update" or "Select" or "Deselect" or "UpdateCoins") => true,
            ("CharacterBag", "UpdateItem") => true,
            ("AdminCharacters", "SetOwner") => true,
            ("CharacterAudit", "Delete" or "Restore" or "Rollback") => true,
            ("Gathering", "Gather") => true,
            ("AlchemyBrew", "Brew") => true,
            ("Shop", "ExecuteTrade") => true,
            ("Users", "SetPlayerMaster" or "SetRole") => true,
            _ => false
        };
}
