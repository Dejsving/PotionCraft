namespace PotionCraft.Repository;

/// <summary>Неизменяемая запись об одном изменённом поле персонажа.</summary>
public sealed class CharacterAuditEvent
{
    /// <summary>Идентификатор записи.</summary>
    public Guid Id { get; set; }
    /// <summary>Идентификатор персонажа без внешнего ключа на удаляемую строку.</summary>
    public Guid CharacterId { get; set; }
    /// <summary>Идентификатор пользователя, выполнившего операцию.</summary>
    public Guid ActorId { get; set; }
    /// <summary>Снимок отображаемого имени пользователя.</summary>
    public string? ActorName { get; set; }
    /// <summary>Проверенный контекст доступа.</summary>
    public required string AccessContext { get; set; }
    /// <summary>Тип операции.</summary>
    public required string Action { get; set; }
    /// <summary>Источник операции.</summary>
    public required string Source { get; set; }
    /// <summary>Идентификатор операции.</summary>
    public Guid OperationId { get; set; }
    /// <summary>Причина операции.</summary>
    public required string Reason { get; set; }
    /// <summary>Время операции в UTC.</summary>
    public DateTimeOffset OccurredAtUtc { get; set; }
    /// <summary>Путь к полю персонажа или принадлежащего объекта.</summary>
    public required string Field { get; set; }
    /// <summary>Снимок прежнего значения в формате JSON.</summary>
    public string? OldValue { get; set; }
    /// <summary>Снимок нового значения в формате JSON.</summary>
    public string? NewValue { get; set; }
}
