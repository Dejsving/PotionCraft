using Microsoft.AspNetCore.Identity;
using PotionCraft.Contracts.Identity;
using Microsoft.EntityFrameworkCore;
using PotionCraft.Repository;

namespace PotionCraft.Server.Services.Identity;

/// <summary>Создаёт заблокированную учётную запись службы для автоматических операций.</summary>
public static class SystemAuditActor
{
    /// <summary>Постоянный идентификатор служебной учётной записи.</summary>
    public static readonly Guid Id = new("7fd2fe63-b6a7-4a05-8b5a-293be7aff345");

    /// <summary>Зарезервированное имя служебной учётной записи.</summary>
    private const string UserName = "potioncraft.system";

    /// <summary>Получает служебную учётную запись, проверяя невозможность входа.</summary>
    /// <param name="users">Менеджер пользователей.</param>
    /// <returns>Проверенная учётная запись службы.</returns>
    public static async Task<ApplicationUser> GetOrCreateAsync(UserManager<ApplicationUser> users)
    {
        var user = await users.FindByIdAsync(Id.ToString());
        if (user == null)
        {
            user = new ApplicationUser
            {
                Id = Id,
                UserName = UserName,
                Email = "potioncraft.system@invalid.local",
                LockoutEnabled = true,
                LockoutEnd = DateTimeOffset.MaxValue
            };
            var created = await users.CreateAsync(user);
            if (!created.Succeeded)
                throw new InvalidOperationException("Не удалось создать служебную учётную запись: "
                    + string.Join("; ", created.Errors.Select(error => error.Description)));
            var assigned = await users.AddToRoleAsync(user, UserRoles.Admin);
            if (!assigned.Succeeded)
                throw new InvalidOperationException("Не удалось назначить роль службе аудита: "
                    + string.Join("; ", assigned.Errors.Select(error => error.Description)));
        }

        var roles = await users.GetRolesAsync(user);
        if (user.UserName != UserName || user.PasswordHash != null || !user.LockoutEnabled
            || user.LockoutEnd != DateTimeOffset.MaxValue || roles.Count != 1 || roles[0] != UserRoles.Admin)
            throw new InvalidOperationException("Служебная учётная запись аудита имеет недопустимое состояние.");
        return user;
    }

    /// <summary>Атомарно освобождает выборы после запуска с записью системного события.</summary>
    /// <param name="dbContext">Контекст базы данных.</param>
    /// <param name="users">Менеджер пользователей.</param>
    public static async Task ReleaseSelectionsAsync(PotionCraftDbContext dbContext, UserManager<ApplicationUser> users)
    {
        var characters = await dbContext.PlayerCharacters
            .Where(character => character.SelectedBy != null)
            .ToListAsync();
        if (characters.Count == 0)
            return;

        await using var transaction = await dbContext.Database.BeginTransactionAsync();
        var actor = await GetOrCreateAsync(users);
        var previous = dbContext.CurrentAuditOperation;
        try
        {
            dbContext.CurrentAuditOperation = new CharacterAuditOperation(
                actor.Id, actor.UserName, "Admin", "Update", "Service",
                Guid.NewGuid(), "Освобождение выбора персонажей при запуске сервера");
            foreach (var character in characters)
                character.SelectedBy = null;
            await dbContext.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        finally
        {
            dbContext.CurrentAuditOperation = previous;
        }
    }
}
