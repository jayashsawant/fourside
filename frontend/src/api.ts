import axios from 'axios'
import { QueryClient, useQuery } from '@tanstack/react-query'
import { useSyncExternalStore } from 'react'

export type Status = 'Pending' | 'Approved' | 'Rejected'
export type Role = 'Player' | 'Owner' | 'Admin' | 'ScoreCounter'
export interface Settings {
  demo?: boolean
  playerRegistrationFee: number
  ownerFranchiseFee: number
  squadSize: number
  playingTeamSize: number
  maxTeams: number
  paymentUpiId: string
  paymentQrImageUrl: string | null
  registrationOpen: boolean
}
export interface Profile {
  fullName: string
  phone: string
  position?: string
  jerseySize?: string
}
export interface Franchise {
  name: string
  ownerName: string
  ownerContactNumber: string
}
export interface Me {
  email: string
  role: Role
  status: Status | null
  rejectionReason?: string
  profile?: Profile
  franchise?: Franchise
}
export interface Row {
  id: string
  email: string
  type: Role
  status: Status
  transactionId: string
  isDemo: boolean
  emailConfirmed: boolean
  hasProof: boolean
  amountDeclared: number
  submittedAt: string
  rejectionReason?: string
}
export interface Details {
  registration: Row
  profile: Profile
  screenshotUrl: string
}
export interface Page {
  title: string
  body: string
}
export const pages = { about: 'About', 'tournament-details': 'Tournament details', rules: 'Rules' }
export const money = (n: number) => '₹' + n.toLocaleString('en-IN')
export const cupPath = window.location.pathname.match(/^\/cup\/[\da-f-]{36}(?=\/|$)/i)?.[0] ?? ''
export const server = (import.meta.env.VITE_API_URL || (import.meta.env.PROD ? window.location.origin : 'http://localhost:5080')).replace(/\/$/, '')
export const origin = server + cupPath
export const localPreview = import.meta.env.VITE_TEST_MODE === 'true' && origin === 'http://localhost:5097'
export const http = axios.create({ baseURL: origin, timeout: 20000, allowAbsoluteUrls: false })
export const cache = new QueryClient({ defaultOptions: { queries: { retry: (count, error) => count < 2 && axios.isAxiosError(error) &&
  (!error.response || [502,503,504].includes(error.response.status)) } } })

// Only the auth endpoints need cookies. Keep access tokens out of browser storage.
const auth = axios.create({ baseURL: server + '/api/auth', timeout: 15000, withCredentials: true })
type Access = { token: string; expiresAt: string; sessionId: string }
type SessionState = 'checking' | 'active' | 'guest' | 'expired' | 'offline'
let access: Access | undefined
let state: SessionState = 'checking'
let timer: number
let refreshing: Promise<void> | undefined
const signedOut = 'fourside.signedOut:' + server
// Some privacy settings disable localStorage. Token handling must still work.
function signOutMarker(value?: boolean) {
  try {
    if (value === true) localStorage.setItem(signedOut, '1')
    if (value === false) localStorage.removeItem(signedOut)
    return localStorage.getItem(signedOut) === '1'
  } catch {
    return false
  }
}
const listeners = new Set<() => void>()
function subscribe(callback: () => void) {
  listeners.add(callback)
  return () => {
    listeners.delete(callback)
  }
}
export function useSession() {
  return useSyncExternalStore(subscribe, () => state)
}
function update(next: SessionState, data?: Access) {
  clearTimeout(timer)
  if (access && access.sessionId !== data?.sessionId) cache.clear()
  access = data
  state = next
  if (data) {
    const remaining = Date.parse(data.expiresAt) - Date.now()
    // During the last minute of the absolute session, wait for expiry.
    timer = window.setTimeout(restoreSession, Math.max(1000, remaining > 60000 ? remaining - 60000 : remaining))
  }
  listeners.forEach((fn) => fn())
}

// Tabs share one rotating cookie. Serialize changes to it, including login and logout.
function exclusive<T>(work: () => Promise<T>): Promise<T> {
  return navigator.locks ? navigator.locks.request('fourside.auth', work) : work()
}
async function renew() {
  const headers = { 'X-Fourside-Refresh': '1', 'X-Refresh-Attempt': crypto.randomUUID() }
  const request = () => auth.post<Access>('refresh', null, { headers })
  try { return await request() }
  catch (error) {
    if (!axios.isAxiosError(error) || error.response || !navigator.onLine) throw error
    return request()
  }
}

export function restoreSession() {
  if (refreshing) return refreshing
  const previous = access
  if (!previous) update('checking')
  refreshing = exclusive(async () => {
    if (access !== previous) return
    if (signOutMarker()) return update('guest')
    try {
      const { data } = await renew()
      if (access !== previous) return
      if (previous && previous.sessionId !== data.sessionId) return update('expired')
      update('active', data)
    } catch (error) {
      if (access !== previous) return
      if (axios.isAxiosError(error) && error.response?.status === 401) {
        update(previous ? 'expired' : 'guest')
      } else if (previous && Date.parse(previous.expiresAt) > Date.now()) {
        timer = window.setTimeout(restoreSession, 10000)
      } else {
        update('offline')
      }
    }
  }).finally(() => { refreshing = undefined })
  return refreshing
}

export async function login(values: object) {
  await exclusive(async () => {
    const { data } = await auth.post<Access>('login', values)
    signOutMarker(false)
    update('active', data)
  })
}
export async function logout(everywhere = false) {
  const previous = access
  // A non-secret flag prevents automatic sign-in if logout fails while offline.
  signOutMarker(true)
  update('guest')
  if (!previous) return true
  return exclusive(async () => {
    const revoke = (jwt: string) => auth.post(everywhere ? 'logout-all' : 'logout', null, {
      headers: { Authorization: 'Bearer ' + jwt },
    })
    try {
      await revoke(previous.token)
      return true
    } catch (error) {
      if (!axios.isAxiosError(error) || error.response?.status !== 401) return false
      try {
        const { data } = await renew()
        if (data.sessionId !== previous.sessionId) return false
        await revoke(data.token)
        return true
      } catch {
        return false
      }
    }
  })
}
window.addEventListener('storage', (e) => {
  if (e.key === signedOut && e.newValue) update('guest')
})
window.addEventListener('online', () => {
  if (state === 'offline') void restoreSession()
})

http.interceptors.request.use((config) => {
  if (access && !config.headers.Authorization && !config.url?.startsWith('/api/public/')) {
    config.headers.Authorization = 'Bearer ' + access.token
    Object.assign(config, { sessionId: access.sessionId })
  }
  return config
})
http.interceptors.response.use(
  (r) => r,
  async (error) => {
    const request = error.config
    if (error.response?.status !== 401 || !access || request?.sessionId !== access.sessionId || request.retried)
      throw error
    // A background tab may have slept past the timer. Retry once, only for the same login.
    if (request.headers.Authorization === 'Bearer ' + access.token) await restoreSession()
    if (!access || access.sessionId !== request.sessionId || request.headers.Authorization === 'Bearer ' + access.token)
      throw error
    request.headers.Authorization = 'Bearer ' + access.token
    return http.request({ ...request, retried: true })
  },
)
export function message(error: unknown) {
  if (!axios.isAxiosError(error)) return error instanceof Error ? error.message : 'Please try again.'
  if (!error.response) return 'Cannot reach the server. Check your connection and retry.'
  const { data, status } = error.response
  if (status === 429) {
    const seconds = Number(error.response.headers['retry-after']) || 60
    return 'Too many attempts. Try again in ' + seconds + ' seconds.'
  }
  if (status === 413) return 'Image too large. Choose a smaller file.'
  return String(
    data?.detail ||
      Object.values(data?.errors || {}).flat()[0] ||
      data?.title ||
      'Request failed. Please try again.',
  )
}
export function useData<T>(path: string, interval = 0, enabled = true) {
  return useQuery({
    enabled,
    queryKey: [path],
    queryFn: async ({ signal }) => (await http.get<T>(path, { signal })).data,
    refetchInterval: interval || false,
  })
}
export const settingsPath = '/api/public/settings'
