import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { getCharacterBag, updateCharacterBagItem, updateCharacterCoins } from '../../api/characters'
import { getErrorMessage } from '../../api/client'
import { getHerbs } from '../../api/herbs'
import { useSessionStore } from '../../store/sessionStore'
import type { CharacterBag, PlayerCharacter } from '../../types/models'

type Category = 'herb' | 'potion' | 'poison'

/** Редактирует деньги и содержимое рюкзака независимо от формы характеристик. */
export function CharacterBagEditor({ characterId }: { characterId: string }) {
  const queryClient = useQueryClient()
  const [category, setCategory] = useState<Category>('herb')
  const [isAdd, setIsAdd] = useState(true)
  const [search, setSearch] = useState('')
  const [selectedId, setSelectedId] = useState('')
  const [quantity, setQuantity] = useState(1)
  const [gold, setGold] = useState(0)
  const [silver, setSilver] = useState(0)
  const [copper, setCopper] = useState(0)
  const [formError, setFormError] = useState('')
  const bagQuery = useQuery({ queryKey: ['character-bag', characterId], queryFn: () => getCharacterBag(characterId) })
  const herbsQuery = useQuery({ queryKey: ['herbs'], queryFn: getHerbs })

  /** Синхронизирует ответ сервера с локальными представлениями персонажа. */
  function updateBag(bag: CharacterBag) {
    queryClient.setQueryData(['character-bag', characterId], bag)
    queryClient.setQueryData<PlayerCharacter[]>(['characters'], (characters) =>
      characters?.map((character) => character.id === characterId ? { ...character, bag } : character))
    const session = useSessionStore.getState()
    if (session.activeCharacter?.id === characterId) {
      session.setActiveCharacter({ ...session.activeCharacter, bag })
    }
    void queryClient.invalidateQueries({ queryKey: ['characterBag', characterId] })
    void queryClient.invalidateQueries({ queryKey: ['characterAudit', characterId] })
  }

  const itemMutation = useMutation({
    mutationFn: (request: Parameters<typeof updateCharacterBagItem>[1]) => updateCharacterBagItem(characterId, request),
    onSuccess: (bag) => {
      updateBag(bag)
      setSelectedId('')
      setSearch('')
      setQuantity(1)
    },
  })
  const coinMutation = useMutation({
    mutationFn: (request: Parameters<typeof updateCharacterCoins>[1]) => updateCharacterCoins(characterId, request),
    onSuccess: (bag) => {
      updateBag(bag)
      setGold(0)
      setSilver(0)
      setCopper(0)
    },
  })
  const busy = itemMutation.isPending || coinMutation.isPending
  const bag = bagQuery.data
  const bagItems = bag ? category === 'herb' ? bag.herbs : category === 'potion' ? bag.potions : bag.poisons : {}
  const existing = Object.entries(bagItems).map(([id, item]) => ({
    id,
    name: ('herb' in item ? item.herb?.name : item.potion?.name) ?? 'Неизвестный предмет',
    quantity: item.quantity,
  }))
  const choices = category === 'herb' && isAdd
    ? (herbsQuery.data ?? []).map((herb) => ({ id: herb.id, name: herb.name }))
    : existing
  const filtered = choices.filter((item) => item.name.toLocaleLowerCase().includes(search.trim().toLocaleLowerCase()))

  /** Отправляет изменение предмета после проверки выбранного результата. */
  function submitItem(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const name = search.trim()
    if (!Number.isSafeInteger(quantity) || quantity <= 0 || quantity > 2147483647) {
      setFormError('Укажите положительное целое количество.')
      return
    }
    if (!selectedId && (!isAdd || category === 'herb' || !name || name.length > 100)) {
      setFormError('Выберите предмет в поиске или введите название нового зелья либо яда.')
      return
    }
    setFormError('')
    itemMutation.mutate({ category, itemId: selectedId || null, name: selectedId ? null : name, quantity, isAdd })
  }

  /** Отправляет изменение монет после проверки суммы. */
  function changeCoins(add: boolean) {
    if (![gold, silver, copper].every((value) => Number.isSafeInteger(value) && value >= 0 && value <= 2147483647)
      || gold + silver + copper === 0) {
      setFormError('Укажите неотрицательное целое количество монет.')
      return
    }
    setFormError('')
    coinMutation.mutate({ gold, silver, copper, isAdd: add })
  }

  return (
    <aside className="rounded-md border border-slate-300 bg-white p-4">
      <h2 className="text-xl font-bold">Рюкзак</h2>
      {bagQuery.isPending && <p role="status">Загрузка рюкзака...</p>}
      {bagQuery.isError && <p role="alert">{getErrorMessage(bagQuery.error, 'Не удалось загрузить рюкзак.')}</p>}
      {bag && (
        <div className="mt-4 space-y-6">
          <section>
            <h3 className="font-semibold">Деньги</h3>
            <p className="mt-1">{bag.goldCoins} зм · {bag.silverCoins} см · {bag.copperCoins} мм</p>
            <div className="mt-2 grid grid-cols-3 gap-2">
              {([['Золотые', gold, setGold], ['Серебряные', silver, setSilver], ['Медные', copper, setCopper]] as const).map(([label, value, setValue]) => (
                <label key={label} className="text-sm">{label}
                  <input type="number" min={0} max={2147483647} step={1} value={value}
                    onChange={(event) => setValue(event.target.valueAsNumber)} className="mt-1 w-full rounded border p-2" />
                </label>
              ))}
            </div>
            <div className="mt-2 flex gap-2">
              <button type="button" disabled={busy} onClick={() => changeCoins(true)} className="rounded border px-3 py-2 disabled:opacity-70">Добавить деньги</button>
              <button type="button" disabled={busy} onClick={() => changeCoins(false)} className="rounded border px-3 py-2 disabled:opacity-70">Удалить деньги</button>
            </div>
          </section>
          <section>
            <h3 className="font-semibold">Содержимое</h3>
            {(['herb', 'potion', 'poison'] as const).map((kind) => {
              const items = kind === 'herb' ? bag.herbs : kind === 'potion' ? bag.potions : bag.poisons
              return (
                <div key={kind} className="mt-2">
                  <h4 className="text-sm font-semibold">{kind === 'herb' ? 'Травы' : kind === 'potion' ? 'Зелья' : 'Яды'}</h4>
                  {Object.keys(items).length === 0 ? <p className="text-sm text-slate-500">Пусто</p> : (
                    <ul className="text-sm">{Object.entries(items).map(([id, item]) => (
                      <li key={id}>{('herb' in item ? item.herb?.name : item.potion?.name) ?? 'Неизвестный предмет'} — {item.quantity}</li>
                    ))}</ul>
                  )}
                </div>
              )
            })}
          </section>
          <form onSubmit={submitItem} className="space-y-3 border-t pt-4">
            <h3 className="font-semibold">Изменить содержимое</h3>
            <label className="block text-sm">Категория
              <select value={category} onChange={(event) => { setCategory(event.target.value as Category); setSelectedId(''); setSearch('') }} className="mt-1 w-full rounded border p-2">
                <option value="herb">Травы</option><option value="potion">Зелья</option><option value="poison">Яды</option>
              </select>
            </label>
            <label className="block text-sm">Действие
              <select value={isAdd ? 'add' : 'remove'} onChange={(event) => { setIsAdd(event.target.value === 'add'); setSelectedId(''); setSearch('') }} className="mt-1 w-full rounded border p-2">
                <option value="add">Добавить</option><option value="remove">Удалить</option>
              </select>
            </label>
            <label className="block text-sm">Поиск предмета
              <input value={search} maxLength={100} onChange={(event) => { setSearch(event.target.value); setSelectedId('') }} className="mt-1 w-full rounded border p-2" />
            </label>
            {category === 'herb' && isAdd && herbsQuery.isError && <p role="alert">Не удалось загрузить справочник трав.</p>}
            {category === 'herb' && isAdd && herbsQuery.isPending && <p role="status">Загрузка справочника трав...</p>}
            {category !== 'herb' && isAdd && <p className="text-sm text-slate-600">Выберите предмет из рюкзака или введите название нового: общего справочника зелий и ядов пока нет.</p>}
            <div className="max-h-40 space-y-1 overflow-y-auto rounded border p-2" aria-label="Результаты поиска">
              {filtered.length === 0 && <p className="text-sm text-slate-500">Ничего не найдено.</p>}
              {filtered.map((item) => (
                <label key={item.id} className="flex items-center gap-2 text-sm">
                  <input type="radio" name="bag-item" checked={selectedId === item.id} onChange={() => setSelectedId(item.id)} />
                  {item.name}{'quantity' in item ? ` — ${item.quantity}` : ''}
                </label>
              ))}
            </div>
            <label className="block text-sm">Количество
              <input type="number" min={1} max={2147483647} step={1} value={quantity} onChange={(event) => setQuantity(event.target.valueAsNumber)} className="mt-1 w-full rounded border p-2" />
            </label>
            <button type="submit" disabled={busy || (category === 'herb' && isAdd && !herbsQuery.data)} className="rounded bg-emerald-700 px-3 py-2 text-white disabled:opacity-70">
              {isAdd ? 'Добавить предмет' : 'Удалить предмет'}
            </button>
          </form>
          {formError && <p role="alert" className="text-rose-700">{formError}</p>}
          {(itemMutation.error || coinMutation.error) && <p role="alert" className="text-rose-700">{getErrorMessage(itemMutation.error || coinMutation.error, 'Не удалось изменить рюкзак.')}</p>}
        </div>
      )}
    </aside>
  )
}
