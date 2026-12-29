using Microsoft.EntityFrameworkCore;

using PotionCraft.Contracts;
using PotionCraft.Contracts.Models;
using PotionCraft.Repository.Abstraction;

namespace PotionCraft.Repository.Repositories
{
    public class PlayerCharacterRepository : IPlayerCharacterRepository
    {
        /// <summary>Старые названия результатов сбора и соответствующие названия в справочнике.</summary>
        private static readonly Dictionary<string, string> _legacyHerbNames = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Высушенная Эфедра"] = "Сушеная Эфедра",
            ["Сетопыль шляпки"] = "Светопыль шляпки"
        };

        private readonly PotionCraftDbContext _context;

        public PlayerCharacterRepository(PotionCraftDbContext context)
        {
            _context = context;
        }

        public async Task<PlayerCharacter?> GetByIdAsync(Guid id)
        {
            var character = await _context.PlayerCharacters.FirstOrDefaultAsync(character => character.Id == id);
            if (character != null && character.Bag.Herbs.Values.Any(
                    item => item.Herb != null && _legacyHerbNames.ContainsKey(item.Herb.Name)))
            {
                var catalog = await _context.Herbs.AsNoTracking().ToListAsync();
                NormalizeLegacyHerbs(character.Bag, catalog);
            }

            return character;
        }

        /// <summary>Объединяет старые результаты сбора с соответствующими травами справочника.</summary>
        private static void NormalizeLegacyHerbs(CharacterBag bag, List<Herb> catalog)
        {
            var catalogIds = catalog.Select(herb => herb.Id).ToHashSet();
            var herbs = new Dictionary<Guid, GatheringResult>(bag.Herbs);

            foreach (var (id, result) in bag.Herbs)
            {
                if (result.Herb == null || catalogIds.Contains(id)
                    || !_legacyHerbNames.TryGetValue(result.Herb.Name, out var canonicalName))
                    continue;

                var matches = catalog.Where(herb =>
                    string.Equals(herb.Name, canonicalName, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count != 1)
                    continue;

                var canonical = matches[0];
                if (herbs.TryGetValue(canonical.Id, out var existing))
                {
                    if (existing.Herb?.Id != canonical.Id)
                        continue;

                    herbs[canonical.Id] = new GatheringResult
                    {
                        Herb = canonical,
                        Quantity = checked(existing.Quantity + result.Quantity)
                    };
                }
                else
                {
                    herbs[canonical.Id] = new GatheringResult { Herb = canonical, Quantity = result.Quantity };
                }

                herbs.Remove(id);
            }

            bag.Herbs = herbs;
        }

        public async Task<List<PlayerCharacter>> GetAllAsync()
        {
            return await _context.PlayerCharacters.ToListAsync();
        }

        /// <inheritdoc />
        public async Task<List<PlayerCharacter>> GetByOwnerIdAsync(Guid ownerId)
        {
            return await _context.PlayerCharacters
                .Where(character => character.OwnerId == ownerId)
                .ToListAsync();
        }

        /// <inheritdoc />
        public async Task<List<PlayerCharacter>> GetByMasterIdAsync(Guid masterId)
        {
            return await _context.PlayerCharacters
                .Where(character => character.Owner != null && character.Owner.MasterId == masterId)
                .ToListAsync();
        }

        /// <inheritdoc />
        public async Task<bool> IsPlayerAssignedToMasterAsync(Guid playerId, Guid masterId)
        {
            return await _context.Users.AnyAsync(user => user.Id == playerId && user.MasterId == masterId);
        }

        /// <inheritdoc />
        public async Task<bool> SetOwnerAsync(Guid characterId, Guid ownerId)
        {
            var character = await _context.PlayerCharacters.FirstOrDefaultAsync(character => character.Id == characterId);
            if (character == null)
                return false;

            if (character.OwnerId != ownerId)
                character.SelectedBy = null;

            character.OwnerId = ownerId;
            await _context.SaveChangesAsync();
            return true;
        }

        /// <inheritdoc />
        public async Task<bool> HasOwnedCharactersAsync(Guid ownerId)
        {
            return await _context.PlayerCharacters.IgnoreQueryFilters().AnyAsync(character => character.OwnerId == ownerId);
        }

        public async Task AddAsync(PlayerCharacter character)
        {
            if (await _context.PlayerCharacters.IgnoreQueryFilters().AnyAsync(c => c.Name == character.Name))
            {
                throw new DuplicateCharacterNameException(character.Name);
            }

            await _context.PlayerCharacters.AddAsync(character);
            await _context.SaveChangesAsync();
        }

        public async Task UpdateAsync(PlayerCharacter character)
        {
            if (await _context.PlayerCharacters.IgnoreQueryFilters().AnyAsync(c => c.Name == character.Name && c.Id != character.Id))
            {
                throw new DuplicateCharacterNameException(character.Name);
            }

            _context.PlayerCharacters.Update(character);
            await _context.SaveChangesAsync();
        }

        public async Task DeleteAsync(Guid id)
        {
            var character = await _context.PlayerCharacters.FirstOrDefaultAsync(character => character.Id == id);
            if (character != null)
            {
                character.IsDeleted = true;
                character.SelectedBy = null;
                await _context.SaveChangesAsync();
            }
        }

        /// <summary>
        /// Атомарно помечает персонажа как выбранного указанным игроком.
        /// Если у пользователя ранее был выбран другой доступный персонаж — автоматически освобождает его.
        /// Возвращает <c>true</c>, если резервирование прошло успешно;
        /// <c>false</c>, если персонаж уже занят другим игроком.
        /// </summary>
        public async Task<bool> SelectCharacterAsync(Guid characterId, Guid playerId, bool isAdmin, bool isMaster)
        {
            var character = await _context.PlayerCharacters.FirstOrDefaultAsync(character => character.Id == characterId);
            if (character == null || (character.SelectedBy.HasValue && character.SelectedBy != playerId))
                return false;

            var previous = await _context.PlayerCharacters
                .FirstOrDefaultAsync(c => c.SelectedBy == playerId && c.Id != characterId
                    && (isAdmin || (isMaster
                        ? c.Owner != null && c.Owner.MasterId == playerId
                        : c.OwnerId == playerId)));
            if (previous != null)
                previous.SelectedBy = null;

            character.SelectedBy = playerId;
            await _context.SaveChangesAsync();
            return true;
        }

        /// <summary>
        /// Освобождает персонажа, только если он занят указанным игроком.
        /// </summary>
        public async Task DeselectCharacterAsync(Guid characterId, Guid playerId)
        {
            var character = await _context.PlayerCharacters.FirstOrDefaultAsync(character => character.Id == characterId);
            if (character != null && character.SelectedBy == playerId)
            {
                character.SelectedBy = null;
                await _context.SaveChangesAsync();
            }
        }
    }
}
