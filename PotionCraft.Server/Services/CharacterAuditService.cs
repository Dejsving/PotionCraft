using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PotionCraft.Contracts;
using PotionCraft.Contracts.Identity;
using PotionCraft.Repository;
using PotionCraft.Repository.Abstraction;
using PotionCraft.Server.Extensions;

namespace PotionCraft.Server.Services;

/// <summary>Результат операции над историей персонажа.</summary>
public enum CharacterAuditResult
{
    /// <summary>Операция выполнена.</summary>
    Success,
    /// <summary>Персонаж или операция недоступны.</summary>
    NotFound,
    /// <summary>Текущее состояние не позволяет выполнить операцию.</summary>
    Conflict
}

/// <summary>Защищённые операции с историей персонажей.</summary>
public interface ICharacterAuditService
{
    /// <summary>Возвращает удалённых персонажей, доступных пользователю.</summary>
    Task<IReadOnlyList<PlayerCharacter>?> GetDeletedAsync(ClaimsPrincipal user, CancellationToken cancellationToken);
    /// <summary>Возвращает историю доступного персонажа, включая удалённого.</summary>
    Task<IReadOnlyList<CharacterAuditEvent>?> GetHistoryAsync(ClaimsPrincipal user, Guid characterId, CancellationToken cancellationToken);
    /// <summary>Возвращает весь журнал администратору.</summary>
    Task<IReadOnlyList<CharacterAuditEvent>?> GetAllAsync(ClaimsPrincipal user, CancellationToken cancellationToken);
    /// <summary>Мягко удаляет доступного персонажа.</summary>
    Task<CharacterAuditResult> DeleteAsync(ClaimsPrincipal user, Guid characterId, CancellationToken cancellationToken);
    /// <summary>Восстанавливает доступного персонажа.</summary>
    Task<CharacterAuditResult> RestoreAsync(ClaimsPrincipal user, Guid characterId, CancellationToken cancellationToken);
    /// <summary>Отменяет поддерживаемое изменение доступного персонажа.</summary>
    Task<CharacterAuditResult> RollbackAsync(ClaimsPrincipal user, Guid characterId, Guid operationId, CancellationToken cancellationToken);
}

/// <summary>Обеспечивает авторизацию, удаление, восстановление и откат персонажей.</summary>
public sealed class CharacterAuditService : ICharacterAuditService
{
    /// <summary>Контекст данных.</summary>
    private readonly PotionCraftDbContext _dbContext;
    /// <summary>Репозиторий правил доступа.</summary>
    private readonly IPlayerCharacterRepository _characters;
    /// <summary>Менеджер учётных записей.</summary>
    private readonly UserManager<ApplicationUser> _users;

    /// <summary>Создаёт сервис истории персонажей.</summary>
    public CharacterAuditService(PotionCraftDbContext dbContext, IPlayerCharacterRepository characters, UserManager<ApplicationUser> users)
    {
        _dbContext = dbContext;
        _characters = characters;
        _users = users;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PlayerCharacter>?> GetDeletedAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var access = await GetAccessAsync(user);
        var actorId = user.GetUserId();
        if (access == null || actorId == null)
            return null;
        var query = _dbContext.PlayerCharacters.IgnoreQueryFilters().AsNoTracking()
            .Where(character => character.IsDeleted);
        if (access == "Owner")
            query = query.Where(character => character.OwnerId == actorId);
        else if (access == "Master")
            query = query.Where(character => character.OwnerId == actorId
                || (character.Owner != null && character.Owner.MasterId == actorId));
        return await query.OrderBy(character => character.Name).ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CharacterAuditEvent>?> GetHistoryAsync(ClaimsPrincipal user, Guid characterId, CancellationToken cancellationToken)
    {
        if (await GetAccessibleCharacterAsync(user, characterId, cancellationToken) == null)
            return null;
        var events = await _dbContext.CharacterAuditEvents.AsNoTracking()
            .Where(item => item.CharacterId == characterId && item.Field != nameof(PlayerCharacter.SelectedBy))
            .ToListAsync(cancellationToken);
        return events.OrderByDescending(item => item.OccurredAtUtc).ThenBy(item => item.Id).ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CharacterAuditEvent>?> GetAllAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        if (await GetAccessAsync(user) != "Admin")
            return null;
        var events = await _dbContext.CharacterAuditEvents.AsNoTracking()
            .Where(item => item.Field != nameof(PlayerCharacter.SelectedBy)).ToListAsync(cancellationToken);
        return events.OrderByDescending(item => item.OccurredAtUtc).ThenBy(item => item.Id).ToList();
    }

    /// <inheritdoc />
    public async Task<CharacterAuditResult> DeleteAsync(ClaimsPrincipal user, Guid characterId, CancellationToken cancellationToken)
    {
        var character = await GetAccessibleCharacterAsync(user, characterId, cancellationToken);
        if (character == null)
            return CharacterAuditResult.NotFound;
        if (character.IsDeleted)
            return CharacterAuditResult.Conflict;
        character.IsDeleted = true;
        character.SelectedBy = null;
        await _dbContext.SaveChangesAsync(cancellationToken);
        return CharacterAuditResult.Success;
    }

    /// <inheritdoc />
    public async Task<CharacterAuditResult> RestoreAsync(ClaimsPrincipal user, Guid characterId, CancellationToken cancellationToken)
    {
        var character = await GetAccessibleCharacterAsync(user, characterId, cancellationToken);
        if (character == null)
            return CharacterAuditResult.NotFound;
        if (!character.IsDeleted)
            return CharacterAuditResult.Conflict;
        character.IsDeleted = false;
        await _dbContext.SaveChangesAsync(cancellationToken);
        return CharacterAuditResult.Success;
    }

    /// <inheritdoc />
    public async Task<CharacterAuditResult> RollbackAsync(ClaimsPrincipal user, Guid characterId, Guid operationId, CancellationToken cancellationToken)
    {
        var character = await GetAccessibleCharacterAsync(user, characterId, cancellationToken);
        if (character == null)
            return CharacterAuditResult.NotFound;
        if (character.IsDeleted)
            return CharacterAuditResult.Conflict;
        var events = await _dbContext.CharacterAuditEvents.AsNoTracking()
            .Where(item => item.CharacterId == characterId && item.OperationId == operationId
                && item.Field != nameof(PlayerCharacter.SelectedBy))
            .ToListAsync(cancellationToken);
        if (events.Count == 0)
            return CharacterAuditResult.NotFound;
        if (events.Any(item => item.Action != "Update")
            || events.Select(item => item.Field).Distinct().Count() != events.Count)
            return CharacterAuditResult.Conflict;

        var changes = new List<(object Target, PropertyInfo Property, object? Value)>();
        foreach (var item in events)
        {
            var (target, property) = ResolveRollbackProperty(character, item.Field);
            if (target == null || property == null || item.OldValue == null || item.NewValue == null)
                return CharacterAuditResult.Conflict;
            var current = property.GetValue(target);
            if (JsonSerializer.Serialize(current, current?.GetType() ?? typeof(object)) != item.NewValue)
                return CharacterAuditResult.Conflict;
            var oldValue = JsonSerializer.Deserialize(item.OldValue, property.PropertyType);
            changes.Add((target, property, oldValue));
        }

        foreach (var (target, property, value) in changes)
            property.SetValue(target, value);
        try
        {
            await _characters.UpdateAsync(character);
        }
        catch (DuplicateCharacterNameException)
        {
            return CharacterAuditResult.Conflict;
        }
        catch (DbUpdateConcurrencyException)
        {
            return CharacterAuditResult.Conflict;
        }
        return CharacterAuditResult.Success;
    }

    /// <summary>Возвращает текущий проверенный контекст доступа пользователя.</summary>
    private async Task<string?> GetAccessAsync(ClaimsPrincipal principal)
    {
        var id = principal.GetUserId();
        var user = id.HasValue ? await _users.FindByIdAsync(id.Value.ToString()) : null;
        if (user == null)
            return null;
        var roles = await _users.GetRolesAsync(user);
        if (principal.IsInRole(UserRoles.Admin) && roles.Contains(UserRoles.Admin))
            return "Admin";
        if (principal.IsInRole(UserRoles.Player) && roles.Contains(UserRoles.Player))
            return "Owner";
        if (principal.IsInRole(UserRoles.Master) && roles.Contains(UserRoles.Master))
            return "Master";
        return null;
    }

    /// <summary>Проверяет доступ к персонажу по актуальному владельцу и назначению Мастера.</summary>
    private async Task<PlayerCharacter?> GetAccessibleCharacterAsync(ClaimsPrincipal user, Guid characterId, CancellationToken cancellationToken)
    {
        var access = await GetAccessAsync(user);
        var actorId = user.GetUserId();
        if (access == null || actorId == null)
            return null;
        var character = await _dbContext.PlayerCharacters.IgnoreQueryFilters()
            .FirstOrDefaultAsync(item => item.Id == characterId, cancellationToken);
        if (character == null)
            return null;
        if (access == "Admin" || (access == "Owner" && character.OwnerId == actorId)
            || (access == "Master" && character.OwnerId is Guid ownerId
                && (ownerId == actorId || await _characters.IsPlayerAssignedToMasterAsync(ownerId, actorId.Value))))
            return character;
        return null;
    }

    /// <summary>Определяет разрешённое для отката поле по снимку аудита.</summary>
    private static (object? Target, PropertyInfo? Property) ResolveRollbackProperty(PlayerCharacter character, string field)
    {
        var parts = field.Split('.');
        if (parts.Length == 1 && parts[0] is "Name" or "Intelligence" or "Wisdom" or "ProficiencyBonus")
            return (character, typeof(PlayerCharacter).GetProperty(parts[0]));
        if (parts.Length != 2)
            return (null, null);
        object? target = parts[0] switch
        {
            "Bag" => character.Bag,
            "AlchemistTool" => character.AlchemistTool,
            "HerbalismTool" => character.HerbalismTool,
            "PoisonerTool" => character.PoisonerTool,
            _ => null
        };
        var allowed = parts[0] == "Bag"
            ? parts[1] is "Coins" or "Herbs" or "Potions" or "Poisons"
            : parts[1] is "Modifier" or "Proficiency" or "Expertise";
        return target != null && allowed ? (target, target.GetType().GetProperty(parts[1])) : (null, null);
    }
}
