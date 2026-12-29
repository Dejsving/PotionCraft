using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

using PotionCraft.Contracts;
using PotionCraft.Contracts.Enums;
using PotionCraft.Contracts.Identity;
using PotionCraft.Contracts.Models;

namespace PotionCraft.Repository
{
    public class PotionCraftDbContext : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
    {
        /// <summary>Сущности, загруженные из базы или созданные в этом контексте.</summary>
        private readonly HashSet<object> _knownEntities = new(ReferenceEqualityComparer.Instance);

        public PotionCraftDbContext(DbContextOptions<PotionCraftDbContext> options)
            : base(options)
        {
            ChangeTracker.Tracked += (_, args) =>
            {
                if (args.FromQuery || args.Entry.State == EntityState.Added)
                    _knownEntities.Add(args.Entry.Entity);
                else
                    _knownEntities.Remove(args.Entry.Entity);
            };
        }

        public DbSet<PlayerCharacter> PlayerCharacters { get; set; }

        /// <summary>Журнал изменений полей персонажей.</summary>
        public DbSet<CharacterAuditEvent> CharacterAuditEvents { get; set; }

        /// <summary>Одноразовые приглашения игроков.</summary>
        public DbSet<MasterInvitation> MasterInvitations { get; set; }

        /// <summary>Доверенный контекст текущей операции либо <see langword="null"/> вне операции.</summary>
        public CharacterAuditOperation? CurrentAuditOperation { get; set; }
        
        public DbSet<Herb> Herbs { get; set; }

        /// <summary>
        /// Сохраняет изменения, предварительно обновляя токены конкурентности.
        /// </summary>
        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            var events = PrepareAuditEvents();
            try
            {
                UpdateRowVersions();
                return base.SaveChanges(acceptAllChangesOnSuccess);
            }
            catch
            {
                DetachAuditEvents(events);
                throw;
            }
        }

        /// <summary>
        /// Асинхронно сохраняет изменения, предварительно обновляя токены конкурентности.
        /// </summary>
        public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            var events = PrepareAuditEvents();
            try
            {
                UpdateRowVersions();
                return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            }
            catch
            {
                DetachAuditEvents(events);
                throw;
            }
        }

        /// <summary>Сохраняет отслеживаемые изменения персонажей вместе с событиями аудита.</summary>
        /// <param name="operation">Доверенный контекст и причина операции.</param>
        /// <param name="cancellationToken">Токен отмены.</param>
        /// <returns>Количество сохранённых записей.</returns>
        public async Task<int> SaveAuditedChangesAsync(
            CharacterAuditOperation operation, CancellationToken cancellationToken = default)
        {
            var previous = CurrentAuditOperation;
            CurrentAuditOperation = operation;
            try
            {
                return await SaveChangesAsync(cancellationToken);
            }
            finally
            {
                CurrentAuditOperation = previous;
            }
        }

        /// <summary>Проверяет контекст и добавляет события перед сохранением данных.</summary>
        private List<CharacterAuditEvent> PrepareAuditEvents()
        {
            ChangeTracker.DetectChanges();
            if (ChangeTracker.Entries<CharacterAuditEvent>().Any(entry => entry.State != EntityState.Unchanged))
                throw new InvalidOperationException("Непосредственное изменение журнала аудита запрещено.");
            if (ChangeTracker.Entries<PlayerCharacter>().Any(entry => entry.State == EntityState.Deleted))
                throw new InvalidOperationException("Физическое удаление персонажа запрещено; используйте мягкое удаление.");

            var hasChanges = ChangeTracker.Entries().Any(entry =>
                entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                && (entry.Entity is PlayerCharacter || entry.Metadata.FindOwnership()?.PrincipalEntityType.ClrType == typeof(PlayerCharacter)));
            if (!hasChanges)
                return [];

            if (ChangeTracker.Entries().Any(entry =>
                entry.State is EntityState.Modified or EntityState.Deleted
                && (entry.Entity is PlayerCharacter || entry.Metadata.FindOwnership()?.PrincipalEntityType.ClrType == typeof(PlayerCharacter))
                && !_knownEntities.Contains(entry.Entity)))
                throw new InvalidOperationException("Перед изменением персонаж должен быть загружен в текущем контексте.");

            var operation = CurrentAuditOperation;
            if (operation == null || operation.ActorId == Guid.Empty || operation.OperationId == Guid.Empty
                || string.IsNullOrWhiteSpace(operation.Reason) || operation.Reason.Trim().Length > 500
                || operation.AccessContext is not ("Admin" or "Master" or "Owner")
                || operation.Action is not ("Create" or "Update" or "Delete" or "Restore" or "ChangeOwner" or "Rollback")
                || operation.Source is not ("Api" or "Front" or "Admin" or "Script" or "Migration" or "Service"))
                throw new ArgumentException("Контекст аудита или причина операции недопустимы.", nameof(CurrentAuditOperation));

            var events = CreateAuditEvents(operation);
            CharacterAuditEvents.AddRange(events);
            return events;
        }

        /// <summary>Убирает несохранённые события из контекста после ошибки сохранения.</summary>
        private void DetachAuditEvents(IEnumerable<CharacterAuditEvent> events)
        {
            foreach (var auditEvent in events)
                Entry(auditEvent).State = EntityState.Detached;
        }

        /// <summary>Создаёт независимые JSON-снимки изменённых свойств персонажа и его объектов.</summary>
        private List<CharacterAuditEvent> CreateAuditEvents(CharacterAuditOperation operation)
        {
            var result = new List<CharacterAuditEvent>();
            var occurredAt = DateTimeOffset.UtcNow;
            foreach (var entry in ChangeTracker.Entries().Where(entry =>
                entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                var ownership = entry.Metadata.FindOwnership();
                var isCharacter = entry.Entity is PlayerCharacter;
                if (!isCharacter && (ownership == null || ownership.PrincipalEntityType.ClrType != typeof(PlayerCharacter)))
                    continue;

                var characterId = isCharacter
                    ? ((PlayerCharacter)entry.Entity).Id
                    : (Guid)entry.Property(ownership!.Properties[0].Name).CurrentValue!;
                var prefix = isCharacter ? "" : ownership!.PrincipalToDependent!.Name + ".";
                foreach (var property in entry.Properties)
                {
                    if (property.Metadata.IsShadowProperty() || property.Metadata.IsPrimaryKey()
                        || (isCharacter && property.Metadata.Name is nameof(PlayerCharacter.RowVersion) or nameof(PlayerCharacter.SelectedBy)))
                        continue;

                    var oldValue = entry.State == EntityState.Added ? null : SerializeAuditValue(property.OriginalValue);
                    var newValue = entry.State == EntityState.Deleted ? null : SerializeAuditValue(property.CurrentValue);
                    if (entry.State == EntityState.Modified && oldValue == newValue)
                        continue;

                    result.Add(new CharacterAuditEvent
                    {
                        Id = Guid.NewGuid(),
                        CharacterId = characterId,
                        ActorId = operation.ActorId,
                        ActorName = operation.ActorName,
                        AccessContext = operation.AccessContext,
                        Action = operation.Action,
                        Source = operation.Source,
                        OperationId = operation.OperationId,
                        Reason = operation.Reason.Trim(),
                        OccurredAtUtc = occurredAt,
                        Field = prefix + property.Metadata.Name,
                        OldValue = oldValue,
                        NewValue = newValue
                    });
                }
            }
            return result;
        }

        /// <summary>Сериализует значение поля в неизменяемый снимок.</summary>
        private static string SerializeAuditValue(object? value)
            => JsonSerializer.Serialize(value, value?.GetType() ?? typeof(object));

        /// <summary>
        /// Обновляет RowVersion для добавленных и изменённых сущностей PlayerCharacter.
        /// Необходимо для SQLite, который не поддерживает автоматический rowversion.
        /// </summary>
        private void UpdateRowVersions()
        {
            var changedOwners = ChangeTracker.Entries()
                .Where(entry => entry.Metadata.FindOwnership()?.PrincipalEntityType.ClrType == typeof(PlayerCharacter)
                    && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                .Select(entry => (Guid)entry.Property(entry.Metadata.FindOwnership()!.Properties[0].Name).CurrentValue!)
                .ToHashSet();
            foreach (var entry in ChangeTracker.Entries<PlayerCharacter>().Where(entry =>
                entry.State is EntityState.Modified or EntityState.Added || changedOwners.Contains(entry.Entity.Id)))
            {
                entry.Entity.RowVersion = Guid.NewGuid().ToByteArray();
                if (entry.State != EntityState.Added)
                    entry.Property(character => character.RowVersion).IsModified = true;
            }
        }

        /// <summary>
        /// Создаёт ValueComparer для словаря Dictionary&lt;Guid, TValue&gt; на основе JSON-сериализации.
        /// </summary>
        private static ValueComparer<Dictionary<Guid, TValue>> CreateDictionaryComparer<TValue>(JsonSerializerOptions jsonOptions)
        {
            return new ValueComparer<Dictionary<Guid, TValue>>(
                (c1, c2) => JsonSerializer.Serialize(c1, jsonOptions) == JsonSerializer.Serialize(c2, jsonOptions),
                c => JsonSerializer.Serialize(c, jsonOptions).GetHashCode(),
                c => JsonSerializer.Deserialize<Dictionary<Guid, TValue>>(
                    JsonSerializer.Serialize(c, jsonOptions), jsonOptions)!);
        }

        /// <summary>
        /// Настраивает модель данных, включая таблицы ASP.NET Core Identity и сущности приложения.
        /// </summary>
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            var jsonOptions = new JsonSerializerOptions();

            modelBuilder.Entity<CharacterAuditEvent>()
                .HasIndex(item => new { item.CharacterId, item.OperationId });

            modelBuilder.Entity<MasterInvitation>()
                .HasIndex(invitation => invitation.CodeHash)
                .IsUnique();

            modelBuilder.Entity<MasterInvitation>()
                .HasOne(invitation => invitation.Master)
                .WithMany()
                .HasForeignKey(invitation => invitation.MasterId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<PlayerCharacter>()
                .HasIndex(pc => pc.Name)
                .IsUnique();

            modelBuilder.Entity<PlayerCharacter>()
                .HasQueryFilter(character => !character.IsDeleted);

            modelBuilder.Entity<PlayerCharacter>()
                .Property(pc => pc.RowVersion)
                .IsConcurrencyToken();

            modelBuilder.Entity<PlayerCharacter>()
                .HasOne(pc => pc.Owner)
                .WithMany(user => user.OwnedCharacters)
                .HasForeignKey(pc => pc.OwnerId)
                .OnDelete(DeleteBehavior.ClientNoAction);

            modelBuilder.Entity<ApplicationUser>()
                .HasOne(user => user.Master)
                .WithMany(master => master.Players)
                .HasForeignKey(user => user.MasterId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<PlayerCharacter>()
                .OwnsOne(pc => pc.AlchemistTool);

            modelBuilder.Entity<PlayerCharacter>()
                .OwnsOne(pc => pc.HerbalismTool);

            modelBuilder.Entity<PlayerCharacter>()
                .OwnsOne(pc => pc.PoisonerTool);

            var herbsComparer = CreateDictionaryComparer<GatheringResult>(jsonOptions);
            var potionBagComparer = CreateDictionaryComparer<PotionBagItem>(jsonOptions);

            modelBuilder.Entity<PlayerCharacter>()
                .OwnsOne(pc => pc.Bag, bag =>
                {
                    bag.Property(b => b.Herbs)
                        .HasConversion(
                            v => JsonSerializer.Serialize(v, jsonOptions),
                            v => JsonSerializer.Deserialize<Dictionary<Guid, GatheringResult>>(v, jsonOptions) ?? new Dictionary<Guid, GatheringResult>())
                        .Metadata.SetValueComparer(herbsComparer);

                    bag.Property(b => b.Potions)
                        .HasConversion(
                            v => JsonSerializer.Serialize(v, jsonOptions),
                            v => JsonSerializer.Deserialize<Dictionary<Guid, PotionBagItem>>(v, jsonOptions) ?? new Dictionary<Guid, PotionBagItem>())
                        .Metadata.SetValueComparer(potionBagComparer);

                    bag.Property(b => b.Poisons)
                        .HasConversion(
                            v => JsonSerializer.Serialize(v, jsonOptions),
                            v => JsonSerializer.Deserialize<Dictionary<Guid, PotionBagItem>>(v, jsonOptions) ?? new Dictionary<Guid, PotionBagItem>())
                        .Metadata.SetValueComparer(potionBagComparer);
                });

            modelBuilder.Entity<Herb>()
                .Property(h => h.Habitats)
                .HasConversion(
                    v => JsonSerializer.Serialize(v, jsonOptions),
                    v => JsonSerializer.Deserialize<Dictionary<TerrainEnum, int>>(v, jsonOptions) as IReadOnlyDictionary<TerrainEnum, int> ?? new Dictionary<TerrainEnum, int>());

            var damageTypesComparer = new ValueComparer<IReadOnlyList<DamageTypeEnum>?>(
                (c1, c2) => JsonSerializer.Serialize(c1, jsonOptions) == JsonSerializer.Serialize(c2, jsonOptions),
                c => c == null ? 0 : JsonSerializer.Serialize(c, jsonOptions).GetHashCode(),
                c => c == null ? null : JsonSerializer.Deserialize<List<DamageTypeEnum>>(JsonSerializer.Serialize(c, jsonOptions), jsonOptions));

            modelBuilder.Entity<Herb>()
                .Property(h => h.ReplacementDamageTypes)
                .HasConversion(
                    v => v == null ? null : JsonSerializer.Serialize(v, jsonOptions),
                    v => v == null ? null : JsonSerializer.Deserialize<List<DamageTypeEnum>>(v, jsonOptions))
                .Metadata.SetValueComparer(damageTypesComparer);
        }
    }
}

