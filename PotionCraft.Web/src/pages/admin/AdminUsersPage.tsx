import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { getErrorMessage } from '../../api/client'
import { getPlayerMasterAssignments, getUsers, setPlayerMaster, setUserRole } from '../../api/users'
import { getPrimaryRole, getRoleLabel, USER_ROLES } from '../../auth/roles'
import { currentUserQueryKey, useCurrentUser } from '../../hooks/useCurrentUser'
import type { UserRole, UserSummary } from '../../types/models'

/** Страница администратора: список пользователей и смена их ролей. */
export function AdminUsersPage() {
  const queryClient = useQueryClient()
  const { data: currentUser } = useCurrentUser()
  const usersQuery = useQuery({
    queryKey: ['users'],
    queryFn: getUsers,
  })
  const assignmentsQuery = useQuery({
    queryKey: ['player-master-assignments'],
    queryFn: getPlayerMasterAssignments,
  })

  const roleMutation = useMutation({
    mutationFn: ({ id, role }: { id: string; role: UserRole }) => setUserRole(id, role),
    onSuccess: async (updatedUser) => {
      queryClient.setQueryData<UserSummary[]>(['users'], (users) =>
        users?.map((user) => (user.id === updatedUser.id ? updatedUser : user))
      )
      await queryClient.invalidateQueries({ queryKey: ['player-master-assignments'] })
      if (updatedUser.id === currentUser?.id) {
        await queryClient.invalidateQueries({ queryKey: currentUserQueryKey })
      }
    },
  })
  const assignmentMutation = useMutation({
    mutationFn: ({ playerId, masterId }: { playerId: string; masterId: string | null }) =>
      setPlayerMaster(playerId, masterId),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ['player-master-assignments'] })
    },
  })

  const mutationError = roleMutation.error
    ? getErrorMessage(roleMutation.error, 'Не удалось изменить роль пользователя.')
    : null
  const assignmentError = assignmentMutation.error
    ? getErrorMessage(assignmentMutation.error, 'Не удалось изменить назначение Мастера.')
    : null

  return (
    <section>
      <h1 className="mb-2 text-2xl font-bold text-slate-900">Пользователи</h1>
      <p className="mb-6 text-sm text-slate-600">Просмотр пользователей и назначение им ролей.</p>

      <section className="mb-8">
        <h2 className="mb-2 text-xl font-semibold text-slate-900">Игроки и Мастера</h2>
        <p className="mb-4 text-sm text-slate-600">Назначение каждого игрока одному Мастеру.</p>

        {assignmentError && (
          <p role="alert" className="mb-4 rounded-md border border-rose-300 bg-rose-50 px-4 py-3 text-sm text-rose-800">
            {assignmentError}
          </p>
        )}
        {assignmentsQuery.isPending && (
          <p role="status" className="py-6 text-center text-slate-600">Загрузка назначений...</p>
        )}
        {assignmentsQuery.isError && (
          <div role="alert" className="rounded-md border border-rose-300 bg-rose-50 p-4 text-rose-800">
            <p>Не удалось загрузить назначения. {assignmentsQuery.error.message}</p>
            <button
              type="button"
              className="mt-3 font-semibold underline underline-offset-2"
              onClick={() => void assignmentsQuery.refetch()}
            >
              Повторить
            </button>
          </div>
        )}

        {assignmentsQuery.data && (
          <div className="overflow-x-auto rounded-md border border-slate-200 bg-white shadow-sm">
            <table className="min-w-full divide-y divide-slate-200 text-sm">
              <thead className="bg-slate-50 text-left font-semibold text-slate-700">
                <tr>
                  <th className="px-4 py-3">Игрок</th>
                  <th className="px-4 py-3">Мастер</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100">
                {assignmentsQuery.data.players.map((player) => {
                  const isUpdating = assignmentMutation.isPending
                    && assignmentMutation.variables?.playerId === player.id
                  return (
                    <tr key={player.id}>
                      <td className="px-4 py-3 font-medium text-slate-900">{player.userName}</td>
                      <td className="px-4 py-3">
                        <label htmlFor={`master-${player.id}`} className="sr-only">
                          Мастер игрока {player.userName}
                        </label>
                        <select
                          id={`master-${player.id}`}
                          className="rounded-md border border-slate-300 px-2 py-1 focus:border-emerald-600 focus:outline-none disabled:opacity-70"
                          value={player.masterId ?? ''}
                          disabled={isUpdating}
                          onChange={(event) =>
                            assignmentMutation.mutate({
                              playerId: player.id,
                              masterId: event.target.value || null,
                            })
                          }
                        >
                          <option value="">Не назначен</option>
                          {assignmentsQuery.data.masters.map((master) => (
                            <option key={master.id} value={master.id}>{master.userName}</option>
                          ))}
                        </select>
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
            {assignmentsQuery.data.players.length === 0 && (
              <p className="px-4 py-5 text-sm text-slate-600">Нет учетных записей с ролью игрока.</p>
            )}
          </div>
        )}
      </section>

      {mutationError && (
        <p role="alert" className="mb-4 rounded-md border border-rose-300 bg-rose-50 px-4 py-3 text-sm text-rose-800">
          {mutationError}
        </p>
      )}

      {usersQuery.isPending && (
        <p role="status" className="py-8 text-center text-slate-600">Загрузка пользователей...</p>
      )}
      {usersQuery.isError && (
        <div role="alert" className="rounded-md border border-rose-300 bg-rose-50 p-4 text-rose-800">
          <p>Не удалось загрузить пользователей. {usersQuery.error.message}</p>
          <button
            type="button"
            className="mt-3 font-semibold underline underline-offset-2"
            onClick={() => void usersQuery.refetch()}
          >
            Повторить
          </button>
        </div>
      )}

      {usersQuery.data && (
        <div className="overflow-x-auto rounded-md border border-slate-200 bg-white shadow-sm">
          <table className="min-w-full divide-y divide-slate-200 text-sm">
            <thead className="bg-slate-50 text-left font-semibold text-slate-700">
              <tr>
                <th className="px-4 py-3">Имя пользователя</th>
                <th className="px-4 py-3">Email</th>
                <th className="px-4 py-3">Роль</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {usersQuery.data.map((user) => {
                const primaryRole = getPrimaryRole(user.roles)
                const isUpdating = roleMutation.isPending && roleMutation.variables?.id === user.id
                return (
                  <tr key={user.id}>
                    <td className="px-4 py-3 font-medium text-slate-900">
                      {user.userName}
                      {user.id === currentUser?.id && (
                        <span className="ml-2 text-xs font-medium text-blue-700">(Вы)</span>
                      )}
                    </td>
                    <td className="px-4 py-3 text-slate-700">{user.email}</td>
                    <td className="px-4 py-3">
                      <label htmlFor={`role-${user.id}`} className="sr-only">
                        Роль пользователя {user.userName}
                      </label>
                      <select
                        id={`role-${user.id}`}
                        className="rounded-md border border-slate-300 px-2 py-1 focus:border-emerald-600 focus:outline-none disabled:opacity-70"
                        value={primaryRole ?? ''}
                        disabled={isUpdating}
                        onChange={(event) =>
                          roleMutation.mutate({ id: user.id, role: event.target.value as UserRole })
                        }
                      >
                        {!primaryRole && (
                          <option value="" disabled>
                            Без роли
                          </option>
                        )}
                        {USER_ROLES.map((role) => (
                          <option key={role} value={role}>
                            {getRoleLabel(role)}
                          </option>
                        ))}
                      </select>
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}
