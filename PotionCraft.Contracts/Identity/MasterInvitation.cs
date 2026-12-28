namespace PotionCraft.Contracts.Identity;

/// <summary>Одноразовое приглашение игрока к Мастеру.</summary>
public sealed class MasterInvitation
{
    /// <summary>Идентификатор приглашения.</summary>
    public Guid Id { get; set; }

    /// <summary>Идентификатор выдавшего приглашение Мастера.</summary>
    public Guid MasterId { get; set; }

    /// <summary>Мастер, выдавший приглашение.</summary>
    public ApplicationUser Master { get; set; } = null!;

    /// <summary>Проверочное значение кода, не содержащее исходный код.</summary>
    public string CodeHash { get; set; } = string.Empty;

    /// <summary>Момент истечения срока действия в тиках UTC.</summary>
    public long ExpiresAtUtcTicks { get; set; }

    /// <summary>Признак использования приглашения.</summary>
    public bool IsUsed { get; set; }
}
