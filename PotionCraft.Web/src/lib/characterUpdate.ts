import type { PlayerCharacter } from '../types/models'

/** Обновляет выбранного персонажа, сохраняя сумку, изменённую во время запроса. */
export function mergeUpdatedCharacter(
  active: PlayerCharacter | null,
  updated: PlayerCharacter,
  beforeRequest: PlayerCharacter | null,
): PlayerCharacter | null {
  if (active?.id !== updated.id) return active
  const bagChanged = beforeRequest?.id !== active.id || beforeRequest.bag !== active.bag
  return { ...updated, bag: bagChanged ? active.bag : updated.bag }
}
