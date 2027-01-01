import { useState } from 'react'
import { Link } from 'react-router-dom'
import { cache, http, message, useData } from './api'
import { Load, Form, Field } from './ui'

function Safety() {
  const status = useData<{admin:boolean;twoFactorEnabled:boolean;emailConfirmed:boolean}>('/api/auth/safety')
  const [key,setKey] = useState('')
  const [codes,setCodes] = useState<string[]>()
  return <>
    {status.data && !status.data.emailConfirmed && <Link className="link" to="/verify">Verify your email</Link>}
    {status.data?.admin && <details className="panel my-4">
      <summary>Admin two-step sign-in · {status.data.twoFactorEnabled ? 'On' : 'Set up'}</summary>
      {!status.data.twoFactorEnabled && <Form submit={key ? 'Enable two-step sign-in' : 'Get setup key'}
        action={async form => {
          const result = await http.post('/api/auth/authenticator', Object.fromEntries(form))
          if (result.data.enabled) location.replace('/login?twoStep=1')
          else { setKey(result.data.key); setCodes(result.data.codes) }
        }}>
        <Field label="Current password" type="password" name="password" autoComplete="current-password"/>
        {key && <>
          <p>Add a time-based account named Fourside in your authenticator app. Enter this private setup key.</p>
          <code className="break-all">{key}</code>
          <p>Save these one-time recovery codes privately. You can use one if you lose your authenticator.</p>
          <pre>{codes?.join('\n')}</pre>
          <label><input required type="checkbox"/> I saved the recovery codes. Enabling two-step sign-in will sign me out on all devices.</label>
          <Field label="Six-digit code" name="code" inputMode="numeric" pattern="[0-9]{6}" autoComplete="one-time-code"/>
        </>}
      </Form>}
    </details>}
  </>
}

type Device = {
  sessionId: string
  device: string
  current: boolean
  signedInAt: string
  lastActiveAt: string | null
}

const path = '/api/auth/sessions'
const format = new Intl.DateTimeFormat('en-IN', {
  day: 'numeric', month: 'short', hour: 'numeric', minute: '2-digit', hour12: true,
})
function when(value: string) {
  return <time dateTime={value}>{format.format(new Date(value))}</time>
}

function DeviceIcon({ name }: { name: string }) {
  const mobile = /Android|iPhone|iPad/.test(name)
  return (
    <svg aria-hidden="true" viewBox="0 0 24 24" fill="none" stroke="currentColor"
      strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round">
      {mobile ? <><rect x="6" y="2" width="12" height="20" rx="2.5" /><path d="M11 18.5h2" /></>
        : <><rect x="2" y="4" width="20" height="13" rx="2" /><path d="M8 21h8m-4-4v4" /></>}
    </svg>
  )
}

export default function Devices({ signOut }: { signOut: (all?: boolean) => Promise<void> }) {
  const sessions = useData<Device[]>(path, 30000)
  const [target, setTarget] = useState('')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')

  function select(id: string) {
    setTarget(id)
    setNotice('')
    setError('')
  }
  async function remove(device: Device) {
    setPending(true)
    setError('')
    try {
      await http.delete(path + '/' + device.sessionId)
      cache.setQueryData<Device[]>([path], rows => rows?.filter(d => d.sessionId !== device.sessionId))
      setTarget('')
      setNotice('Signed out ' + device.device + '.')
      await cache.invalidateQueries({ queryKey: [path] })
    } catch (e) {
      setError(message(e))
    } finally {
      setPending(false)
    }
  }
  function confirm(text: string, action: () => Promise<void>) {
    return (
      <div className="device-confirm">
        <p>{text}</p>
        <div className="flex items-center flex-wrap gap-5">
          <button type="button" className="btn" disabled={pending} onClick={() => void action()}>
            {pending ? 'Signing out…' : 'Confirm logout'}
          </button>
          <button type="button" className="link" disabled={pending} onClick={() => select('')}>Cancel</button>
        </div>
        {error && <div role="alert">{error}</div>}
      </div>
    )
  }
  return (
    <main className="wrap device-page">
      <Link className="link text-sm" to="/dashboard">← Dashboard</Link>
      <h1>Manage devices</h1>
      <Safety />
      <p>Each browser has its own session. Tabs in the same browser profile share a login.</p>
      <Load query={sessions}>{rows => (
        <>
          <section className="panel device-panel" aria-label="Signed-in browsers">
            <div className="device-title">
              <h2>Active sessions <span>{rows.length}</span></h2>
              <button type="button" className="link text-sm" disabled={sessions.isFetching || pending}
                onClick={() => void sessions.refetch()}>Refresh</button>
            </div>
            <ul>
              {rows.map(row => (
                <li key={row.sessionId} className="device-row">
                  <div className={'device-symbol' + (row.current ? ' current' : '')}>
                    <DeviceIcon name={row.device} />
                  </div>
                  <div>
                    <div className="flex items-center flex-wrap gap-2">
                      <strong>{row.device}</strong>
                      {row.current && <span className="device-badge">This device</span>}
                    </div>
                    <p>Last active {row.lastActiveAt ? when(row.lastActiveAt) : 'unknown'}</p>
                    <p>Signed in {when(row.signedInAt)}</p>
                  </div>
                  {target !== row.sessionId && (
                    <button type="button" className="link text-sm" disabled={pending}
                      aria-label={row.current ? 'Log out of this device' : 'Log out ' + row.device}
                      onClick={() => row.current ? void signOut() : select(row.sessionId)}>
                      {row.current ? 'Log out here' : 'Log out'}
                    </button>
                  )}
                  {target === row.sessionId && confirm('Log out ' + row.device + '? You’ll stay signed in here.', () => remove(row))}
                </li>
              ))}
            </ul>
            <small>Times are local to this device. Activity includes automatic page updates.</small>
          </section>
          {notice && <p role="status">{notice}</p>}
          <section className="panel device-all">
            <h2>Log out of all devices</h2>
            <p>End every session for your account, including this browser.</p>
            {target === 'all'
              ? confirm('You’ll need to log in again on every device. Continue?', () => signOut(true))
              : <button type="button" disabled={pending} className="btn" onClick={() => select('all')}>Log out of all devices</button>}
          </section>
        </>
      )}</Load>
    </main>
  )
}
