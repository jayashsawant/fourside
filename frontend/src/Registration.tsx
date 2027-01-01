import { useEffect, useRef, useState } from 'react'
import { Link, Navigate, useNavigate, useSearchParams } from 'react-router-dom'
import { cache, type Me, localPreview, http, login, money, origin, settingsPath, useData, useSession, type Settings } from './api'
import { Field, Form, Load, Picture, Screen, Tabs } from './ui'

export function SignIn() {
  const session = useSession()
  const query = new URLSearchParams(location.search)
  const registered = query.has('registered')
  if (session === 'active') return <Navigate to="/dashboard" replace />
  return (
    <Screen kicker="Your account" title="Log in">
      <Form className="panel max-w-lg" submit="Log in" action={(data) => login(Object.fromEntries(data))}>
        {query.has('passwordUpdated') && <p role="status">Password updated. Log in with your new password.</p>}
        {registered && <p role="status">Registration submitted. Log in to track your approval.</p>}
        {session === 'expired' && <p role="alert">Session expired. Please log in again.</p>}
        <Field name="email" type="email" label="Email" autoComplete="email" />
        <Field name="password" type="password" label="Password" autoComplete="current-password" />
        {query.has('twoStep') && <p role="status">Two-step sign-in is enabled. Log in with your password and code.</p>}
        <details open={query.has('twoStep')}><summary>Admin two-step sign-in</summary>
          <Field name="code" label="Authenticator or recovery code" optional maxLength={16} autoComplete="one-time-code" />
        </details>
        <Link className="link" to="/verify">Verify email or resend link</Link>
        <Link className="link" to="/recover">Forgot password?</Link>
        <small>Log out ends this browser session. Use Manage devices to sign out elsewhere.</small>
      </Form>
      <Link className="link inline-block mt-5" to="/register">
        Register for the tournament
      </Link>
    </Screen>
  )
}

export function Verify() {
  const [params] = useState(() => new URLSearchParams(location.hash.slice(1)))
  const token = params.get('token')
  const [done,setDone] = useState(false)
  return <Screen kicker="Account" title="Verify email">
    {done ? <p role="status">{token ? 'Email verified.' : 'If eligible, check your inbox for a new link.'}</p> :
      <Form className="panel max-w-lg" submit={token ? 'Confirm email' : 'Send verification link'} action={async data => {
        await http.post('/api/auth/' + (token ? 'verify' : 'resend'), token ? {id:params.get('id'),token} : Object.fromEntries(data))
        setDone(true)
        history.replaceState(null,'',location.pathname)
      }}>{token ? <p>Confirm this email for your Fourside account.</p> : <Field name="email" type="email" label="Email"/>}</Form>}
    <Link className="link" to="/login">Log in</Link>
  </Screen>
}

type Widget = { render(node:HTMLElement,options:object):string;remove(id:string):void }
function Challenge({siteKey}:{siteKey:string}) {
  const node = useRef<HTMLDivElement>(null)
  const [failed,fail] = useState(false)
  useEffect(() => {
    const browser = window as Window & {turnstile?:Widget}
    let id:string | undefined
    const render = () => {
      if (node.current) id = browser.turnstile?.render(node.current,{sitekey:siteKey,action:'register','response-field-name':'challenge'})
    }
    const script = document.createElement('script')
    if (browser.turnstile) render()
    else {
      script.src = 'https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit'
      script.onload = render
      script.onerror = () => fail(true)
      document.head.append(script)
    }
    return () => { if (id) browser.turnstile?.remove(id); script.remove() }
  },[siteKey])
  return <><div ref={node}/>{failed && <p role="alert">Registration check could not load. Reconnect and reload.</p>}</>
}

export function Register() {
  const check = useData<{siteKey?:string;verify:boolean}>('/api/public/registration-check')
  const [attempt,reset] = useState(0)
  const [testId] = useState(() => 'TEST-' + Math.random().toString(36).slice(2).toUpperCase())
  const settings = useData<Settings>(settingsPath)
  const testing = localPreview || settings.data?.demo
  const signedIn = useSession() === 'active'
  const profile = useData<Me>('/api/me', 0, signedIn)
  const member = signedIn ? profile.data : undefined
  const [params, setParams] = useSearchParams()
  const role = member ? member.role : params.get('role') === 'owner' ? 'Owner' : 'Player'
  const select = (value: string) => setParams({ role: value.toLowerCase() }, { replace: true })
  const player = role === 'Player'
  const navigate = useNavigate()
  if (signedIn && !member) return <Load query={profile}>{()=>null}</Load>
  if (member && (member.status || !['Owner','Player'].includes(member.role))) return <Navigate to="/dashboard" replace />

  async function submit(data: FormData) {
    if (member) data.set('join','true')
    const file = data.get('screenshot') as File
    if (!['image/jpeg', 'image/png', 'image/webp'].includes(file.type))
      throw Error('Choose a JPEG, PNG or WebP screenshot.')
    const { default: compress } = await import('browser-image-compression')
    // Keep payment proof on-device until the form is sent to our own API.
    const compressed = await compress(file, {
      maxSizeMB: 0.19,
      maxWidthOrHeight: 1920,
      useWebWorker: false,
      fileType: 'image/jpeg',
    })
    if (compressed.size > 512000) throw Error('Choose a smaller screenshot. The upload limit is 500 KB.')
    data.set('screenshot', compressed, 'payment.jpg')
    try { await http.post('/api/auth/register-' + role.toLowerCase(), data) }
    catch (e) { reset(n => n + 1); throw e }
    if (member) await cache.invalidateQueries({queryKey:['/api/me']})
    navigate(member ? '/dashboard' : '/login?registered', { replace: true })
  }
  return (
    <Screen kicker="Join the tournament" title="Registration">
      {!member && <Tabs items={['Player', 'Owner']} selected={role} select={select} />}
      <Load query={settings}>
        {(s) => (
          <div className="split">
            <div className="panel grid gap-4">
              <h2>{player ? 'Player entry' : 'Franchise fee'}</h2>
              {!s.registrationOpen ? (
                <>
                  <p>Registration is currently closed. Please check back before making a payment.</p>
                  <Link className="link" to="/login">
                    Already registered? Log in
                  </Link>
                </>
              ) : (
                <>
                  <strong className="text-4xl">
                    {money(player ? s.playerRegistrationFee : s.ownerFranchiseFee)}
                  </strong>
                  <button
                    type="button"
                    className="btn lime jump-form"
                    onClick={() => {
                      const field = document.querySelector<HTMLInputElement>('input[name="name"]')
                      field?.focus({ preventScroll: true })
                      field?.closest('form')?.scrollIntoView({ block: 'start' })
                    }}
                  >
                    Go to {role.toLowerCase()} form ↓
                  </button>
                  {testing ? (
                    <p>
                      No payment needed. Use the generated transaction ID and upload any sample image.{' '}
                      <a className="link" href="/pitch-1080.webp" download="sample.webp">
                        Download sample image
                      </a>
                    </p>
                  ) : (
                    <p>
                      Scan this QR code with Google Pay or pay using the UPI ID. Keep your transaction ID and
                      screenshot.
                    </p>
                  )}
                  {!testing && s.paymentQrImageUrl && (
                    <div className="max-w-64 mx-auto">
                      <Picture
                        src={origin + s.paymentQrImageUrl}
                        alt={testing ? 'Test QR code, no payment' : 'Google Pay UPI code'}
                      />
                    </div>
                  )}
                  <strong className="text-center select-all">{testing ? 'Test registration' : s.paymentUpiId}</strong>
                </>
              )}
            </div>
            {s.registrationOpen ? (
              <Form
                key={role}
                className="panel"
                action={submit}
                submit={'Submit ' + role.toLowerCase() + ' registration'}
              >
                <h2>{role} details</h2>
                <Field label="Full name" name="name" autoComplete="name" maxLength={150} />
                <Field label="Phone" type="tel" name="phone" autoComplete="tel" />
                <Field label="Email" type="email" name="email" autoComplete="email" readOnly={!!member} defaultValue={member?.email} />
                {!member && <><Field
                  label="Create password"
                  type="password"
                  name="password"
                  minLength={10}
                  maxLength={256}
                  autoComplete="new-password"
                />
                <small>Use at least 10 characters with uppercase, lowercase, a number and a symbol.</small></>}
                {player && (
                  <>
                    <Field label="Playing position" name="position" maxLength={60} />
                    <Field label="Jersey size (optional)" name="jerseySize" optional maxLength={20} />
                  </>
                )}
                <Field
                  name="transactionId"
                  label={testing ? 'Test transaction ID' : 'UPI transaction ID'}
                  defaultValue={testing ? testId : undefined}
                  maxLength={100}
                />
                <Field
                  type="file"
                  name="screenshot"
                  label={testing ? 'Sample image' : 'Payment screenshot'}
                  accept="image/jpeg,image/png,image/webp"
                />
                <small>JPEG, PNG or WebP. Your image will be compressed before upload.</small>
                {check.data?.verify && !testing && <small>Verify your email after registering so the organiser can approve you.</small>}
                {check.data?.siteKey && <Challenge key={attempt} siteKey={check.data.siteKey}/>}
              </Form>
            ) : (
              <div className="panel">
                <h2>{player ? 'Join the player auction' : 'Run a franchise'}</h2>
                <p>
                  {player
                    ? 'Enter the auction pool with your playing position and jersey size.'
                    : 'After approval, you can name your team and manage your franchise contact details.'}
                </p>
              </div>
            )}
          </div>
        )}
      </Load>
    </Screen>
  )
}

export function Recovery() {
  const [params] = useState(() => new URLSearchParams(window.location.hash.slice(1)))
  const token = params.get('token')
  const [done, setDone] = useState(false)
  return (
    <Screen kicker="Your account" title={token ? 'Choose a new password' : 'Forgot password?'}>
      {done ? <div className="panel max-w-lg grid gap-4">
        <p role="status">If this email belongs to a Fourside account, you’ll receive a reset link. It expires in 30 minutes.</p>
        <p>Check your inbox and spam folder. If the email hasn’t arrived after a few minutes, check the address and try again.</p>
        <button className="link justify-self-start" onClick={() => setDone(false)}>Try another email</button>
      </div> :
        <Form className="panel max-w-lg" submit={token ? 'Reset password' : 'Send reset link'} action={async data => {
          if (token && data.get('password') !== data.get('confirm')) throw Error('The passwords do not match.')
          await http.post('/api/auth/' + (token ? 'reset' : 'forgot'), token ?
            { email: params.get('email'), token, password: data.get('password') } : { email: data.get('email') })
          if (token) {
            // Drop the reset fragment and refresh the browser's expired session state.
            window.location.replace('/login?passwordUpdated=1')
            return
          }
          setDone(true)
        }}>
          {token ? <>
            <Field label="New password" type="password" name="password" minLength={10} autoComplete="new-password" />
            <small>Use at least 10 characters with upper and lower case, a number and a symbol.</small>
            <Field label="Confirm password" type="password" name="confirm" autoComplete="new-password" />
          </> : <Field label="Account email" name="email" type="email" autoComplete="email" />}
        </Form>}
      {token && <a className="link block mt-5" href="/recover">Request a new link</a>}
      <Link className="link inline-block mt-5" to="/login">Back to login</Link>
    </Screen>
  )
}
