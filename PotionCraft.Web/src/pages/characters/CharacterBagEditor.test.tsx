import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { renderToStaticMarkup } from 'react-dom/server'
import { expect, it } from 'vitest'
import { CharacterBagEditor } from './CharacterBagEditor'

it('показывает деньги, содержимое и поиск в редакторе рюкзака', () => {
  const client = new QueryClient()
  client.setQueryData(['character-bag', 'hero'], {
    id: 'bag', coins: 123, goldCoins: 1, silverCoins: 2, copperCoins: 3,
    herbs: { herb: { herb: { id: 'herb', name: 'Мята' }, quantity: 4 } },
    potions: {}, poisons: {},
  })
  client.setQueryData(['herbs'], [{ id: 'herb', name: 'Мята' }])

  const html = renderToStaticMarkup(
    <QueryClientProvider client={client}><CharacterBagEditor characterId="hero" /></QueryClientProvider>,
  )

  expect(html).toContain('1 зм · 2 см · 3 мм')
  expect(html).toContain('Мята — 4')
  expect(html).toContain('Поиск предмета')
  expect(html).toContain('Удалить деньги')
  expect(html).toContain('Добавить предмет')
  expect(html).toContain('Яды')
  client.clear()
})
