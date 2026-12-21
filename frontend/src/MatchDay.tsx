import { useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { http, useData, message, cache } from './api'
import { Form, Load } from './ui'
import type { Schedule } from './Fixtures'

type Person = {userId:string; name:string; team:string|null; checkedIn:string|null; position:string; number:number|null; withdrawn:boolean}
type Choice = {id:string; name:string; starter:boolean; keeper:boolean; captain:boolean; suspended:boolean; position:string}
type Sheet = {version:string; limit:number; players:Choice[]; locked:boolean}
const attendance = '/api/admin/attendance'

function RegisterDesk({teams}:{teams:Schedule['teams']}) {
  const query = useData<Person[]>(attendance,30000)
  const [filter, setFilter] = useState('')
  const [search, setSearch] = useState('')
  const [out, setOut] = useState('')
  const toggle = useMutation({
    mutationFn:(p:Person)=>http.put(attendance+'/'+p.userId,JSON.stringify(!p.checkedIn),{headers:{'Content-Type':'application/json'}}),
    onSuccess:async()=>{await query.refetch()}
  })
  return <Load query={query}>{people=>{
    const active = people.filter(p=>!p.withdrawn)
    const free = active.filter(p=>!p.team)
    const rows = people.filter(p=>(!filter || (filter==='free' ? free.includes(p) : filter==='absent' ? !p.checkedIn && !p.withdrawn : p.team===filter))
      && (p.name+' #'+p.number).toLowerCase().includes(search.trim().toLowerCase()))
    return <section className="panel">
      <h2>Attendance · {active.filter(p=>p.checkedIn).length} of {active.length} present</h2>
      <div className="grid sm:grid-cols-2 gap-3 mb-4">
        <label>Find a member<input type="search" placeholder="Name or number" value={search} onChange={e=>setSearch(e.target.value)} /></label>
        <label>Show<select value={filter} onChange={e=>setFilter(e.target.value)}>
          <option value="">All registrations</option><option value="absent">Not checked in</option>
          <option value="free">Available reserves ({free.length})</option>
          {teams.map(t=><option key={t.id} value={t.id}>{t.name}</option>)}
        </select></label>
      </div>
      {toggle.isError && <p role="alert">{message(toggle.error)}</p>}
      <div className="max-h-[32rem] overflow-auto">
        {rows.map(p=><div key={p.userId} className="py-3 border-t border-stone-200">
          <div className="flex flex-wrap gap-3 items-center justify-between">
            <div><strong>{p.number && '#'+p.number+' · '}{p.name}</strong>
              <p className="text-sm">{teams.find(t=>t.id===p.team)?.name || (p.withdrawn?'Withdrawn':'Reserve')} · {p.position}</p></div>
            {!p.withdrawn && <div className="flex items-center gap-4">
              {p.number && p.team && <button className="link" onClick={()=>setOut(out===p.userId?'':p.userId)}>{out===p.userId?'Cancel':'Replace'}</button>}
              <button className={'btn '+(p.checkedIn?'lime':'outlineBtn')} aria-pressed={!!p.checkedIn} disabled={toggle.isPending}
                onClick={()=>toggle.mutate(p)}>{p.checkedIn?'Present ✓':'Check in'}</button>
            </div>}
          </div>
          {p.team && out===p.userId && <Form className="mt-4" submit="Confirm replacement" action={async data=>{
            await http.post('/api/admin/replace',{outgoing:p.userId,incoming:data.get('incoming'),teamId:p.team})
            setOut('')
            await cache.invalidateQueries()
          }}>
            <p>{p.name} will withdraw for this tournament. The team keeps its original auction cost.</p>
            <label>Available reserve<select name="incoming" required defaultValue="">
              <option value="">Choose a replacement</option>
              {free.map(r=><option key={r.userId} value={r.userId}>{r.name} · {r.position} {r.checkedIn?'✓':''}</option>)}
            </select></label>
          </Form>}
        </div>)}
        {!rows.length && <p>No matching members.</p>}
      </div>
    </section>
  }}</Load>
}

type LineupProps = {
  url: string
  name: string
  setSaving: (saving: boolean) => void
}

function Selection({ sheet, url, name, setSaving }: LineupProps & { sheet: Sheet }) {
  const starters = sheet.players.filter(p => p.starter && !p.suspended)
  const [ids, setIds] = useState(() => starters.map(p => p.id))
  const [roles, setRoles] = useState({
    captain: starters.find(p => p.captain)?.id || '',
    keeper: starters.find(p => p.keeper)?.id || '',
  })
  const dirty = starters.length !== ids.length || starters.some(p => !ids.includes(p.id)) ||
    roles.captain !== (starters.find(p => p.captain)?.id || '') ||
    roles.keeper !== (starters.find(p => p.keeper)?.id || '')
  const ready = ids.length === sheet.limit && !!roles.captain && !!roles.keeper

  function toggle(id: string, checked: boolean) {
    setIds(checked ? [...ids, id] : ids.filter(value => value !== id))
    if (!checked) setRoles({
      captain: roles.captain === id ? '' : roles.captain,
      keeper: roles.keeper === id ? '' : roles.keeper,
    })
  }

  async function save() {
    setSaving(true)
    try {
      await http.put(url, { version: sheet.version, starters: ids, ...roles })
      // Both sides share the fixture version. Refresh both before enabling the next save.
      await cache.invalidateQueries()
    } finally {
      setSaving(false)
    }
  }

  return <Form submit={'Save ' + name + ' lineup'} action={save} success={name + ' lineup saved.'}>
    <div className="flex flex-wrap items-center justify-between gap-2">
      <strong>Starters · {ids.length} / {sheet.limit}</strong>
      <span aria-live="polite" className="text-sm font-bold">
        {dirty ? 'Unsaved changes' : ready ? '✓ Saved' : 'Not saved'}
      </span>
    </div>
    {sheet.players.map(p => <label key={p.id} className="pick">
      <input type="checkbox" disabled={p.suspended || (!ids.includes(p.id) && ids.length >= sheet.limit)}
        checked={ids.includes(p.id)} onChange={e => toggle(p.id, e.target.checked)} />
      {p.name}<small>{p.suspended ? 'Suspended' : p.position}</small>
    </label>)}
    {(['captain', 'keeper'] as const).map(k => <label key={k}>{k === 'captain' ? 'Captain' : 'Goalkeeper'}
      <select required name={k} value={roles[k]} onChange={e => setRoles({ ...roles, [k]: e.target.value })}>
        <option value="">Select a starter</option>
        {sheet.players.filter(p => ids.includes(p.id)).map(p => <option key={p.id} value={p.id}>{p.name}</option>)}
      </select>
    </label>)}
  </Form>
}

function Picks({ side, ...props }: LineupProps & { side: string }) {
  const query = useData<Sheet>(props.url)
  return <section className="match-lineup" aria-label={side + ' lineup for ' + props.name}>
    <h3><small>{side}</small>{props.name}</h3>
    <Load query={query}>{sheet => {
      if (sheet.locked) return <p>Match lineup locked.</p>
      // A save on the other side changes the version but must preserve this team's draft.
      return <Selection key={JSON.stringify(sheet.players)} sheet={sheet} {...props} />
    }}</Load>
  </section>
}

export function MatchDay({ team }: { team?: string }) {
  const query = useData<Schedule>('/api/public/fixtures', 30000)
  const [fixtureId, choose] = useState('')
  const [saving, setSaving] = useState(false)
  return <Load query={query}>{({ teams, matches }) => {
    const games = matches.filter(m => !m.started && !m.completed && (!team || m.home.id === team || m.away.id === team))
    const game = games.find(m => m.id === fixtureId)
    return <div className="grid gap-5">
      {!team && <RegisterDesk teams={teams} />}
      <section className="panel min-w-0">
        <h2>Match lineups</h2>
        <label className="mb-4">Upcoming fixture
          <select value={game?.id ?? ''} disabled={saving || !games.length} onChange={e => choose(e.target.value)}>
            <option value="">{games.length ? 'Select a fixture' : 'No upcoming fixtures'}</option>
            {games.map(m => <option key={m.id} value={m.id}>
              {new Date(m.kickoff).toLocaleString('en-IN', { timeZone: 'Asia/Kolkata', dateStyle: 'medium', timeStyle: 'short' })} IST · {m.home.name} vs {m.away.name}
            </option>)}
          </select>
        </label>
        {game && <fieldset className="match-lineups" disabled={saving}>
          {[game.home, game.away].filter(t => !team || team === t.id).map(t =>
            <Picks key={game.id + t.id} side={t.id === game.home.id ? 'Home' : 'Away'} name={t.name}
              url={'/api/lineups/' + game.id + '/' + t.id} setSaving={setSaving} />)}
        </fieldset>}
      </section>
    </div>
  }}</Load>
}
