import { HerbTypeEnum, hasHerbType } from '../types/enums'
import type { Herb } from '../types/models'

/** Возвращает тип зелья, которое получится из выбранной травы-основы. */
export function getBasePotionTypeLabel(herbType: number): string | null {
  if (hasHerbType(herbType, HerbTypeEnum.HealingBase)) return 'Зелье исцеления'
  if (hasHerbType(herbType, HerbTypeEnum.PoisonBase)) return 'Зелье яда'
  if (hasHerbType(herbType, HerbTypeEnum.Magic)) return 'Магическое зелье'
  return null
}

/** Название травы, обязательной как основа магических зелий. */
export const ELEMENTAL_WATER_NAME = 'Элементальная вода'

/** Базовая сложность варки. */
export const BASE_DIFFICULTY = 10

/** Проверяет, является ли трава Элементальной водой. */
export function isElementalWater(herb: Pick<Herb, 'name' | 'herbType'>): boolean {
  return hasHerbType(herb.herbType, HerbTypeEnum.Magic) &&
    herb.name.trim().toLowerCase() === ELEMENTAL_WATER_NAME.toLowerCase()
}

/** Возвращает true, если трава может быть основой зелья (магические — только Элементальная вода). */
export function canBeBase(herb: Pick<Herb, 'name' | 'herbType'>): boolean {
  return hasHerbType(herb.herbType, HerbTypeEnum.HealingBase) ||
    hasHerbType(herb.herbType, HerbTypeEnum.PoisonBase) ||
    isElementalWater(herb)
}

/** Возвращает флаг модификатора, подходящий основе, либо null. */
export function getModifierType(base: Pick<Herb, 'name' | 'herbType'>): HerbTypeEnum | null {
  if (hasHerbType(base.herbType, HerbTypeEnum.HealingBase)) return HerbTypeEnum.HealingModifier
  if (hasHerbType(base.herbType, HerbTypeEnum.PoisonBase)) return HerbTypeEnum.PoisonModifier
  if (isElementalWater(base)) return HerbTypeEnum.Magic
  return null
}

/** Возвращает максимальное число модификаторов: для магических зелий ровно один, иначе три. */
export function getMaxModifiers(base: Pick<Herb, 'name' | 'herbType'> | undefined): number {
  return base && isElementalWater(base) ? 1 : 3
}

/** Считает сложность варки: 10 плюс сложность каждого ингредиента. */
export function calculateDifficulty(herbs: Pick<Herb, 'difficulty'>[]): number {
  return BASE_DIFFICULTY + herbs.reduce((total, herb) => total + herb.difficulty, 0)
}

/** Возвращает используемый инструмент для основы: набор отравителя для ядов, иначе набор алхимика. */
export function getToolLabel(base: Pick<Herb, 'herbType'>): string {
  return hasHerbType(base.herbType, HerbTypeEnum.PoisonBase) ? 'Набор отравителя' : 'Набор алхимика'
}
