using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PotionCraft.Contracts.Identity;
using PotionCraft.Repository;
using PotionCraft.Server.Services;

namespace PotionCraft.Server.Controllers;

/// <summary>Краткие данные удалённого персонажа.</summary>
public sealed record DeletedCharacterResponse(Guid Id, string Name);

/// <summary>Запись истории изменения одного поля персонажа.</summary>
public sealed record CharacterAuditEventResponse(
    Guid Id, Guid CharacterId, Guid ActorId, string? ActorName, string AccessContext,
    string Action, string Source, Guid OperationId, string Reason, DateTimeOffset OccurredAtUtc,
    string Field, string? OldValue, string? NewValue)
{
    /// <summary>Создаёт ответ из сохранённого события.</summary>
    public static CharacterAuditEventResponse FromEvent(CharacterAuditEvent item)
        => new(item.Id, item.CharacterId, item.ActorId, item.ActorName, item.AccessContext,
            item.Action, item.Source, item.OperationId, item.Reason, item.OccurredAtUtc,
            item.Field, item.OldValue, item.NewValue);
}

/// <summary>История и операции восстановления персонажей.</summary>
[ApiController]
[Authorize]
[Route("api/characters")]
public sealed class CharacterAuditController : ControllerBase
{
    /// <summary>Сервис защищённых операций с историей.</summary>
    private readonly ICharacterAuditService _audit;

    /// <summary>Создаёт контроллер истории персонажей.</summary>
    public CharacterAuditController(ICharacterAuditService audit) => _audit = audit;

    /// <summary>Возвращает доступных пользователю удалённых персонажей.</summary>
    [HttpGet("deleted")]
    public async Task<IActionResult> GetDeleted(CancellationToken cancellationToken)
    {
        var characters = await _audit.GetDeletedAsync(User, cancellationToken);
        return characters == null ? Forbid() : Ok(characters.Select(item => new DeletedCharacterResponse(item.Id, item.Name)));
    }

    /// <summary>Возвращает весь журнал администратору.</summary>
    [HttpGet("audit")]
    [Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> GetAll(CancellationToken cancellationToken)
    {
        var events = await _audit.GetAllAsync(User, cancellationToken);
        return events == null ? Forbid() : Ok(events.Select(CharacterAuditEventResponse.FromEvent));
    }

    /// <summary>Возвращает историю доступного персонажа, в том числе удалённого.</summary>
    [HttpGet("{id:guid}/audit")]
    public async Task<IActionResult> GetHistory(Guid id, CancellationToken cancellationToken)
    {
        var events = await _audit.GetHistoryAsync(User, id, cancellationToken);
        return events == null ? NotFound() : Ok(events.Select(CharacterAuditEventResponse.FromEvent));
    }

    /// <summary>Удаляет персонажа с сохранением данных и истории.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
        => await ExecuteAsync(() => _audit.DeleteAsync(User, id, cancellationToken));

    /// <summary>Восстанавливает удалённого персонажа.</summary>
    [HttpPost("{id:guid}/restore")]
    public async Task<IActionResult> Restore(Guid id, CancellationToken cancellationToken)
        => await ExecuteAsync(() => _audit.RestoreAsync(User, id, cancellationToken));

    /// <summary>Отменяет поддерживаемое изменение персонажа отдельной операцией.</summary>
    [HttpPost("{id:guid}/audit/{operationId:guid}/rollback")]
    public async Task<IActionResult> Rollback(Guid id, Guid operationId, CancellationToken cancellationToken)
        => await ExecuteAsync(() => _audit.RollbackAsync(User, id, operationId, cancellationToken));

    /// <summary>Преобразует результат или конфликт конкурентности в HTTP-ответ.</summary>
    private async Task<IActionResult> ExecuteAsync(Func<Task<CharacterAuditResult>> operation)
    {
        try
        {
            return await operation() switch
            {
                CharacterAuditResult.Success => NoContent(),
                CharacterAuditResult.NotFound => NotFound(),
                _ => Conflict(new { message = "Операция недоступна для текущего состояния персонажа." })
            };
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { message = "Персонаж был изменён. Обновите данные и повторите попытку." });
        }
    }
}
