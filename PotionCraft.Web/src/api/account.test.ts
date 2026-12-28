import { afterEach, expect, it, vi } from 'vitest'
import { acceptMasterInvitation, changePassword, createMasterInvitation, previewMasterInvitation } from './account'

afterEach(() => vi.unstubAllGlobals())

it('получает одноразовый код и показывает Мастера перед подтверждением', async () => {
  const fetchMock = vi.fn()
    .mockResolvedValueOnce(new Response(JSON.stringify({ code: 'ABC123', expiresAtUtc: '2027-01-01T00:00:00Z' }), { status: 200 }))
    .mockResolvedValueOnce(new Response(JSON.stringify({ masterName: 'Мастер', currentMasterId: null, currentMasterName: null }), { status: 200 }))
  vi.stubGlobal('fetch', fetchMock)

  expect((await createMasterInvitation()).code).toBe('ABC123')
  expect((await previewMasterInvitation('ABC123')).masterName).toBe('Мастер')
  expect(fetchMock).toHaveBeenLastCalledWith(expect.stringContaining('/api/account/invitations/preview'),
    expect.objectContaining({ method: 'POST', body: JSON.stringify({ code: 'ABC123' }) }))
})

it('передаёт ожидаемое прежнее назначение при подтверждении', async () => {
  const fetchMock = vi.fn().mockResolvedValue(new Response(JSON.stringify({ masterId: 'new', masterName: 'Мастер' }), { status: 200 }))
  vi.stubGlobal('fetch', fetchMock)

  await acceptMasterInvitation('ABC123', 'previous')
  expect(fetchMock).toHaveBeenCalledWith(expect.stringContaining('/api/account/invitations/accept'),
    expect.objectContaining({ method: 'POST', body: JSON.stringify({ code: 'ABC123', expectedCurrentMasterId: 'previous' }) }))
})

it('передаёт текущий и новый пароль только в запросе смены пароля', async () => {
  const fetchMock = vi.fn().mockResolvedValue(new Response(null, { status: 204 }))
  vi.stubGlobal('fetch', fetchMock)

  await changePassword('oldpassword', 'newpassword')
  expect(fetchMock).toHaveBeenCalledWith(expect.stringContaining('/api/account/password'),
    expect.objectContaining({ method: 'POST', body: JSON.stringify({ currentPassword: 'oldpassword', newPassword: 'newpassword' }) }))
})
