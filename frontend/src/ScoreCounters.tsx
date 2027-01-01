import { useState, type FormEvent } from 'react'
import { useMutation } from '@tanstack/react-query'
import { cache, http, message, useData } from './api'
import { Field, Load } from './ui'

const path = '/api/admin/score-counters'
interface Counter {
  id: string
  email: string
  enabled: boolean
  assignedHere: boolean
}

function AccountForm({ counter, finish }: { counter?: Counter; finish: (notice: string) => void }) {
  const request = useMutation({
    mutationFn: async (form: HTMLFormElement) => {
      const data = new FormData(form)
      if (counter) await http.put(path + '/' + counter.id + '/password', { password: data.get('password') })
      else await http.post(path, Object.fromEntries(data))
      form.reset()
    },
    gcTime: 0,
    onSuccess: async () => {
      await cache.invalidateQueries({ queryKey: [path] })
      finish(counter ? 'Password reset. Previous sessions are invalid.' : 'ScoreCounter account created.')
    },
  })
  function submit(e: FormEvent<HTMLFormElement>) {
    e.preventDefault()
    request.mutate(e.currentTarget)
  }
  return (
    <form onSubmit={submit}>
      <fieldset disabled={request.isPending} className="grid gap-4">
        {!counter && <Field name="email" type="email" label="ScoreCounter email" autoComplete="off" />}
        <Field
          name="password"
          type="password"
          autoComplete="new-password"
          label="New password"
          minLength={10}
          maxLength={256}
        />
        <small>
          Use 10 or more characters with uppercase, lowercase, a number and a symbol. Share the login
          privately. No email is sent.
        </small>
        {request.isError && <p role="alert">{message(request.error)}</p>}
        <button className="btn">
          {request.isPending ? 'Saving…' : counter ? 'Save password' : 'Create ScoreCounter'}
        </button>
      </fieldset>
    </form>
  )
}

function CounterRow({ counter, notify }: { counter: Counter; notify: (value: string) => void }) {
  const [editing, setEditing] = useState(false)
  const assign = useMutation({
    mutationFn: () => http.put(path + '/' + counter.id + '/assign'),
    onSuccess: () => cache.invalidateQueries({ queryKey: [path] }),
  })
  const change = useMutation({
    mutationFn: () => http.put(path + '/' + counter.id + '/access', { enabled: !counter.enabled }),
    onSuccess: async () => {
      await cache.invalidateQueries({ queryKey: [path] })
      notify(counter.enabled ? 'Access disabled. Existing sessions are invalid.' : 'Access enabled.')
    },
  })
  return (
    <div className="grid gap-3 py-4 border-t border-stone-300">
      <strong>{counter.email}</strong>
      {counter.assignedHere ? <small>Assigned to this tournament</small> :
        <button className="link" disabled={assign.isPending} onClick={() => assign.mutate()}>Move scoring access to this tournament</button>}
      {assign.isError && <p role="alert">{message(assign.error)}</p>}
      <div className="flex flex-wrap items-center gap-4">
        <span>{counter.enabled ? 'Active' : 'Disabled'}</span>
        <button className="link" disabled={change.isPending} onClick={() => change.mutate()}>
          {change.isPending ? 'Saving…' : counter.enabled ? 'Disable access' : 'Enable access'}
        </button>
        <button className="link" onClick={() => setEditing(!editing)}>
          {editing ? 'Cancel reset' : 'Reset password'}
        </button>
      </div>
      {change.isError && <p role="alert">{message(change.error)}</p>}
      {editing && (
        <AccountForm
          counter={counter}
          finish={(text) => {
            setEditing(false)
            notify(text)
          }}
        />
      )}
    </div>
  )
}

export function ScoreCounters() {
  const query = useData<Counter[]>(path)
  const [notice, notify] = useState('')
  return (
    <div className="grid gap-5">
      {notice && (
        <div role="status" className="flex justify-between gap-2">
          {notice}
          <button className="link" onClick={() => notify('')}>
            Dismiss
          </button>
        </div>
      )}
      <div className="split">
        <section className="panel grid gap-4">
          <h2>Add ScoreCounter</h2>
          <p>Active officials can score all published matches. Only Admins can reopen finished matches.</p>
          <AccountForm finish={notify} />
        </section>
        <section className="panel">
          <h2>Scoring access</h2>
          <Load query={query}>
            {(rows) =>
              rows.length ? (
                rows.map((c) => <CounterRow key={c.id} counter={c} notify={notify} />)
              ) : (
                <p>No ScoreCounter accounts yet.</p>
              )
            }
          </Load>
        </section>
      </div>
    </div>
  )
}
