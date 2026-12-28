import { useMutation } from '@tanstack/react-query'
import { useNavigate } from 'react-router-dom'
import { createCharacter } from '../../api/characters'
import { getErrorMessage } from '../../api/client'
import { CharacterForm } from './CharacterForm'

/** Страница создания персонажа. */
export function CreateCharacterPage() {
  const navigate = useNavigate()
  const mutation = useMutation({
    mutationFn: createCharacter,
    onSuccess: () => navigate('/characters/select'),
  })

  return (
    <section className="mx-auto max-w-2xl">
      <h1 className="mb-6 text-2xl font-bold text-slate-900">Создание персонажа</h1>
      <CharacterForm
        onSubmit={(values) => mutation.mutate(values)}
        isPending={mutation.isPending}
        submitError={mutation.error ? getErrorMessage(mutation.error, 'Ошибка при создании персонажа.') : null}
        submitLabel="Создать персонажа"
        pendingLabel="Создаём..."
      />
    </section>
  )
}
