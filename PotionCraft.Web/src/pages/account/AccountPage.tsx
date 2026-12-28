import { zodResolver } from '@hookform/resolvers/zod'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import {
  acceptMasterInvitation,
  changePassword,
  createMasterInvitation,
  getAccount,
  previewMasterInvitation,
} from '../../api/account'
import { getCharacters, getDeletedCharacters } from '../../api/characters'
import { getErrorMessage } from '../../api/client'
import { changePasswordFormSchema, type ChangePasswordFormValues } from '../../auth/authSchemas'
import { useCurrentUser } from '../../hooks/useCurrentUser'
import type { InvitationPreview } from '../../types/models'
import { CharacterHistory } from '../characters/CharacterHistoryPage'

const inputClass = 'mt-1 block w-full rounded-md border border-slate-300 px-3 py-2'
const buttonClass = 'rounded-md bg-emerald-700 px-4 py-2 text-sm font-semibold text-white disabled:opacity-70'

/** Личный кабинет пользователя с паролем, приглашениями и историей персонажей. */
export function AccountPage() {
  const { data: user } = useCurrentUser()
  const account = useQuery({ queryKey: ['account'], queryFn: getAccount })

  return (
    <section className="mx-auto max-w-4xl space-y-8">
      <div>
        <h1 className="text-2xl font-bold">Личный кабинет</h1>
        {user && <p className="mt-1 text-slate-600">{user.userName} · {user.email}</p>}
      </div>
      <PasswordForm />
      {user?.roles.includes('Master') && <MasterInvitationForm />}
      {user?.roles.includes('Player') && (
        <section className="rounded border bg-white p-4">
          <h2 className="text-xl font-semibold">Мой Мастер</h2>
          {account.isPending && <p role="status">Загрузка назначения...</p>}
          {account.isError && <p role="alert">{getErrorMessage(account.error, 'Не удалось загрузить назначение.')}</p>}
          {account.data && <p className="mt-2">Мастер: {account.data.masterName ?? 'не назначен'}</p>}
          <PlayerInvitationForm />
        </section>
      )}
      <AccountCharacterHistories />
    </section>
  )
}

/** Форма смены пароля с проверкой подтверждения. */
function PasswordForm() {
  const { register, handleSubmit, reset, formState: { errors } } = useForm<ChangePasswordFormValues>({
    resolver: zodResolver(changePasswordFormSchema),
    defaultValues: { currentPassword: '', newPassword: '', confirmPassword: '' },
  })
  const mutation = useMutation({
    mutationFn: (values: ChangePasswordFormValues) => changePassword(values.currentPassword, values.newPassword),
    onSuccess: () => reset(),
  })

  return (
    <section className="rounded border bg-white p-4">
      <h2 className="mb-3 text-xl font-semibold">Смена пароля</h2>
      <form className="max-w-md space-y-3" onSubmit={handleSubmit((values) => mutation.mutate(values))} noValidate>
        <label className="block text-sm" htmlFor="currentPassword">
          Текущий пароль
          <input id="currentPassword" type="password" autoComplete="current-password" className={inputClass} {...register('currentPassword')} />
        </label>
        {errors.currentPassword && <p role="alert" className="text-sm text-rose-700">{errors.currentPassword.message}</p>}
        <label className="block text-sm" htmlFor="newPassword">
          Новый пароль
          <input id="newPassword" type="password" autoComplete="new-password" className={inputClass} {...register('newPassword')} />
        </label>
        {errors.newPassword && <p role="alert" className="text-sm text-rose-700">{errors.newPassword.message}</p>}
        <label className="block text-sm" htmlFor="confirmNewPassword">
          Подтвердите новый пароль
          <input id="confirmNewPassword" type="password" autoComplete="new-password" className={inputClass} {...register('confirmPassword')} />
        </label>
        {errors.confirmPassword && <p role="alert" className="text-sm text-rose-700">{errors.confirmPassword.message}</p>}
        {mutation.isError && <p role="alert" className="text-sm text-rose-700">{getErrorMessage(mutation.error, 'Не удалось изменить пароль.')}</p>}
        {mutation.isSuccess && <p role="status" className="text-sm text-emerald-700">Пароль изменён.</p>}
        <button type="submit" className={buttonClass} disabled={mutation.isPending}>Изменить пароль</button>
      </form>
    </section>
  )
}

/** Создание одноразового кода Мастером. */
function MasterInvitationForm() {
  const mutation = useMutation({ mutationFn: createMasterInvitation })
  return (
    <section className="rounded border bg-white p-4">
      <h2 className="mb-2 text-xl font-semibold">Пригласить игрока</h2>
      <p className="mb-3 text-sm text-slate-600">Создайте отдельный код для каждого игрока и передайте его лично.</p>
      <button type="button" className={buttonClass} disabled={mutation.isPending} onClick={() => mutation.mutate()}>
        Создать код
      </button>
      {mutation.isError && <p role="alert" className="mt-2 text-rose-700">{getErrorMessage(mutation.error, 'Не удалось создать код.')}</p>}
      {mutation.data && (
        <div role="status" className="mt-3 space-y-1">
          <p>Код: <strong className="select-all break-all">{mutation.data.code}</strong></p>
          <p className="text-sm text-slate-600">Одноразовый, действует до {new Date(mutation.data.expiresAtUtc).toLocaleString('ru-RU')}.</p>
          <p className="text-sm text-slate-600">Сохраните код сейчас: позже он не показывается.</p>
        </div>
      )}
    </section>
  )
}

/** Подключение игрока к Мастеру после просмотра назначения. */
function PlayerInvitationForm() {
  const queryClient = useQueryClient()
  const [code, setCode] = useState('')
  const [preview, setPreview] = useState<InvitationPreview | null>(null)
  const previewMutation = useMutation({
    mutationFn: previewMasterInvitation,
    onSuccess: setPreview,
  })
  const acceptMutation = useMutation({
    mutationFn: ({ invitationCode, expectedMasterId }: { invitationCode: string; expectedMasterId: string | null }) =>
      acceptMasterInvitation(invitationCode, expectedMasterId),
    onSuccess: async (account) => {
      queryClient.setQueryData(['account'], account)
      setCode('')
      setPreview(null)
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ['characters'] }),
        queryClient.invalidateQueries({ queryKey: ['deletedCharacters'] }),
      ])
    },
  })
  const pending = previewMutation.isPending || acceptMutation.isPending

  return (
    <div className="mt-4 max-w-md">
      <form onSubmit={(event) => { event.preventDefault(); setPreview(null); acceptMutation.reset(); previewMutation.mutate(code) }}>
        <label htmlFor="invitationCode" className="block text-sm">
          Код приглашения
          <input id="invitationCode" className={inputClass} value={code} disabled={pending}
            autoComplete="off" maxLength={24} onChange={(event) => {
              setCode(event.target.value)
              setPreview(null)
              previewMutation.reset()
              acceptMutation.reset()
            }} />
        </label>
        <button type="submit" className={`${buttonClass} mt-3`} disabled={pending || !code.trim()}>Проверить код</button>
      </form>
      {previewMutation.isError && <p role="alert" className="mt-2 text-rose-700">{getErrorMessage(previewMutation.error, 'Не удалось проверить код.')}</p>}
      {acceptMutation.isError && <p role="alert" className="mt-2 text-rose-700">{getErrorMessage(acceptMutation.error, 'Не удалось подключиться.')}</p>}
      {acceptMutation.isSuccess && <p role="status" className="mt-2 text-emerald-700">Вы подключены к Мастеру.</p>}
      {preview && (
        <div className="mt-3 rounded border border-amber-300 bg-amber-50 p-3">
          <p>Подключиться к Мастеру <strong>{preview.masterName}</strong>? Он получит доступ к вашим персонажам.</p>
          {preview.currentMasterId && (
            <p className="mt-2">Прежний Мастер {preview.currentMasterName ?? 'без имени'} потеряет доступ к вашим персонажам.</p>
          )}
          <button type="button" className={`${buttonClass} mt-3`} disabled={pending}
            onClick={() => acceptMutation.mutate({ invitationCode: code, expectedMasterId: preview.currentMasterId })}>
            Подтвердить подключение
          </button>
        </div>
      )}
    </div>
  )
}

/** Список журналов доступных и удалённых персонажей. */
function AccountCharacterHistories() {
  const characters = useQuery({ queryKey: ['characters'], queryFn: getCharacters })
  const deleted = useQuery({ queryKey: ['deletedCharacters'], queryFn: getDeletedCharacters })

  return (
    <section>
      <h2 className="mb-3 text-xl font-semibold">Журнал по персонажам</h2>
      {(characters.isPending || deleted.isPending) && <p role="status">Загрузка персонажей...</p>}
      {characters.isError && <p role="alert">{getErrorMessage(characters.error, 'Не удалось загрузить персонажей.')}</p>}
      {deleted.isError && <p role="alert">{getErrorMessage(deleted.error, 'Не удалось загрузить удалённых персонажей.')}</p>}
      {characters.data && deleted.data && characters.data.length === 0 && deleted.data.length === 0 && (
        <p>Доступных персонажей пока нет.</p>
      )}
      <div className="space-y-3">
        {characters.data?.map((character) => <CharacterHistorySection key={character.id} id={character.id} name={character.name} />)}
        {deleted.data?.map((character) => <CharacterHistorySection key={character.id} id={character.id} name={`${character.name} (удалён)`} />)}
      </div>
    </section>
  )
}

/** Раскрываемая история одного персонажа. */
function CharacterHistorySection({ id, name }: { id: string; name: string }) {
  const [open, setOpen] = useState(false)
  return (
    <section className="rounded border bg-white p-4">
      <button type="button" aria-expanded={open} className="font-semibold text-emerald-700 underline"
        onClick={() => setOpen(!open)}>
        {name}
      </button>
      {open && <CharacterHistory id={id} />}
    </section>
  )
}
