import { afterEach, expect, it, vi } from 'vitest'
import { updateCharacter, updateCharacterBagItem } from './characters'
import { registerAuditReasonHandler } from './auditReason'
import { apiClient } from './client'

let unregister: (() => void) | undefined

afterEach(() => {
  unregister?.()
  unregister = undefined
  vi.unstubAllGlobals()
})

it('отправляет только параметры редактирования через PUT', async () => {
  const request = {
    name: 'Травник',
    intelligence: 10,
    wisdom: 14,
    proficiencyBonus: 2,
    herbalismProficiencyLevel: 2,
    herbalismToolModifier: 0,
    alchemistProficiencyLevel: 1,
    alchemistToolModifier: 0,
    poisonerProficiencyLevel: 0,
    poisonerToolModifier: 0,
  }
  const fetchMock = vi.fn().mockResolvedValue(
    new Response(JSON.stringify({ id: 'hero', ...request }), { status: 200 }),
  )
  vi.stubGlobal('fetch', fetchMock)
  unregister = registerAuditReasonHandler(async () => 'Исправление')

  await updateCharacter('hero', request)

  expect(fetchMock).toHaveBeenCalledWith(
    expect.stringContaining('/api/characters/hero'),
    expect.objectContaining({
      method: 'PUT',
      credentials: 'include',
      body: JSON.stringify(request),
      headers: expect.objectContaining({
        'X-Character-Change-Reason': encodeURIComponent('Исправление'),
        'X-Character-Channel': 'front',
      }),
    }),
  )
})

it('не отправляет изменение без причины', async () => {
  const fetchMock = vi.fn()
  vi.stubGlobal('fetch', fetchMock)
  unregister = registerAuditReasonHandler(async () => '  ')
  await expect(updateCharacter('hero', {
    name: 'Герой', intelligence: 10, wisdom: 10, proficiencyBonus: 2,
    herbalismProficiencyLevel: 0, herbalismToolModifier: 0,
    alchemistProficiencyLevel: 0, alchemistToolModifier: 0,
    poisonerProficiencyLevel: 0, poisonerToolModifier: 0,
  })).rejects.toThrow('Причина должна содержать')
  expect(fetchMock).not.toHaveBeenCalled()
})

it('отправляет изменение рюкзака с обязательной причиной', async () => {
  const fetchMock = vi.fn().mockResolvedValue(new Response(JSON.stringify({}), { status: 200 }))
  vi.stubGlobal('fetch', fetchMock)
  unregister = registerAuditReasonHandler(async () => 'Награда')
  const request = { category: 'herb' as const, itemId: 'mint', name: null, quantity: 2, isAdd: true }

  await updateCharacterBagItem('hero', request)

  expect(fetchMock).toHaveBeenCalledWith(expect.stringContaining('/api/characters/hero/bag/items'), expect.objectContaining({
    method: 'POST',
    body: JSON.stringify(request),
    headers: expect.objectContaining({ 'X-Character-Change-Reason': encodeURIComponent('Награда') }),
  }))
})

it.each([
  '/api/characters',
  '/api/characters/hero/select',
  '/api/characters/hero/deselect',
  '/api/gathering/hero',
  '/api/shop/trade',
  '/api/alchemy/brew',
])('отправляет %s без запроса причины', async (path) => {
  const fetchMock = vi.fn().mockResolvedValue(new Response(null, { status: 204 }))
  const reasonHandler = vi.fn().mockResolvedValue('Причина')
  vi.stubGlobal('fetch', fetchMock)
  unregister = registerAuditReasonHandler(reasonHandler)

  await apiClient.post(path, {})

  expect(reasonHandler).not.toHaveBeenCalled()
  expect(fetchMock).toHaveBeenCalledWith(expect.stringContaining(path), expect.objectContaining({
    headers: expect.objectContaining({ 'X-Character-Channel': 'front' }),
  }))
  const headers = fetchMock.mock.calls[0][1].headers
  expect(headers).not.toHaveProperty('X-Character-Change-Reason')
})
