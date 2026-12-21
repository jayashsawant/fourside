import { type FormEvent, type ReactNode, useId, useState } from 'react'
import { useMutation, type UseQueryResult } from '@tanstack/react-query'
import { message } from './api'

export function Load<T>({
  query,
  children,
}: {
  query: UseQueryResult<T>
  children: (value: T) => ReactNode
}) {
  if (query.isError)
    return (
      <div role="alert">
        {message(query.error)}{' '}
        <button className="link" onClick={() => query.refetch()}>
          Retry
        </button>
      </div>
    )
  if (query.isPending) return <p role="status">Loading…</p>
  return children(query.data)
}

export function Screen({ title, kicker, children }: { title: string; kicker: string; children: ReactNode }) {
  return (
    <main className="wrap py-10 md:py-16">
      <div className="label">{kicker}</div>
      <h1>{title}</h1>
      {children}
    </main>
  )
}

export function Field({
  label,
  optional,
  ...props
}: React.InputHTMLAttributes<HTMLInputElement> & { label: string; optional?: boolean }) {
  const generatedId = useId()
  const id = props.id ?? generatedId
  const [visible, show] = useState(false)
  const [error, setError] = useState('')
  const password = props.type === 'password'
  return (
    <div className="form-field">
      <label htmlFor={id}>{label}</label>
      <div className={password ? 'password-input' : undefined}>
        <input
          required={!optional}
          {...props}
          id={id}
          type={password && visible ? 'text' : props.type}
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? id + '-error' : props['aria-describedby']}
          onInvalid={(e) => {
            e.preventDefault()
            const field = e.currentTarget
            setError(field.validity.valueMissing ? 'This field is required.' : field.validationMessage)
            if (field.form?.querySelector('input:invalid,select:invalid,textarea:invalid') === field)
              field.focus()
          }}
          onInput={(e) => {
            setError('')
            props.onInput?.(e)
          }}
        />
        {password && (
          <button
            type="button"
            aria-controls={id}
            aria-label={visible ? 'Hide password' : 'Show password'}
            onClick={() => show(!visible)}
          >
            {visible ? 'Hide' : 'Show'}
          </button>
        )}
      </div>
      {error && (
        <small id={id + '-error'} role="alert">
          {error}
        </small>
      )}
    </div>
  )
}

export function Form({
  children,
  action,
  submit,
  success,
  className = '',
}: {
  children: ReactNode
  action: (data: FormData) => Promise<unknown>
  submit: string
  success?: string
  className?: string
}) {
  const request = useMutation({ mutationFn: action, gcTime: 0 })
  function send(e: FormEvent<HTMLFormElement>) {
    e.preventDefault()
    request.mutate(new FormData(e.currentTarget))
  }
  return (
    <form
      className={className}
      onSubmit={send}
      onChange={() => {
        if (!request.isPending) request.reset()
      }}
    >
      <fieldset disabled={request.isPending} className="grid gap-4">
        {children}
      </fieldset>
      {request.isError && <div role="alert">{message(request.error)}</div>}
      {request.isSuccess && success && <p role="status">{success}</p>}
      <button className="btn" disabled={request.isPending}>
        {request.isPending ? 'Working…' : submit}
      </button>
    </form>
  )
}

export function Picture({ src, alt }: { src: string; alt: string }) {
  const [state, setState] = useState('loading')
  return (
    <div className="grid gap-2 justify-items-center">
      {state === 'loading' && <small role="status">Loading image…</small>}
      {state === 'error' && <p role="alert">Image unavailable. Please reload.</p>}
      <img
        className="proof"
        src={src}
        alt={alt}
        onLoad={() => setState('ready')}
        onError={() => setState('error')}
      />
    </div>
  )
}

export function Tabs({
  items,
  selected,
  select,
}: {
  items: string[]
  selected: string
  select: (value: string) => void
}) {
  return (
    <div className="tabs">
      {items.map((item) => (
        <button key={item} type="button" aria-pressed={item === selected} onClick={() => select(item)}>
          {item}
        </button>
      ))}
    </div>
  )
}
