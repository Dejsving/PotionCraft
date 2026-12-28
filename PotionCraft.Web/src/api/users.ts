import { apiClient } from './client'
import type { PlayerMasterAssignmentsResponse, UserRole, UserSummary } from '../types/models'

/** Возвращает список пользователей (только для Admin). GET /api/users */
export function getUsers(): Promise<UserSummary[]> {
  return apiClient.get<UserSummary[]>('/api/users')
}

/** Меняет роль пользователя (только для Admin). PUT /api/users/{id}/role */
export function setUserRole(id: string, role: UserRole): Promise<UserSummary> {
  return apiClient.put<UserSummary>(`/api/users/${id}/role`, { role })
}

/** Возвращает игроков и Мастеров, доступных для назначения (только для Admin). */
export function getPlayerMasterAssignments(): Promise<PlayerMasterAssignmentsResponse> {
  return apiClient.get<PlayerMasterAssignmentsResponse>('/api/users/assignments')
}

/** Назначает игроку Мастера или снимает назначение (только для Admin). */
export function setPlayerMaster(playerId: string, masterId: string | null): Promise<void> {
  return apiClient.put<void>(`/api/users/${playerId}/master`, { masterId })
}
