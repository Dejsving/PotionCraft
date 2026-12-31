namespace PotionCraft.Server.Services.Alchemy;

/// <summary>
/// Настройки алхимии сервера (секция <c>Alchemy</c> в конфигурации).
/// </summary>
public sealed class AlchemyOptions
{
    /// <summary>Имя секции конфигурации.</summary>
    public const string SectionName = "Alchemy";

    /// <summary>Количество применений одного флакона яда.</summary>
    public int PoisonCharges { get; set; } = 3;
}
