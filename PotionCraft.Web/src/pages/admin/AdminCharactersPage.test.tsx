import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { renderToStaticMarkup } from 'react-dom/server'
import { expect, it } from 'vitest'
import { AdminCharactersPage } from './AdminCharactersPage'

it('показывает игрока, мастера и администратора как доступных владельцев', () => {
  const client = new QueryClient()
  client.setQueryData(['characters'], [{ id: 'hero', name: 'Герой', ownerId: 'master' }])
  client.setQueryData(['users'], [
    { id: 'player', userName: 'Игрок', email: 'player@example.test', roles: ['Player'] },
    { id: 'master', userName: 'Мастер', email: 'master@example.test', roles: ['Master'] },
    { id: 'admin', userName: 'Администратор', email: 'admin@example.test', roles: ['Admin'] },
    { id: 'none', userName: 'Без роли', email: 'none@example.test', roles: [] },
  ])

  const html = renderToStaticMarkup(
    <QueryClientProvider client={client}><AdminCharactersPage /></QueryClientProvider>,
  )

  expect(html).toContain('Игрок (player@example.test)')
  expect(html).toContain('Администратор (admin@example.test)')
  expect(html).toContain('<option value="master" selected="">Мастер (master@example.test)</option>')
  expect(html).not.toContain('Без роли')
  client.clear()
})
