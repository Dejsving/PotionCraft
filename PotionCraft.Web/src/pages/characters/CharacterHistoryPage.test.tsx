import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { renderToStaticMarkup } from 'react-dom/server'
import { expect, it } from 'vitest'
import { CharacterHistory } from './CharacterHistoryPage'

it('показывает шапку и свёрнутые подробности операции с откатом', () => {
  const client = new QueryClient()
  client.setQueryData(['characterAudit', 'hero'], [{
    id: 'event', characterId: 'hero', actorId: 'actor', actorName: 'Игрок',
    accessContext: 'Owner', action: 'Update', source: 'Front', operationId: 'operation',
    reason: 'Исправление', occurredAtUtc: '2026-12-29T12:00:00Z',
    field: 'Bag.Coins', oldValue: '0', newValue: '20',
  }])

  const html = renderToStaticMarkup(
    <QueryClientProvider client={client}><CharacterHistory id="hero" /></QueryClientProvider>,
  )

  expect(html).toContain('Изменение')
  expect(html).toContain('Игрок')
  expect(html).toContain('Причина: Исправление')
  expect(html).toContain('Операция: operation')
  expect(html).toMatch(/<details class="[^"]*border-t[^"]*"><summary/)
  expect(html).not.toMatch(/<details[^>]*\sopen/)
  expect(html).toContain('Подробности изменений')
  expect(html).toContain('Bag.Coins')
  expect(html).toContain('Откатить операцию')
  client.clear()
})
