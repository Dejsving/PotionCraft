import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { getErrorMessage } from '../../api/client'
import { getCharacters, setCharacterOwner } from '../../api/characters'
import { getUsers } from '../../api/users'
import type { PlayerCharacter, UserSummary } from '../../types/models'

/** Страница администратора для назначения и переназначения владельцев персонажей. */
export function AdminCharactersPage() {
  const queryClient = useQueryClient()
  const charactersQuery = useQuery({ queryKey: ['characters'], queryFn: getCharacters })
  const usersQuery = useQuery({ queryKey: ['users'], queryFn: getUsers })
  const [mutationError, setMutationError] = useState<string | null>(null)
  const ownerMutation = useMutation({
    mutationFn: ({ characterId, ownerId }: { characterId: string; ownerId: string }) =>
      setCharacterOwner(characterId, ownerId),
    onSuccess: async () => {
      setMutationError(null)
      await queryClient.invalidateQueries({ queryKey: ['characters'] })
    },
    onError: (error) => {
      setMutationError(getErrorMessage(error, 'Не удалось назначить владельца.'))
    },
  })

  const owners = usersQuery.data?.filter((user) =>
    user.roles.some((role) => ['Player', 'Master', 'Admin'].includes(role)),
  ) ?? []

  return (
    <section>
      <h1 className="mb-2 text-2xl font-bold text-slate-900">Владельцы персонажей</h1>
      <p className="mb-6 text-sm text-slate-600">
        Персонажи без владельца доступны только администраторам, пока не назначен владелец.
      </p>

      {mutationError && (
        <p role="alert" className="mb-4 rounded-md border border-rose-300 bg-rose-50 px-4 py-3 text-sm text-rose-800">
          {mutationError}
        </p>
      )}

      {(charactersQuery.isPending || usersQuery.isPending) && (
        <p role="status" className="py-8 text-center text-slate-600">Загрузка...</p>
      )}
      {(charactersQuery.isError || usersQuery.isError) && (
        <div role="alert" className="rounded-md border border-rose-300 bg-rose-50 p-4 text-rose-800">
          <p>
            Не удалось загрузить персонажей или пользователей.{' '}
            {charactersQuery.error?.message ?? usersQuery.error?.message}
          </p>
          <button
            type="button"
            className="mt-3 font-semibold underline underline-offset-2"
            onClick={() => {
              void charactersQuery.refetch()
              void usersQuery.refetch()
            }}
          >
            Повторить
          </button>
        </div>
      )}

      {charactersQuery.data && usersQuery.data && (
        <div className="overflow-x-auto rounded-md border border-slate-200 bg-white shadow-sm">
          <table className="min-w-full divide-y divide-slate-200 text-sm">
            <thead className="bg-slate-50 text-left font-semibold text-slate-700">
              <tr>
                <th className="px-4 py-3">Персонаж</th>
                <th className="px-4 py-3">Владелец</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {charactersQuery.data.map((character) => (
                <CharacterOwnerRow
                  key={character.id}
                  character={character}
                  owners={owners}
                  isUpdating={ownerMutation.isPending && ownerMutation.variables?.characterId === character.id}
                  onAssign={(ownerId) => ownerMutation.mutate({ characterId: character.id, ownerId })}
                />
              ))}
            </tbody>
          </table>
          {charactersQuery.data.length === 0 && (
            <p className="py-8 text-center text-slate-600">Персонажей пока нет.</p>
          )}
        </div>
      )}
    </section>
  )
}

interface CharacterOwnerRowProps {
  character: PlayerCharacter
  owners: UserSummary[]
  isUpdating: boolean
  onAssign: (ownerId: string) => void
}

function CharacterOwnerRow({ character, owners, isUpdating, onAssign }: CharacterOwnerRowProps) {
  const currentOwnerExists = owners.some((owner) => owner.id === character.ownerId)
  const selectedOwnerId = currentOwnerExists ? character.ownerId ?? '' : ''

  return (
    <tr>
      <td className="px-4 py-3 font-medium text-slate-900">{character.name}</td>
      <td className="px-4 py-3">
        <label htmlFor={`owner-${character.id}`} className="sr-only">
          Владелец персонажа {character.name}
        </label>
        <select
          id={`owner-${character.id}`}
          className="max-w-full rounded-md border border-slate-300 px-2 py-1 focus:border-emerald-600 focus:outline-none disabled:opacity-70"
          value={selectedOwnerId}
          disabled={isUpdating}
          onChange={(event) => {
            if (event.target.value) onAssign(event.target.value)
          }}
        >
          <option value="" disabled>
            {character.ownerId ? 'Владелец недоступен для назначения' : 'Без владельца — только Admin'}
          </option>
          {owners.map((owner) => (
            <option key={owner.id} value={owner.id}>
              {owner.userName} ({owner.email})
            </option>
          ))}
        </select>
      </td>
    </tr>
  )
}
