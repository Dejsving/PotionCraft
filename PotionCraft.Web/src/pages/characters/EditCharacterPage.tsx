import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { getCharacters, updateCharacter } from '../../api/characters'
import { getErrorMessage } from '../../api/client'
import { canEditListedCharacter } from '../../auth/characterAccess'
import { useCurrentUser } from '../../hooks/useCurrentUser'
import { mergeUpdatedCharacter } from '../../lib/characterUpdate'
import { useSessionStore } from '../../store/sessionStore'
import type { PlayerCharacter, Tool } from '../../types/models'
import { CharacterForm, type CharacterFormValues } from './CharacterForm'

/** Преобразует сохранённое владение инструментом в уровень формы. */
function proficiencyLevel(tool: Tool): 0 | 1 | 2 {
  return tool.expertise ? 2 : tool.proficiency ? 1 : 0
}

/** Подготавливает разрешённые параметры персонажа для редактирования. */
function characterValues(character: PlayerCharacter): CharacterFormValues {
  return {
    name: character.name,
    intelligence: character.intelligence,
    wisdom: character.wisdom,
    proficiencyBonus: character.proficiencyBonus,
    herbalismProficiencyLevel: proficiencyLevel(character.herbalismTool),
    herbalismToolModifier: character.herbalismTool.modifier,
    alchemistProficiencyLevel: proficiencyLevel(character.alchemistTool),
    alchemistToolModifier: character.alchemistTool.modifier,
    poisonerProficiencyLevel: proficiencyLevel(character.poisonerTool),
    poisonerToolModifier: character.poisonerTool.modifier,
  }
}

/** Страница редактирования доступного персонажа. */
export function EditCharacterPage() {
  const { id } = useParams()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const currentUser = useCurrentUser()
  const characters = useQuery({
    queryKey: ['characters'],
    queryFn: getCharacters,
    refetchOnMount: 'always',
    refetchOnWindowFocus: false,
    refetchOnReconnect: false,
  })
  const mutation = useMutation({
    mutationFn: (values: CharacterFormValues) => updateCharacter(id!, values),
    onMutate: () => useSessionStore.getState().activeCharacter,
    onSuccess: (updated, _values, beforeRequest) => {
      const { activeCharacter, setActiveCharacter } = useSessionStore.getState()
      if (activeCharacter?.id === updated.id) {
        setActiveCharacter(mergeUpdatedCharacter(activeCharacter, updated, beforeRequest ?? null))
      }
      queryClient.setQueryData<PlayerCharacter[]>(['characters'], (current) =>
        current?.map((character) => character.id === updated.id ? updated : character),
      )
      void queryClient.invalidateQueries({ queryKey: ['characters'] })
      void queryClient.invalidateQueries({ queryKey: ['characterBag', updated.id] })
      void queryClient.invalidateQueries({ queryKey: ['character-bag', updated.id] })
      navigate('/characters/select')
    },
  })

  if (currentUser.isPending || characters.isPending || characters.isFetching)
    return <p role="status">Загрузка персонажа...</p>

  if (currentUser.isError || characters.isError)
    return <p role="alert">Не удалось загрузить персонажа. Попробуйте обновить страницу.</p>

  const character = characters.data.find((item) => item.id.toLowerCase() === id?.toLowerCase())
  if (!character || !canEditListedCharacter(currentUser.data, character))
    return <p role="alert">Персонаж не найден.</p>

  return (
    <section className="mx-auto max-w-2xl">
      <h1 className="mb-6 text-2xl font-bold text-slate-900">Редактирование персонажа</h1>
      <CharacterForm
        key={character.id}
        initialValues={characterValues(character)}
        onSubmit={(values) => mutation.mutate(values)}
        isPending={mutation.isPending}
        submitError={mutation.error ? getErrorMessage(mutation.error, 'Ошибка при сохранении персонажа.') : null}
        submitLabel="Сохранить изменения"
        pendingLabel="Сохраняем..."
      />
      <Link to="/characters/select" className="mt-4 inline-block text-sm font-semibold text-emerald-700 underline">
        Отмена
      </Link>
    </section>
  )
}
