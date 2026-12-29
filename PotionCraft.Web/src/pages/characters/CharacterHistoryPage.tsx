import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useParams } from 'react-router-dom'
import { getCharacterAudit, getCharacters, rollbackCharacter } from '../../api/characters'
import { getErrorMessage } from '../../api/client'
import { useSessionStore } from '../../store/sessionStore'
import type { CharacterAuditEvent } from '../../types/models'

const rollbackFields = new Set([
  'Name', 'Intelligence', 'Wisdom', 'ProficiencyBonus',
  'Bag.Coins', 'Bag.Herbs', 'Bag.Potions', 'Bag.Poisons',
  ...['AlchemistTool', 'HerbalismTool', 'PoisonerTool'].flatMap((tool) =>
    ['Modifier', 'Proficiency', 'Expertise'].map((property) => `${tool}.${property}`)),
])

const actionLabels: Record<string, string> = {
  Create: 'Создание',
  Update: 'Изменение',
  Delete: 'Удаление',
  Restore: 'Восстановление',
  ChangeOwner: 'Смена владельца',
  Rollback: 'Откат',
}

const sourceLabels: Record<string, string> = {
  Api: 'API',
  Front: 'Фронт',
  Admin: 'Админка',
  Script: 'Скрипт',
  Migration: 'Миграция',
  Service: 'Служба',
}

/** Группирует изменения полей одной операции. */
function groupEvents(events: CharacterAuditEvent[]): CharacterAuditEvent[][] {
  const groups = new Map<string, CharacterAuditEvent[]>()
  for (const event of events) {
    const group = groups.get(event.operationId) ?? []
    group.push(event)
    groups.set(event.operationId, group)
  }
  return [...groups.values()]
}

/** Отображает JSON-снимок в читаемом виде. */
function formatValue(value: string | null, absent: string): string {
  if (value === null) return absent
  try {
    const parsed: unknown = JSON.parse(value)
    return typeof parsed === 'string' ? parsed : JSON.stringify(parsed, null, 2)
  } catch {
    return `[Некорректный JSON] ${value}`
  }
}

/** Страница защищённой истории и отката изменений персонажа. */
export function CharacterHistoryPage() {
  const { id } = useParams()
  if (!id) return <p role="alert">Персонаж не найден.</p>

  return (
    <section className="mx-auto max-w-4xl">
      <h1 className="mb-4 text-2xl font-bold">История изменений</h1>
      <Link to="/characters/select" className="text-emerald-700 underline">К персонажам</Link>
      <CharacterHistory id={id} />
    </section>
  )
}

/** Показывает историю и доступные операции для одного персонажа. */
export function CharacterHistory({ id }: { id: string }) {
  const queryClient = useQueryClient()
  const history = useQuery({
    queryKey: ['characterAudit', id],
    queryFn: () => getCharacterAudit(id),
  })
  const rollback = useMutation({
    mutationFn: (operationId: string) => rollbackCharacter(id, operationId),
    onSuccess: async () => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ['characterAudit', id] }),
        queryClient.invalidateQueries({ queryKey: ['characters'] }),
        queryClient.invalidateQueries({ queryKey: ['characterBag', id] }),
        queryClient.invalidateQueries({ queryKey: ['character-bag', id] }),
      ])
      const session = useSessionStore.getState()
      if (session.activeCharacter?.id === id) {
        const characters = await queryClient.fetchQuery({ queryKey: ['characters'], queryFn: getCharacters })
        session.setActiveCharacter(characters.find((character) => character.id === id) ?? null)
      }
    },
  })

  if (history.isPending) return <p role="status">Загрузка истории...</p>
  if (history.isError) return <p role="alert">{getErrorMessage(history.error, 'Не удалось загрузить историю.')}</p>

  return (
    <div>
      {rollback.error && <p role="alert" className="mt-4 text-rose-700">{getErrorMessage(rollback.error, 'Не удалось выполнить откат.')}</p>}
      {rollback.isSuccess && <p role="status" className="mt-4 text-emerald-700">Откат сохранён отдельной операцией.</p>}
      {history.data.length === 0 && <p className="mt-4">Записей пока нет.</p>}
      <div className="mt-4 space-y-4">
        {groupEvents(history.data).map((events) => {
          const first = events[0]
          const canRollback = events.every((event) => event.action === 'Update' && rollbackFields.has(event.field))
            && new Set(events.map((event) => event.field)).size === events.length
          return (
            <article key={first.operationId} className="rounded border bg-white p-4">
              <p className="font-semibold">{actionLabels[first.action] ?? first.action} — {new Date(first.occurredAtUtc).toLocaleString('ru-RU')}</p>
              <p className="text-sm">{first.actorName ?? 'Без имени'} · {first.actorId} · {first.accessContext} · {sourceLabels[first.source] ?? first.source}</p>
              <p className="mt-1 text-sm">Причина: {first.reason}</p>
              <p className="break-all text-xs text-slate-500">Операция: {first.operationId}</p>
              <details className="mt-3 border-t pt-2">
                <summary className="cursor-pointer text-sm text-emerald-700">Подробности изменений</summary>
                <ul className="mt-3 space-y-2">
                  {events.map((event) => (
                    <li key={event.id} className="border-t pt-2">
                      <strong>{event.field}</strong>
                      <pre className="overflow-auto whitespace-pre-wrap text-xs">Было: {formatValue(event.oldValue, 'отсутствовало')}{'\n'}Стало: {formatValue(event.newValue, 'отсутствует')}</pre>
                    </li>
                  ))}
                </ul>
                {canRollback && (
                  <button type="button" disabled={rollback.isPending} onClick={() => rollback.mutate(first.operationId)}
                    className="mt-3 text-sm text-emerald-700 underline disabled:opacity-70">
                    Откатить операцию
                  </button>
                )}
              </details>
            </article>
          )
        })}
      </div>
    </div>
  )
}
