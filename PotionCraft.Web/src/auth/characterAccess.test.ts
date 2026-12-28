import { describe, expect, it } from 'vitest'
import { canEditListedCharacter } from './characterAccess'

describe('редактирование персонажа из серверного списка', () => {
  const owned = { ownerId: 'PLAYER' }
  const unowned = { ownerId: null }

  it('показывает игроку редактирование только собственного персонажа', () => {
    const player = { id: 'player', roles: ['Player'] }
    expect(canEditListedCharacter(player, owned)).toBe(true)
    expect(canEditListedCharacter(player, { ownerId: 'other' })).toBe(false)
    expect(canEditListedCharacter(player, unowned)).toBe(false)
  })

  it('разрешает мастеру редактировать персонажей из его серверного списка', () => {
    const master = { id: 'master', roles: ['Master'] }
    expect(canEditListedCharacter(master, owned)).toBe(true)
    expect(canEditListedCharacter(master, unowned)).toBe(false)
  })

  it('сохраняет доступ администратора и приоритет проверки игрока при нескольких ролях', () => {
    expect(canEditListedCharacter({ id: 'admin', roles: ['Admin'] }, unowned)).toBe(true)
    expect(canEditListedCharacter({ id: 'other', roles: ['Player', 'Master'] }, owned)).toBe(false)
    expect(canEditListedCharacter(null, owned)).toBe(false)
  })
})
