import { afterEach, expect, it, vi } from 'vitest'
import { updateCharacter } from './characters'
import { registerAuditReasonHandler } from './auditReason'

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
