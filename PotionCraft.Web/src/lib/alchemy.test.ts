import { describe, expect, it } from 'vitest'
import { calculateDifficulty, canBeBase, getBasePotionTypeLabel, getMaxModifiers, getModifierType, getToolLabel } from './alchemy'
import { HerbTypeEnum } from '../types/enums'

describe('base potion type label', () => {
  it('identifies a healing potion base', () => {
    expect(getBasePotionTypeLabel(HerbTypeEnum.HealingBase)).toBe('Зелье исцеления')
  })

  it('identifies a poison base', () => {
    expect(getBasePotionTypeLabel(HerbTypeEnum.PoisonBase)).toBe('Зелье яда')
  })

  it('identifies a magic potion base', () => {
    expect(getBasePotionTypeLabel(HerbTypeEnum.Magic)).toBe('Магическое зелье')
  })

  it('returns null for herbs that cannot be potion bases', () => {
    expect(getBasePotionTypeLabel(HerbTypeEnum.HealingModifier)).toBeNull()
  })
})

describe('brewing rules', () => {
  const water = { name: 'Элементальная вода', herbType: HerbTypeEnum.Magic }
  const otherMagic = { name: 'Гибискус', herbType: HerbTypeEnum.Magic }

  it('allows only elemental water as a magic base', () => {
    expect(canBeBase(water)).toBe(true)
    expect(canBeBase(otherMagic)).toBe(false)
  })

  it('limits a magic potion to one modifier', () => {
    expect(getMaxModifiers(water)).toBe(1)
    expect(getMaxModifiers({ name: 'Шалфей', herbType: HerbTypeEnum.HealingBase })).toBe(3)
  })

  it('selects the modifier type and tool by base', () => {
    const poison = { name: 'Паслён', herbType: HerbTypeEnum.PoisonBase }
    expect(getModifierType(poison)).toBe(HerbTypeEnum.PoisonModifier)
    expect(getToolLabel(poison)).toBe('Набор отравителя')
    expect(getToolLabel(water)).toBe('Набор алхимика')
  })

  it('sums difficulty on top of the base value', () => {
    expect(calculateDifficulty([{ difficulty: 2 }, { difficulty: 3 }])).toBe(15)
  })
})
