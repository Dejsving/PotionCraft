namespace PotionCraft.Repository;

/// <summary>Доверенный контекст операции изменения персонажа.</summary>
/// <param name="ActorId">Идентификатор пользователя.</param>
/// <param name="ActorName">Снимок имени пользователя.</param>
/// <param name="AccessContext">Контекст Admin, Master или Owner.</param>
/// <param name="Action">Тип действия.</param>
/// <param name="Source">Источник операции.</param>
/// <param name="OperationId">Идентификатор операции.</param>
/// <param name="Reason">Обязательная причина операции.</param>
public sealed record CharacterAuditOperation(
    Guid ActorId,
    string? ActorName,
    string AccessContext,
    string Action,
    string Source,
    Guid OperationId,
    string Reason);
