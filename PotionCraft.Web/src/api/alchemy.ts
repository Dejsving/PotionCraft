import { apiClient } from './client'
import type {
  BrewPotionRequest,
  BrewResult,
  PotionEffectResult,
  ResolvePotionEffectRequest,
} from '../types/models'

/** Вычисляет итоговый эффект зелья по травам. POST /api/alchemy/resolve */
export function resolvePotionEffect(
  request: ResolvePotionEffectRequest
): Promise<PotionEffectResult> {
  return apiClient.post<PotionEffectResult>('/api/alchemy/resolve', request)
}

/** Варит зелье или яд из трав сумки персонажа. POST /api/alchemy/brew */
export function brewPotion(request: BrewPotionRequest): Promise<BrewResult> {
  return apiClient.post<BrewResult>('/api/alchemy/brew', request)
}
