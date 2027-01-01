import { lazy, Suspense } from 'react'
import { createRoot } from 'react-dom/client'
import { useEffect, useRef, useState } from 'react'
import { QueryClientProvider } from '@tanstack/react-query'
import { BrowserRouter, Routes, Route, Link, NavLink, useLocation, Navigate } from 'react-router-dom'
import { TournamentBar } from './TournamentBar'
import { cupPath, localPreview, cache, logout, pages, restoreSession, useSession } from './api'
import { Home, Content } from './Home'
import './style.css'

const registration = () => import('./Registration')
const Register = lazy(() => registration().then((m) => ({ default: m.Register })))
const Verify = lazy(() => registration().then(m => ({default:m.Verify})))
const Recovery = lazy(() => registration().then(m => ({ default: m.Recovery })))
const SignIn = lazy(() => registration().then((m) => ({ default: m.SignIn })))
const Standings = lazy(() => import('./Standings').then((m) => ({ default: m.Standings })))
const Fixtures = lazy(() => import('./Fixtures').then((m) => ({ default: m.Fixtures })))
const PublicScoreboard = lazy(() => import('./Scoreboard').then((m) => ({ default: m.PublicScoreboard })))
const Spectator = lazy(() => import('./LiveAuction').then((m) => ({ default: m.Spectator })))
const Clubs = lazy(() => import('./Clubs').then(m=>({default:m.Clubs})))
const Dashboard = lazy(() => import('./Dashboard').then((m) => ({ default: m.Dashboard })))
const FanZone = lazy(() => import('./Community').then(m=>({default:m.FanZone})))
const Inbox = lazy(() => import('./Community').then(m=>({default:m.Inbox})))
const Devices = lazy(() => import('./Devices'))

function App() {
  const [dark, setDark] = useState(()=> {
    try {return localStorage.getItem('fourside.theme')==='dark'} catch {return false}
  })
  useEffect(()=>{
    document.documentElement.classList.toggle('dark-mode',dark)
    try {localStorage.setItem('fourside.theme',dark?'dark':'light')} catch { /* Private browsing */ }
  },[dark])
  const [open, setOpen] = useState(false)
  const menu = useRef<HTMLElement>(null)
  const toggle = useRef<HTMLButtonElement>(null)
  useEffect(() => {
    if (!open) return
    const closeOutside = (event: Event) => {
      const target = event.target as Node
      if (!menu.current?.contains(target) && !toggle.current?.contains(target)) setOpen(false)
    }
    function escape(event: KeyboardEvent) {
      if (event.key === 'Escape') {
        setOpen(false)
        toggle.current?.focus()
      }
    }
    const desktop = window.matchMedia('(min-width: 1181px)')
    const close = () => setOpen(false)
    desktop.addEventListener('change', close)
    document.addEventListener('keydown', escape)
    document.addEventListener('pointerdown', closeOutside)
    document.addEventListener('focusin', closeOutside)
    menu.current?.querySelector('a')?.focus({ preventScroll: true })
    return () => {
      desktop.removeEventListener('change', close)
      document.removeEventListener('keydown', escape)
      document.removeEventListener('pointerdown', closeOutside)
      document.removeEventListener('focusin', closeOutside)
    }
  }, [open])
  const location = useLocation()
  const session = useSession()
  const active = session === 'active'
  const [signOutWarning, setSignOutWarning] = useState('')
  async function signOut(everywhere = false) {
    const ok = await logout(everywhere)
    setSignOutWarning(ok ? '' : everywhere
      ? 'Signed out locally. Other devices may still be signed in. Reconnect and try Log out of all devices again.'
      : 'Signed out locally. The server could not confirm logout. You can remove this session from Manage devices on another browser.')
  }
  useEffect(() => {
    setOpen(false)
    window.scrollTo(0, 0)
  }, [location])
  if (session === 'checking' && /^\/(dashboard|inbox|devices|login|register)\/?$/i.test(location.pathname))
    return <main className="wrap my-8" role="status">Checking your session…</main>
  if (session === 'offline' && /^\/(dashboard|inbox|devices)\/?$/i.test(location.pathname))
    return (
      <main className="wrap my-8">
        <div role="alert">Couldn’t verify your session. Check your connection and try again.</div>
        <button className="btn mt-4" onClick={() => void restoreSession()}>Try again</button>
      </main>
    )
  return (
    <>
      {localPreview && (
          <div className="preview-notice">
            Local test mode · Sample fees only · Do not send money or use real payment details
          </div>
        )}
      <header id="top" className="league-header">
        <div className="wrap">
          <Link className="brand" to="/">
            <svg viewBox="0 0 44 46" aria-hidden="true">
              <path d="M1 4L22 0l21 4-3 25-18 16L4 29z" fill="var(--lime)" />
              <path d="M18 8h8L15 22h8l2-8h8l-2 8h4l-2 6h-4l-2 6h-8l2-6H6l1-6z" fill="var(--ink)" />
            </svg>
            Fourside
          </Link>
          <nav id="primary-menu" ref={menu} aria-label="Main" className={open ? 'visible' : ''}>
            <NavLink to="/">Home</NavLink>
            <NavLink to="/fixtures">Fixtures</NavLink>
            <NavLink to="/standings">Standings</NavLink>
            <NavLink to="/auction">Live auction</NavLink>
            {Object.entries(pages).map(([path, title]) => (
              <NavLink key={path} to={'/' + path}>
                {title}
              </NavLink>
            ))}
            {active && <NavLink to="/devices">Manage devices</NavLink>}
            <button className="theme-toggle" aria-label="Dark mode" aria-pressed={dark} onClick={()=>setDark(!dark)}>
              {dark?'☀':'☾'}<span className="min-[1181px]:hidden"> {dark?'Light':'Dark'} mode</span>
            </button>
          </nav>
          <div className="flex items-center gap-3 md:gap-5">
            {active ? (
              <>
                <Link className="font-bold text-sm" to="/dashboard">
                  Dashboard
                </Link>
                <button className="link text-sm" title="Log out of this browser" onClick={() => void signOut()}>
                  Log out
                </button>
              </>
            ) : session === 'checking' ? null : (
              <>
                <Link className="font-bold text-sm" to="/login">
                  Log in
                </Link>
                <Link className="btn lime" to="/register">
                  Register ↗
                </Link>
              </>
            )}
            <button
              className="min-[1181px]:hidden text-2xl"
              ref={toggle}
              aria-controls="primary-menu"
              aria-label={open ? 'Close menu' : 'Menu'}
              aria-expanded={open}
              onClick={() => setOpen(!open)}
            >
              {open ? '×' : '☰'}
            </button>
          </div>
        </div>
      </header>
      <TournamentBar active={active} />
      {signOutWarning && (
        <div role="alert" className="wrap mt-4">
          {signOutWarning}{' '}
          <button className="link" onClick={() => setSignOutWarning('')}>
            Dismiss
          </button>
        </div>
      )}
      <Suspense
        fallback={
          <main className="wrap my-8" role="status">
            Loading page…
          </main>
        }
      >
        <Routes>
          <Route path="/" element={<Home />} />
          {Object.keys(pages).map((slug) => (
            <Route key={slug} path={slug} element={<Content slug={slug as keyof typeof pages} />} />
          ))}
          <Route path="register" element={<Register />} />
          <Route path="verify" element={<Verify />} />
          <Route path="recover" element={<Recovery />} />
          <Route path="login" element={<SignIn />} />
          <Route path="scores/:id" element={<PublicScoreboard />} />
          <Route path="fixtures" element={<Fixtures />} />
          <Route path="standings" element={<Standings />} />
          <Route path="auction" element={<Spectator />} />
          <Route path="fans" element={<FanZone />} />
          <Route path="inbox" element={active ? <Inbox /> : <Navigate to="/login" replace />} />
          <Route path="teams" element={<Clubs/>}/>
          <Route path="dashboard" element={<Dashboard />} />
          <Route path="devices" element={active ? <Devices signOut={signOut} /> : <Navigate to="/login" replace />} />
          <Route path="*" element={<Navigate to="/" replace />} />
        </Routes>
      </Suspense>
    </>
  )
}

void restoreSession()
createRoot(document.getElementById('root')!).render(
  <QueryClientProvider client={cache}>
    <BrowserRouter basename={cupPath || '/'}>
      <App />
    </BrowserRouter>
  </QueryClientProvider>,
)
