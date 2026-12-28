using PotionCraft.Repository;

namespace PotionCraft.Tests.Infrastructure;

/// <summary>Создаёт доверенный контекст для подготовки данных в тестах.</summary>
public static class TestAudit
{
    /// <summary>Создаёт отдельную тестовую операцию.</summary>
    public static CharacterAuditOperation Create()
        => new(Guid.NewGuid(), "Тест", "Admin", "Update", "Script", Guid.NewGuid(), "Подготовка теста");
}
