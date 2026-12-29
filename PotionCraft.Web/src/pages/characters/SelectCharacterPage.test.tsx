import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { renderToStaticMarkup } from 'react-dom/server'
import { MemoryRouter } from 'react-router-dom'
import { expect, it } from 'vitest'
import { SelectCharacterPage } from './SelectCharacterPage'

it.each(['Player', 'Master', 'Admin'])('показывает создание персонажа для роли %s', (role) => {
  const client = new QueryClient()
  client.setQueryData(['auth', 'me'], { id: 'user', userName: 'Пользователь', email: '', roles: [role] })
  client.setQueryData(['characters'], [])
  client.setQueryData(['deletedCharacters'], [])

  const html = renderToStaticMarkup(
    <QueryClientProvider client={client}>
      <MemoryRouter><SelectCharacterPage /></MemoryRouter>
    </QueryClientProvider>,
  )

  expect(html).toContain('href="/characters/create"')
  expect(html).toContain('Создать персонажа')
  client.clear()
})
