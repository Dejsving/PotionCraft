import { apiClient } from './client'
import type { Account, InvitationPreview, MasterInvitation } from '../types/models'

/** Возвращает назначенного текущему игроку Мастера. */
export function getAccount(): Promise<Account> {
  return apiClient.get<Account>('/api/account')
}

/** Меняет пароль текущего пользователя. */
export function changePassword(currentPassword: string, newPassword: string): Promise<void> {
  return apiClient.post<void>('/api/account/password', { currentPassword, newPassword })
}

/** Создаёт одноразовое приглашение от имени текущего Мастера. */
export function createMasterInvitation(): Promise<MasterInvitation> {
  return apiClient.post<MasterInvitation>('/api/account/invitations')
}

/** Проверяет код и возвращает имена Мастеров до подтверждения. */
export function previewMasterInvitation(code: string): Promise<InvitationPreview> {
  return apiClient.post<InvitationPreview>('/api/account/invitations/preview', { code })
}

/** Подтверждает подключение, если прежнее назначение не изменилось. */
export function acceptMasterInvitation(code: string, expectedCurrentMasterId: string | null): Promise<Account> {
  return apiClient.post<Account>('/api/account/invitations/accept', { code, expectedCurrentMasterId })
}
