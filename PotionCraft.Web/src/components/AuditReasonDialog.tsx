import { useEffect, useRef, useState, type FormEvent } from 'react'
import { registerAuditReasonHandler } from '../api/auditReason'

interface PendingReason {
  resolve: (reason: string | null) => void
}

/** Обязательный ввод причины для изменения персонажа. */
export function AuditReasonDialog() {
  const active = useRef<PendingReason | null>(null)
  const queue = useRef<PendingReason[]>([])
  const [current, setCurrent] = useState<PendingReason | null>(null)
  const [reason, setReason] = useState('')
  const [error, setError] = useState('')

  useEffect(() => {
    const unregister = registerAuditReasonHandler(() => new Promise((resolve) => {
      const request = { resolve }
      if (active.current) queue.current.push(request)
      else {
        active.current = request
        setCurrent(request)
      }
    }))
    const pending = queue.current
    return () => {
      unregister()
      active.current?.resolve(null)
      active.current = null
      pending.splice(0).forEach((request) => request.resolve(null))
    }
  }, [])

  /** Завершает текущий запрос и открывает следующий, если он есть. */
  function finish(value: string | null) {
    active.current?.resolve(value)
    const next = queue.current.shift() ?? null
    active.current = next
    setCurrent(next)
    setReason('')
    setError('')
  }

  /** Проверяет непустую причину перед передачей запроса серверу. */
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const value = reason.trim()
    if (!value) {
      setError('Укажите причину изменения.')
      return
    }
    finish(value)
  }

  if (!current) return null
  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4">
      <div role="dialog" aria-modal="true" aria-labelledby="audit-reason-title" className="w-full max-w-lg rounded bg-white p-5 shadow-xl">
        <h2 id="audit-reason-title" className="text-xl font-bold">Причина изменения</h2>
        <form onSubmit={submit} className="mt-4">
          <label htmlFor="audit-reason" className="block text-sm font-medium">Причина обязательна</label>
          <textarea id="audit-reason" required maxLength={500} value={reason}
            onChange={(event) => setReason(event.target.value)}
            className="mt-2 w-full rounded border p-2" rows={3} />
          {error && <p role="alert" className="text-sm text-rose-700">{error}</p>}
          <div className="mt-4 flex justify-end gap-3">
            <button type="button" onClick={() => finish(null)} className="rounded border px-3 py-2">Отмена</button>
            <button type="submit" className="rounded bg-emerald-700 px-3 py-2 font-semibold text-white">Продолжить</button>
          </div>
        </form>
      </div>
    </div>
  )
}
