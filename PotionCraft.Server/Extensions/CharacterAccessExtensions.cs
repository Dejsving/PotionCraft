using System.Security.Claims;
using PotionCraft.Contracts;
using PotionCraft.Contracts.Identity;
using PotionCraft.Repository.Abstraction;

namespace PotionCraft.Server.Extensions;

/// <summary>
/// Правила доступа пользователя к персонажу с учётом его роли и постоянного владельца.
/// </summary>
public static class CharacterAccessExtensions
{
    /// <summary>
    /// Проверяет доступ администратора, владельца или мастера к назначенному персонажу.
    /// </summary>
    /// <param name="user">Текущий пользователь запроса.</param>
    /// <param name="character">Проверяемый персонаж.</param>
    /// <param name="repository">Репозиторий для проверки актуального назначения игрока.</param>
    /// <returns><see langword="true"/>, если пользователь вправе работать с персонажем.</returns>
    public static async Task<bool> CanAccessCharacterAsync(
        this ClaimsPrincipal user, PlayerCharacter character, IPlayerCharacterRepository repository)
    {
        if (user.IsInRole(UserRoles.Admin))
            return true;

        if (user.IsInRole(UserRoles.Player))
            return user.GetUserId() is Guid userId && character.OwnerId == userId;

        return user.IsInRole(UserRoles.Master)
            && user.GetUserId() is Guid masterId
            && character.OwnerId is Guid ownerId
            && (ownerId == masterId || await repository.IsPlayerAssignedToMasterAsync(ownerId, masterId));
    }
}
