import { apiClient } from './client'
import type {
  CharacterBag,
  CharacterAuditEvent,
  CoinsUpdateRequest,
  CreateCharacterRequest,
  DeletedCharacter,
  PlayerCharacter,
  UpdateCharacterRequest,
} from '../types/models'

/** Возвращает список всех персонажей. GET /api/characters */
export function getCharacters(): Promise<PlayerCharacter[]> {
  return apiClient.get<PlayerCharacter[]>('/api/characters')
}

/** Возвращает удалённых персонажей, доступных текущему пользователю. */
export function getDeletedCharacters(): Promise<DeletedCharacter[]> {
  return apiClient.get<DeletedCharacter[]>('/api/characters/deleted')
}

/** Возвращает журнал доступного персонажа. */
export function getCharacterAudit(id: string): Promise<CharacterAuditEvent[]> {
  return apiClient.get<CharacterAuditEvent[]>(`/api/characters/${id}/audit`)
}

/** Удаляет персонажа с сохранением истории. */
export function deleteCharacter(id: string): Promise<void> {
  return apiClient.delete<void>(`/api/characters/${id}`)
}

/** Восстанавливает удалённого персонажа. */
export function restoreCharacter(id: string): Promise<void> {
  return apiClient.post<void>(`/api/characters/${id}/restore`)
}

/** Отменяет поддерживаемое изменение персонажа. */
export function rollbackCharacter(id: string, operationId: string): Promise<void> {
  return apiClient.post<void>(`/api/characters/${id}/audit/${operationId}/rollback`)
}

/** Изменяет параметры доступного персонажа. PUT /api/characters/{id} */
export function updateCharacter(id: string, request: UpdateCharacterRequest): Promise<PlayerCharacter> {
  return apiClient.put<PlayerCharacter>(`/api/characters/${id}`, request)
}

/** Создаёт нового персонажа. POST /api/characters */
export function createCharacter(request: CreateCharacterRequest): Promise<PlayerCharacter> {
  return apiClient.post<PlayerCharacter>('/api/characters', request)
}

/** Назначает персонажу постоянного владельца (только Admin). PUT /api/admin/characters/{id}/owner */
export function setCharacterOwner(id: string, ownerId: string): Promise<void> {
  return apiClient.put<void>(`/api/admin/characters/${id}/owner`, { ownerId })
}

/** Выбирает персонажа для текущего пользователя (берётся из cookie). POST /api/characters/{id}/select */
export function selectCharacter(id: string): Promise<PlayerCharacter> {
  return apiClient.post<PlayerCharacter>(`/api/characters/${id}/select`)
}

/** Снимает выбор персонажа для текущего пользователя (берётся из cookie). POST /api/characters/{id}/deselect */
export function deselectCharacter(id: string): Promise<void> {
  return apiClient.post<void>(`/api/characters/${id}/deselect`)
}

/** Возвращает сумку персонажа. GET /api/characters/{id}/bag */
export function getCharacterBag(id: string): Promise<CharacterBag> {
  return apiClient.get<CharacterBag>(`/api/characters/${id}/bag`)
}

/** Изменяет количество монет в сумке персонажа. POST /api/characters/{id}/bag/coins */
export function updateCharacterCoins(
  id: string,
  request: CoinsUpdateRequest
): Promise<CharacterBag> {
  return apiClient.post<CharacterBag>(`/api/characters/${id}/bag/coins`, request)
}

/** Изменяет содержимое рюкзака персонажа. */
export function updateCharacterBagItem(
  id: string,
  request: { category: 'herb' | 'potion' | 'poison'; itemId: string | null; name: string | null; quantity: number; isAdd: boolean },
): Promise<CharacterBag> {
  return apiClient.post<CharacterBag>(`/api/characters/${id}/bag/items`, request)
}
