using Microsoft.AspNetCore.Identity;
using System.Text.Json.Serialization;

namespace PotionCraft.Contracts.Identity;

/// <summary>
/// Пользователь приложения с идентификатором типа <see cref="Guid"/>.
/// </summary>
public class ApplicationUser : IdentityUser<Guid>
{
    /// <summary>
    /// Идентификатор Мастера, назначенного этому игроку, или <see langword="null"/>, если назначения нет.
    /// </summary>
    [JsonIgnore]
    public Guid? MasterId { get; set; }

    /// <summary>
    /// Мастер, назначенный этому игроку.
    /// </summary>
    [JsonIgnore]
    public ApplicationUser? Master { get; set; }

    /// <summary>
    /// Игроки, назначенные этому Мастеру.
    /// </summary>
    [JsonIgnore]
    public ICollection<ApplicationUser> Players { get; set; } = new List<ApplicationUser>();

    /// <summary>
    /// Персонажи, постоянно принадлежащие этому пользователю.
    /// </summary>
    [JsonIgnore]
    public ICollection<PlayerCharacter> OwnedCharacters { get; set; } = new List<PlayerCharacter>();

    /// <summary>Хэш действующего кода подтверждения почты (SHA-256 от идентификатора пользователя и кода) или <c>null</c>, если кода нет.</summary>
    public string? EmailConfirmationCodeHash { get; set; }

    /// <summary>Момент истечения срока действия кода подтверждения почты (UTC) или <c>null</c>, если кода нет.</summary>
    public DateTimeOffset? EmailConfirmationCodeExpiresAt { get; set; }

    /// <summary>Момент последней отправки кода подтверждения почты (UTC) или <c>null</c>, если код ещё не отправлялся.</summary>
    public DateTimeOffset? EmailConfirmationCodeSentAt { get; set; }

    /// <summary>Количество неверных попыток ввода текущего кода подтверждения почты.</summary>
    public int EmailConfirmationAttempts { get; set; }
}
