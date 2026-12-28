import { describe, expect, it } from 'vitest'
import type { PlayerCharacter } from '../types/models'
import { mergeUpdatedCharacter } from './characterUpdate'

describe('mergeUpdatedCharacter', () => {
  it('обновляет параметры и сумку выбранного персонажа из ответа', () => {
    const active = { id: 'one', name: 'Старое', bag: { coins: 25 } } as PlayerCharacter
    const updated = { id: 'one', name: 'Новое', bag: { coins: 10 } } as PlayerCharacter

    expect(mergeUpdatedCharacter(active, updated, active)).toEqual(updated)
  })

  it('сохраняет локальную сумку, изменённую во время запроса', () => {
    const before = { id: 'one', name: 'Старое', bag: { coins: 10 } } as PlayerCharacter
    const active = { ...before, bag: { coins: 25 } } as PlayerCharacter
    const updated = { ...before, name: 'Новое' }

    expect(mergeUpdatedCharacter(active, updated, before)).toEqual({ ...updated, bag: active.bag })
  })

  it('не заменяет другого выбранного персонажа и не выбирает персонажа автоматически', () => {
    const active = { id: 'other' } as PlayerCharacter
    const updated = { id: 'one' } as PlayerCharacter

    expect(mergeUpdatedCharacter(active, updated, active)).toBe(active)
    expect(mergeUpdatedCharacter(null, updated, null)).toBeNull()
  })
})
