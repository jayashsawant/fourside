import { lazy, useEffect, useRef, useState } from 'react'
import { KitEditor } from './Kit'
import { ProtectedImage } from './Queue'
import { MyEntry, type Entry } from './Roster'
import { Link, Navigate } from 'react-router-dom'
import { cache, http, useData, useSession, type Me } from './api'
import { Field, Form, Load, Screen } from './ui'
const Admin = lazy(() => import('./Admin').then((m) => ({ default: m.Admin })))
const ScoringDesk = lazy(() => import('./ScoringDesk').then((m) => ({ default: m.ScoringDesk })))
const LiveAuction = lazy(() => import('./LiveAuction').then((m) => ({ default: m.LiveAuction })))

export function Dashboard() {
  if (useSession() !== 'active') return <Navigate to="/login" replace />
  return <Account />
}

function Account() {
  const query = useData<Me>('/api/me', 30000)
  return (
    <Load query={query}>
      {(me) => {
        if (me.role === 'Admin') return <Admin />
        if (me.role === 'ScoreCounter')
          return (
            <Screen title="Scoring desk" kicker="ScoreCounter">
              <ScoringDesk />
            </Screen>
          )
        if (!me.status) return <Screen kicker={me.role} title="Join this tournament">
          <p>Your account has no registration in this tournament yet.</p>
          <Link className="btn mt-5" to={'/register?role='+me.role.toLowerCase()}>Register as {me.role.toLowerCase()}</Link>
        </Screen>
        if (me.status !== 'Approved' || !me.profile) {
          const title =
            me.status === 'Rejected'
              ? 'Registration rejected'
              : me.status === 'Pending'
                ? 'Waiting for admin approval'
                : 'Dashboard unavailable'
          return (
            <Screen kicker={me.role} title={title}>
              {me.status === 'Rejected' && <Form className="panel max-w-lg my-4" submit="Resubmit payment proof"
                action={async data => {await http.post('/api/me/resubmit', data); await query.refetch()}}>
                <p>Correct your existing proof. Do not pay again.</p>
                <Field name="transactionId" label="Transaction ID" maxLength={100} />
                <Field name="screenshot" type="file" label="Payment screenshot up to 500 KB" accept="image/png,image/jpeg,image/webp" />
              </Form>}
              <p>{me.rejectionReason || 'Check back here for an update to your account.'}</p>
              <button className="btn mt-6" disabled={query.isFetching} onClick={() => query.refetch()}>
                {query.isFetching ? 'Checking…' : 'Check status'}
              </button>
            </Screen>
          )
        }
        if (me.role === 'Owner') return <><Notices me={me}/><OwnerDashboard me={me} name={me.profile.fullName} /></>
        return (
          <Screen title="Player dashboard" kicker="Registration approved">
            <Notices me={me}/>
            <div className="split">
              <section className="panel grid gap-2">
                <h2>{me.profile.fullName}</h2>
                <p>{me.email}</p>
                <p>{me.profile.phone}</p>
                {me.profile.position && <p>Position &middot; {me.profile.position}</p>}
                {me.profile.jerseySize && <p>Jersey &middot; {me.profile.jerseySize}</p>}
                <MyEntry player />
              </section>
            </div>
          </Screen>
        )
      }}
    </Load>
  )
}

function OwnerDashboard({ me, name }: { me: Me; name: string }) {
  const team = me.franchise
  const entry = useData<Entry>('/api/me/entry', 30000).data
  const squad = entry?.team
  const owner = team?.ownerName.trim() || name
  const initials = (team?.name || owner).trim().split(/\s+/).slice(0, 2).map(word => word[0]).join('')
  return (
    <main className="wrap owner-home">
      <section className="club-banner">
        <svg className="club-pitch" aria-hidden="true" viewBox="0 0 480 300" fill="none" stroke="currentColor" strokeWidth="3">
          <rect x="2" y="2" width="476" height="296" rx="6" />
          <path d="M240 2v296 M2 65h82v170H2 M478 65h-82v170h82 M2 109h33v82H2 M478 109h-33v82h33" />
          <circle cx="240" cy="150" r="56" />
          <circle cx="240" cy="150" r="4" fill="currentColor" />
        </svg>
        <div className="club-title">
          {entry?.hasImage ? (
            <div className="club-logo"><ProtectedImage url="/api/me/entry/image" alt="Team logo" /></div>
          ) : <span className="club-badge" aria-hidden="true">{initials}</span>}
          <div>
            <div className="label">Team owner</div>
            <h1>{owner}</h1>
            <strong>{team?.name || 'Franchise pending'}</strong>
          </div>
        </div>
        {squad && (
          <dl className="club-stats">
            <div><dt>Points left</dt><dd>{squad.balance?.toLocaleString('en-IN') ?? 'Unset'}</dd></div>
            <div><dt>Spent</dt><dd>{squad.spent.toLocaleString('en-IN')}</dd></div>
            <div><dt>Squad</dt><dd>{squad.players.length} / {squad.capacity}</dd></div>
          </dl>
        )}
      </section>
      <div className="club-links">
        <a href="#bidding">Auction</a>
        <a href="#squad">My squad</a>
        {team && <a href="#franchise">Edit franchise</a>}
      </div>
      <div id="bidding"><LiveAuction mode="owner" /></div>
      <div className="split">
        <section id="squad" className="panel">
          <MyEntry player={false} />
          <details className="mt-5">
            <summary className="cursor-pointer font-bold">Account details</summary>
            <p>{me.email}</p>
            <p>{me.profile?.phone}</p>
          </details>
        </section>
        {team && (
          <div id="franchise" className="grid gap-5">
            <KitEditor />
            <Form
              className="panel"
              submit="Save franchise"
              success="Franchise updated."
              action={async (data) => {
                await http.put('/api/owner/franchise', Object.fromEntries(data))
                await cache.invalidateQueries({
                  predicate: (q) => String(q.queryKey[0]).startsWith('/api/me') || q.queryKey[0] === '/api/auction/live',
                })
              }}
            >
              <h2>My franchise</h2>
              <Field name="name" label="Team name" defaultValue={team.name} />
              <Field name="ownerName" label="Owner name" defaultValue={team.ownerName} />
              <Field
                name="ownerContactNumber"
                type="tel"
                label="Contact number"
                defaultValue={team.ownerContactNumber}
              />
            </Form>
          </div>
        )}
      </div>
      <a className="link inline-block mt-6" href="#bidding">Back to auction &uarr;</a>
    </main>
  )
}

function Notices({me}:{me:Me}){
  const entry = useData<Entry>('/api/me/entry',30000).data
  const schedule = useData<import('./Fixtures').Schedule>('/api/public/fixtures',30000).data
  const team = entry?.team
  const next = team && schedule?.matches.find(m=>!m.completed && (m.home.id===team.id||m.away.id===team.id))
  const changes = [me.status==='Approved'?'Registration approved':'',team ? 'Squad · '+team.name : 'Waiting for a team',
    next && (next.started ? 'Match live' : 'Next kickoff · '+new Date(next.kickoff).toLocaleString('en-IN',{timeZone:'Asia/Kolkata'})+' IST')].filter(Boolean).join('   /   ')
  const prior = useRef(changes)
  const [hidden,hide] = useState(false)
  useEffect(()=>{if(prior.current!==changes){prior.current=changes;hide(false)}},[changes])
  return hidden?null:<aside className="wrap mb-4 flex gap-4 justify-between flex-wrap" aria-live="polite">
    <span>{changes}</span>
    {next && <Link className="link" to={'/scores/'+next.id}>Match details</Link>}
    <button className="link" onClick={()=>hide(true)}>Dismiss</button>
  </aside>
}
