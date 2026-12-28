namespace PotionCraft.Repository.Abstraction;

/// <summary>Ошибка сохранения персонажа с уже занятым именем.</summary>
public sealed class DuplicateCharacterNameException : InvalidOperationException
{
    /// <summary>Создаёт ошибку для указанного имени персонажа.</summary>
    /// <param name="name">Уже занятое имя.</param>
    public DuplicateCharacterNameException(string name)
        : base($"Character with name '{name}' already exists.")
    {
    }
}
