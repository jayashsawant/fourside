import { useState } from 'react'
import { Link } from 'react-router-dom'
import { cache, cupPath, http, money, useData } from './api'
import { Field, Form, Load } from './ui'
import { cupLink, cupsPath, type Cup } from './TournamentBar'

export function Cups(){
  const query=useData<Cup[]>(cupsPath)
  return <div className="split">
    <section className="panel">
      <h2>All tournaments</h2>
      <p>Open a separate dashboard for each event. Sign-in and site administrators are shared.</p>
      <Load query={query}>{cups=>cups.map(c=>
        <a key={c.cupId} className="cup-line" href={cupLink(c.cupId)+'/dashboard?section=Tournaments'}>
          <strong>{c.name}</strong>
          <small>{c.demo?'Test · ':''}{cupLink(c.cupId)===cupPath?'Current':'Open ↗'}</small>
        </a>)}</Load>
    </section>
    <Form className="panel" submit="Create and open settings" action={async data=>{
      const {data:id}=await http.post<string>('/api/admin/cups',{name:data.get('name'),demo:data.has('demo')})
      location.assign(cupLink(id)+'/dashboard?section=Settings')
    }}>
      <h2>New tournament</h2>
      <p>Start with empty registrations, teams, results and accounts for this event. Registration starts closed.</p>
      <Field name="name" label="Tournament name" minLength={2} maxLength={100}/>
      <label><input type="checkbox" name="demo"/> Test tournament</label>
      <small>Test mode keeps all entries and financial reports simulated. This choice is permanent.</small>
    </Form>
  </div>
}

type Check = {maxTeams:number;autoDelay:boolean;auctionAt:string|null;delayWarning:string|null
  teams:{name:string;missing:number}[];conflicts:string[];available:number;published:number;upcoming:number}
const readiness='/api/admin/readiness'
function india(date:string|null){
  return date?new Date(Date.parse(date)+330*60000).toISOString().slice(0,16):''
}
export function Readiness(){
  const query=useData<Check>(readiness,30000)
  return <Load query={query}>{s=>{
    const short=s.teams.filter(t=>t.missing>0)
    const needed=short.reduce((n,t)=>n+t.missing,0)
    return <section className="panel mb-5">
      <div className="flex justify-between flex-wrap items-center gap-3">
        <h2>Event readiness</h2>
        <Link className="link" to="?section=Fixtures">{s.published?s.upcoming+' matches left':'Plan fixtures'} ↗</Link>
      </div>
      <div className="cup-stats">
        <div>Missing owners<b>{Math.max(0,s.maxTeams-s.teams.length)}</b></div>
        <div>Incomplete squads<b>{short.length}</b></div>
        <div>Unassigned players<b>{s.available}</b></div>
        <div>Fixture conflicts<b>{s.conflicts.length}</b></div>
      </div>
      {!!short.length && <details><summary>{needed} open player places across existing teams</summary>
        {short.map((t,i)=><p key={i}>{t.name} · {t.missing} needed</p>)}</details>}
      {s.delayWarning && <div role="alert">{s.delayWarning}</div>}
      {s.conflicts.map((c,i)=><div key={i} role="alert">{c}</div>)}
      <details className="mt-4"><summary>Auction reminders and automatic delays</summary>
        <Form className="mt-4" submit="Save event controls" success="Event controls saved." action={async data=>{
          const auction=data.get('at')
          await http.put('/api/admin/controls',{autoDelay:data.has('shift'),auctionAt:auction?auction+':00+05:30':null})
          await query.refetch()
        }}>
          <Field type="datetime-local" label="Auction starts (IST)" name="at" optional defaultValue={india(s.auctionAt)}/>
          <small>A reminder appears in the notification centre 24 hours before bidding.</small>
          <label><input type="checkbox" name="shift" defaultChecked={s.autoDelay}/> Shift later kickoffs after a late finish</label>
          <p>On a single pitch, preserve the planned break and shift the rest of that day, including playoff reservations. Check multi-venue or overnight delays manually.</p>
        </Form>
      </details>
    </section>
  }}</Load>
}

type Entry={id:string;name:string;type:string;amountDeclared:number;isDemo:boolean;refunded:number}
type Accounts={demo:boolean;players:number;owners:number;sponsors:number;refunds:number;expenses:number;net:number
  rows:Entry[];receipts:Entry[];lines:{kind:string;memo:string;amount:number;created:string;registrationId:string|null}[]}
const finance='/api/admin/finance'
export function Finance(){
  const query=useData<Accounts>(finance)
  const [kind,setKind]=useState('Expense')
  const [requestId,renew]=useState(()=>crypto.randomUUID())
  const [restore,setRestore]=useState(false)
  const [role,setRole]=useState('Player')
  const [ids,pick]=useState<string[]>([])
  return <Load query={query}>{a=>{
    const eligible=a.rows.filter(r=>r.type===role && r.isDemo===restore && !a.lines.some(l=>l.registrationId===r.id))
    return <div className="grid gap-5">
      <section className="panel">
        <div className="label">{a.demo?'Simulated report':'Event report'}</div>
        <h2>{a.net<0?'Loss':'Profit'} · {money(Math.abs(a.net))}</h2>
        <div className="cup-stats">
          {Object.entries({'Player fees':a.players,'Owner fees':a.owners,'Sponsors':a.sponsors,'Expenses':a.expenses,'Refunds':a.refunds})
            .map(([label,n])=><div key={label}>{label}<b>{money(n)}</b></div>)}
        </div>
        <small>{a.demo?'All amounts here are simulated.':a.rows.filter(r=>r.isDemo).length+' test registrations excluded. Fees include approved entries only.'}</small>
      </section>
      <div className="split">
        <Form className="panel" submit={'Record '+kind.toLowerCase()} key={requestId} action={async data=>{
          await http.post(finance,{requestId,kind,amount:Number(data.get('amount')),memo:data.get('memo'),registrationId:data.get('entry')||null})
          renew(crypto.randomUUID())
          pick([])
          await query.refetch()
        }}>
          <h2>New entry</h2>
          <label>Entry type<select value={kind} onChange={e=>setKind(e.target.value)}>
            <option>Expense</option><option value="Sponsor">Sponsorship income</option><option>Refund</option>
          </select></label>
          {kind==='Refund' && <label>Registration<select name="entry" required>
            <option value="">Select entry</option>
            {a.receipts.filter(r=>r.refunded<r.amountDeclared).map(r=>
              <option key={r.id} value={r.id}>{r.name} · {r.type} · {money(r.amountDeclared-r.refunded)} left</option>)}
          </select></label>}
          <Field name="memo" label="Description" maxLength={150} placeholder={kind==='Expense'?'Turf, referees, trophies…':'Reference or reason'}/>
          <Field type="number" name="amount" min="0.01" step="0.01" max="99999999" label="Amount (₹)"/>
          <small>Record completed transactions only. Recording a refund does not transfer money.</small>
        </Form>
        <section className="panel">
          <h2>Ledger</h2>
          {!a.lines.length && <p>No expenses, sponsorships or refunds recorded.</p>}
          <div className="cup-scroll">{a.lines.map((l,i)=><div className="cup-line" key={i}>
            <div><small>{l.kind} · {new Date(l.created).toLocaleDateString('en-IN')}</small>
              <p>{l.memo} {a.rows.find(r=>r.id===l.registrationId)?.name}</p></div>
            <b>{money(l.amount)}</b>
          </div>)}</div>
        </section>
      </div>
      {!a.demo && <details className="panel"><summary>Separate test registrations from real fees</summary>
        <Form className="mt-4" submit={(restore?'Restore real fees for ':'Exclude test fees for ')+ids.length+' entries'} action={async()=>{
          if(!ids.length) throw Error('Select at least one registration.')
          await http.put(finance+'/classify',{ids,demo:!restore})
          pick([])
          await cache.invalidateQueries()
        }}>
          <p>Only the fee report changes. Registration, auction eligibility and submitted amounts stay intact. Refunded entries are locked.</p>
          <div className="split"><label>Group<select value={role} onChange={e=>{setRole(e.target.value);pick([])}}>
            <option>Player</option><option>Owner</option></select></label>
            <label>Show<select value={String(restore)} onChange={e=>{setRestore(e.target.value==='true');pick([])}}>
              <option value="false">Included fees</option><option value="true">Excluded test fees</option></select></label></div>
          <button className="link" type="button" onClick={()=>pick(ids.length?[]:eligible.map(r=>r.id))}>{ids.length?'Clear selection':'Select all '+eligible.length}</button>
          <div className="cup-scroll">{eligible.map(r=><label key={r.id} className="cup-line">
            <span><input type="checkbox" checked={ids.includes(r.id)} onChange={e=>pick(e.target.checked?[...ids,r.id]:ids.filter(id=>id!==r.id))}/> {r.name}</span>
            <span>{money(r.amountDeclared)}</span>
          </label>)}</div>
        </Form>
      </details>}
    </div>
  }}</Load>
}
