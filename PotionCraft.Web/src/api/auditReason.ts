type ReasonHandler = () => Promise<string | null>

let reasonHandler: ReasonHandler | null = null

/** Регистрирует диалог причины для операций текущего интерфейса. */
export function registerAuditReasonHandler(handler: ReasonHandler): () => void {
  if (reasonHandler) throw new Error('Диалог причины уже зарегистрирован.')
  reasonHandler = handler
  return () => {
    if (reasonHandler === handler) reasonHandler = null
  }
}

/** Запрашивает причину у пользователя либо явно сообщает об отсутствии диалога. */
export function requestAuditReason(): Promise<string | null> {
  if (!reasonHandler) throw new Error('Диалог причины изменения недоступен.')
  return reasonHandler()
}
