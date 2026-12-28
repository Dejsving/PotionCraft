using PotionCraft.Contracts;

namespace PotionCraft.Repository.Abstraction
{
    /// <summary>
    /// Интерфейс репозитория для работы с персонажами игроков.
    /// </summary>
    public interface IPlayerCharacterRepository
    {
        /// <summary>Получить персонажа по идентификатору.</summary>
        Task<PlayerCharacter?> GetByIdAsync(Guid id);

        /// <summary>Получить всех персонажей.</summary>
        Task<List<PlayerCharacter>> GetAllAsync();

        /// <summary>Получить персонажей, постоянно принадлежащих указанному пользователю.</summary>
        Task<List<PlayerCharacter>> GetByOwnerIdAsync(Guid ownerId);

        /// <summary>Получить персонажей игроков, назначенных указанному Мастеру.</summary>
        Task<List<PlayerCharacter>> GetByMasterIdAsync(Guid masterId);

        /// <summary>Проверить актуальное назначение игрока указанному Мастеру.</summary>
        Task<bool> IsPlayerAssignedToMasterAsync(Guid playerId, Guid masterId);

        /// <summary>Назначить персонажу указанного постоянного владельца.</summary>
        Task<bool> SetOwnerAsync(Guid characterId, Guid ownerId);

        /// <summary>Проверить, владеет ли пользователь хотя бы одним персонажем.</summary>
        Task<bool> HasOwnedCharactersAsync(Guid ownerId);

        /// <summary>Добавить нового персонажа.</summary>
        Task AddAsync(PlayerCharacter character);

        /// <summary>Обновить данные персонажа.</summary>
        Task UpdateAsync(PlayerCharacter character);

        /// <summary>Удалить персонажа по идентификатору.</summary>
        Task DeleteAsync(Guid id);

        /// <summary>
        /// Отметить персонажа как занятого указанным игроком.
        /// Автоматически освобождает предыдущего доступного персонажа этого же пользователя.
        /// Возвращает <c>true</c> при успехе, <c>false</c> если персонаж уже занят другим игроком.
        /// </summary>
        Task<bool> SelectCharacterAsync(Guid characterId, Guid playerId, bool isAdmin, bool isMaster);

        /// <summary>
        /// Освобождает персонажа, только если он занят указанным игроком.
        /// </summary>
        Task DeselectCharacterAsync(Guid characterId, Guid playerId);
    }
}
