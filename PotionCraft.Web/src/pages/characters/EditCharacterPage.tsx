import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { deleteCharacter, getCharacters, updateCharacter } from '../../api/characters'
import { getErrorMessage } from '../../api/client'
import { canEditListedCharacter } from '../../auth/characterAccess'
import { useCurrentUser } from '../../hooks/useCurrentUser'
import { mergeUpdatedCharacter } from '../../lib/characterUpdate'
import { useSessionStore } from '../../store/sessionStore'
import type { PlayerCharacter, Tool } from '../../types/models'
import { CharacterForm, type CharacterFormValues } from './CharacterForm'
import { CharacterBagEditor } from './CharacterBagEditor'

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
  const [confirmDelete, setConfirmDelete] = useState(false)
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
  const deletion = useMutation({
    mutationFn: () => deleteCharacter(id!),
    onSuccess: async () => {
      const session = useSessionStore.getState()
      if (session.activeCharacter?.id === id) session.clearActiveCharacter()
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ['characters'] }),
        queryClient.invalidateQueries({ queryKey: ['deletedCharacters'] }),
      ])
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
    <section className="mx-auto max-w-7xl">
      <h1 className="mb-6 text-2xl font-bold text-slate-900">Редактирование персонажа</h1>
      <div className="grid items-start gap-8 lg:grid-cols-2">
        <div>
          <CharacterForm
            key={character.id}
            initialValues={characterValues(character)}
            onSubmit={(values) => mutation.mutate(values)}
            isPending={mutation.isPending || deletion.isPending}
            submitError={mutation.error ? getErrorMessage(mutation.error, 'Ошибка при сохранении персонажа.') : null}
            submitLabel="Сохранить изменения"
            pendingLabel="Сохраняем..."
          />
          <div className="mt-4 flex flex-wrap gap-4 text-sm font-semibold">
            <Link to="/characters/select" className="text-emerald-700 underline">Отмена</Link>
            <Link to={`/characters/${character.id}/audit`} className="text-emerald-700 underline">История изменений</Link>
          </div>
          <div className="mt-8 border-t pt-4">
            {!confirmDelete ? (
              <button type="button" onClick={() => setConfirmDelete(true)} className="text-sm font-semibold text-rose-700 underline">
                Удалить персонажа
              </button>
            ) : (
              <div role="alertdialog" aria-labelledby="delete-character-title" className="rounded border border-rose-300 p-4">
                <p id="delete-character-title">Вы уверены, что хотите удалить персонажа «{character.name}»?</p>
                <p className="mt-1 text-sm">Персонажа можно будет восстановить из списка удалённых.</p>
                <div className="mt-3 flex gap-3">
                  <button type="button" disabled={deletion.isPending} onClick={() => deletion.mutate()} className="rounded bg-rose-700 px-3 py-2 text-white disabled:opacity-70">Да, удалить</button>
                  <button type="button" disabled={deletion.isPending} onClick={() => setConfirmDelete(false)} className="rounded border px-3 py-2">Отмена</button>
                </div>
              </div>
            )}
            {deletion.error && <p role="alert" className="mt-2 text-rose-700">{getErrorMessage(deletion.error, 'Не удалось удалить персонажа.')}</p>}
          </div>
        </div>
        <CharacterBagEditor characterId={character.id} />
      </div>
    </section>
  )
}
