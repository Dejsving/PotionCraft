import type { CurrentUser, PlayerCharacter } from '../types/models'

/** Определяет видимость редактирования для персонажа из серверного списка доступных. */
export function canEditListedCharacter(
  user: Pick<CurrentUser, 'id' | 'roles'> | null | undefined,
  character: Pick<PlayerCharacter, 'ownerId'>,
): boolean {
  if (!user) return false
  if (user.roles.includes('Admin')) return true
  if (user.roles.includes('Player')) {
    return character.ownerId?.toLowerCase() === user.id.toLowerCase()
  }
  return user.roles.includes('Master') && character.ownerId !== null
}
