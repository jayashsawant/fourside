import { MatchDay } from './MatchDay'
import { TeamFixtures } from './Fixtures'
import { useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { cache, http, message, useData } from './api'
import { Field, Form, Load } from './ui'
import { ProtectedImage } from './Queue'

interface Team {
  id: string
  name: string
  owner: string
  ownerId: string
  hasLogo: boolean
  lineupVersion: string
  capacity: number
  playingTeamSize: number
  budget: number | null
  balance: number | null
  spent: number
  players: {
    userId: string
    name: string
    position: string
    auctionNumber: number | null
    isOwner: boolean
    isStarter: boolean
    isCaptain: boolean
    salePrice: number | null
  }[]
}
export interface Squads {
  withdrawn: number
  capacity: number
  squads: Team[]
}
export interface Entry {
  auctionNumber?: number
  hasImage: boolean
  team?: Team
}

export function refresh() {
  return cache.invalidateQueries({ predicate: (q) => /^\/api\/(admin|me)/.test(String(q.queryKey[0])) })
}

export function Media({ base, hasImage, player }: { base: string; hasImage: boolean; player: boolean }) {
  const label = player ? 'Player photo' : 'Franchise logo'
  return (
    <Form
      action={async (data) => {
        if ((data.get('image') as File).size > 512000) throw Error('Choose an image up to 500 KB.')
        await http.put(base + '/image', data)
        await refresh()
      }}
      submit={player ? 'Save photo' : 'Save logo'}
      success="Image saved."
    >
      {hasImage && (
        <div className="avatar">
          <ProtectedImage url={base + '/image'} alt={label} />
        </div>
      )}
      <Field
        label={label + ' · 500 KB maximum'}
        name="image"
        type="file"
        accept="image/png,image/jpeg,image/webp"
      />
    </Form>
  )
}

function LineupEditor({ team, admin, done }: { team: Team; admin: boolean; done: (saved: boolean) => void }) {
  const [starters, setStarters] = useState(team.players.filter((p) => p.isStarter).map((p) => p.userId))
  const [captain, setCaptain] = useState(team.players.find((p) => p.isCaptain)?.userId ?? '')
  const limit = team.playingTeamSize
  const [version] = useState(team.lineupVersion)
  const save = useMutation({
    mutationFn: async () => {
      const base = admin ? '/api/admin' : '/api/me/entry'
      await http.put(base + '/squads/' + team.id + '/lineup', {
        starters,
        captainId: captain || null,
        version,
      })
    },
    onSuccess: async () => {
      await refresh()
      done(true)
    },
  })
  function toggle(id: string) {
    save.reset()
    if (starters.includes(id)) {
      setStarters(starters.filter((s) => s !== id))
      if (captain === id) setCaptain('')
    } else setStarters([...starters, id])
  }
  return (
    <fieldset className="grid gap-4" disabled={save.isPending}>
      <legend className="font-bold mb-2">
        Starting lineup · {starters.length} / {limit}
      </legend>
      <p>Choose up to {limit} starters. Other players stay on the bench.</p>
      {team.players.map((p) => {
        const checked = starters.includes(p.userId)
        return (
          <label className="pick" key={p.userId}>
            <input
              type="checkbox"
              checked={checked}
              disabled={!checked && starters.length >= limit}
              onChange={() => toggle(p.userId)}
            />
            <span>
              {!p.isOwner && `#${p.auctionNumber} · `}{p.name}
            </span>
            <small>{p.position}</small>
          </label>
        )
      })}
      <label>
        Captain
        <select value={captain} onChange={(e) => setCaptain(e.target.value)}>
          <option value="">No captain selected</option>
          {team.players
            .filter((p) => starters.includes(p.userId))
            .map((p) => (
              <option key={p.userId} value={p.userId}>
                {p.name} · {p.isOwner ? 'Owner' : '#' + p.auctionNumber}
              </option>
            ))}
        </select>
      </label>
      {save.isError && <div role="alert">{message(save.error)}</div>}
      {version !== team.lineupVersion && !save.isPending && (
        <p role="alert">Another editor updated this lineup.</p>
      )}
      <div className="flex gap-4 flex-wrap">
        <button className="btn" onClick={() => save.mutate()} disabled={version !== team.lineupVersion}>
          {save.isPending ? 'Saving…' : 'Save lineup'}
        </button>
        <button
          className="link"
          onClick={async () => {
            await refresh()
            done(false)
          }}
        >
          Cancel and reload
        </button>
      </div>
    </fieldset>
  )
}

function Roster({
  team,
  canEdit,
  admin = false,
  number,
}: {
  team: Team
  canEdit: boolean
  admin?: boolean
  number?: number
}) {
  const [editing, setEditing] = useState(false)
  const [saved, setSaved] = useState(false)
  const starters = team.players.filter((p) => p.isStarter)
  const bench = team.players.filter((p) => !p.isStarter)
  const me = !admin && team.players.find((p) => canEdit ? p.isOwner : p.auctionNumber === number)
  const slots = team.capacity - team.players.length
  function list(players: Team['players']) {
    return (
      <ul className="divide-y divide-stone-200">
        {players.map((p) => (
          <li className="roster-player" key={p.userId}>
            <b>{p.isOwner ? 'Owner' : '#' + p.auctionNumber}</b>
            <div>
              <strong>
                {p.name}
                {p.isCaptain && (
                  <span className="captain" title="Captain">
                    C
                  </span>
                )}
              </strong>
                {!p.isOwner && <p>{p.position}</p>}
            </div>
            <small>{p.isOwner ? 'Playing owner' : p.salePrice != null ? p.salePrice.toLocaleString('en-IN') + ' pts' : 'Manual'}</small>
          </li>
        ))}
      </ul>
    )
  }
  return (
    <div className="grid gap-4 mt-4">
      <div className="team-report">
        <div>
          <small>Squad</small>
          <strong>
            {team.players.length}/{team.capacity}
          </strong>
        </div>
        <div>
          <small>Spent</small>
          <strong>{team.spent.toLocaleString('en-IN')}</strong>
        </div>
        <div>
          <small>Points left</small>
          <strong>{team.balance?.toLocaleString('en-IN') ?? '—'}</strong>
        </div>
      </div>
      <small>
        {slots < 0 ? `${-slots} over capacity` : slots === 0 ? 'Squad full' : slots === 1 ? '1 place open' : slots + ' places open'} ·{' '}
        {team.budget == null ? 'Budget not set' : team.budget.toLocaleString('en-IN') + ' points total'}
      </small>
      {me && (
        <p className="font-bold">
          Your role ·{' '}
          {me.isCaptain
            ? 'Starting captain'
            : me.isStarter
              ? 'Starter'
              : starters.length
                ? 'Substitute'
                : 'Lineup pending'}
        </p>
      )}
      {!team.players.length ? (
        <p>No players assigned yet.</p>
      ) : editing ? (
        <LineupEditor
          team={team}
          admin={admin}
          done={(success) => {
            setSaved(success)
            setEditing(false)
          }}
        />
      ) : (
        <>
          {saved && <p role="status">Lineup saved.</p>}
          <div>
            <h3 className="font-bold">
              Starters · {starters.length}/{team.playingTeamSize}
            </h3>
            {starters.length ? list(starters) : <p>No starters selected.</p>}
          </div>
          {bench.length > 0 && (
            <div>
              <h3 className="font-bold">
                {starters.length ? 'Substitutes' : 'Available players'} · {bench.length}
              </h3>
              {list(bench)}
            </div>
          )}
          {canEdit && (
            <button
              className="btn lime"
              onClick={() => {
                setSaved(false)
                setEditing(true)
              }}
            >
              Edit lineup
            </button>
          )}
        </>
      )}
    </div>
  )
}

function FranchiseEditor({ team }: { team: Team }) {
  const url = '/api/admin/franchises/' + team.id
  const query = useData<{
    name: string
    ownerName: string
    ownerContactNumber: string
    ownerUserId: string
    logoUrl: string | null
  }>(url)
  return (
    <Load query={query}>
      {(info) => (
        <Form
          submit="Save franchise"
          success="Franchise updated."
          action={async (data) => {
            await http.put(url, {
              ...Object.fromEntries(data),
              ownerUserId: info.ownerUserId,
              logoUrl: info.logoUrl,
            })
            await refresh()
          }}
        >
          <Field name="name" label="Team name" defaultValue={info.name} />
          <Field name="ownerName" label="Owner name" defaultValue={info.ownerName} />
          <Field
            name="ownerContactNumber"
            type="tel"
            label="Contact number"
            defaultValue={info.ownerContactNumber}
          />
        </Form>
      )}
    </Load>
  )
}

function AdminTeam({ team }: { team: Team }) {
  const [details, setDetails] = useState(false)
  return (
    <section className="panel">
      <div className="flex gap-3 items-center mb-4">
        {team.hasLogo ? (
          <div className="avatar w-16">
            <ProtectedImage url={'/api/admin/members/' + team.ownerId + '/image'} alt={team.name} />
          </div>
        ) : (
          <span className="team-mark" aria-hidden="true">
            {team.name.slice(0, 2)}
          </span>
        )}
        <div>
          <h2>{team.name}</h2>
          <p>{team.owner}</p>
        </div>
      </div>
      <button className="link" aria-expanded={details} onClick={() => setDetails(!details)}>
        {details ? 'Hide franchise details' : 'Edit franchise'}
      </button>
      {details && (
        <div className="mt-4">
          <FranchiseEditor team={team} />
        </div>
      )}
      <Roster team={team} canEdit admin />
    </section>
  )
}

export function MyEntry({ player }: { player: boolean }) {
  const query = useData<Entry>('/api/me/entry', 30000)
  return (
    <Load query={query}>
      {(entry) => (
        <div className={player ? "grid gap-5 border-t border-stone-200 pt-5 mt-3" : "grid gap-5"}>
          {player && <h2>Auction #{entry.auctionNumber}</h2>}
          {entry.team ? (
            <div>
              <h2>{entry.team.name} · Squad</h2>
              <TeamFixtures id={entry.team.id} />
              {!player && <MatchDay team={entry.team.id}/>}
              <Roster key={entry.team.id} team={entry.team} canEdit={!player} number={entry.auctionNumber} />
            </div>
          ) : (
            <p>Waiting for a squad assignment.</p>
          )}
          <Visibility player={player}/>
          <Media base="/api/me/entry" player={player} hasImage={entry.hasImage} />
        </div>
      )}
    </Load>
  )
}

export function useSquads() {
  return useData<Squads>('/api/admin/squads', 30000)
}

export function SquadSummary({ squads, approved, openTeams, withdrawn }: {
  withdrawn: number
  squads: Team[]
  approved?: number
  openTeams?: () => void
}) {
  const members = squads.reduce((sum, team) => sum + team.players.length, 0)
  const owners = squads.reduce((sum, team) => sum + team.players.filter((p) => p.isOwner).length, 0)
  const assigned = members - owners
  const unassigned = approved === undefined ? undefined : Math.max(0, approved - assigned - withdrawn)
  const short = squads.filter((team) => team.players.length < team.capacity)
    .sort((a, b) => a.players.length - b.players.length)
  const openings = short.reduce((sum, team) => sum + team.capacity - team.players.length, 0)
  const over = squads.filter((team) => team.players.length > team.capacity)
  return (
    <section className="panel">
      <div className="flex items-baseline justify-between gap-2 flex-wrap">
        <h2>Squad coverage</h2>
        {openTeams && <button className="link" onClick={openTeams}>Manage squads ↗</button>}
      </div>
      <dl className="grid grid-cols-2 sm:grid-cols-4 gap-3 mt-3 tabular-nums">
        {[
          ['Assigned players', assigned],
          ['Without a team', unassigned],
          ['Squads with openings', short.length + ' / ' + squads.length],
          ['Open places', openings],
        ].map(([label, value]) => (
          <div key={label} className="flex flex-col justify-between rounded-lg bg-[#f1f6f2] p-3">
            <dt className="text-sm font-medium">{label}</dt>
            <dd className="mt-1 text-2xl font-bold">{value ?? '—'}</dd>
          </div>
        ))}
      </dl>
      <p className="mt-3 text-sm">
        <strong>{members} squad members</strong> · {assigned} assigned players + {owners} playing owners.
        {' '}{withdrawn || 0} withdrawn. Only available approved players count toward the unassigned pool.
      </p>
      {over.length > 0 && (
        <p role="alert">Over capacity including the owner — {over.map((team) => team.name).join(', ')}</p>
      )}
      {short.length > 0 ? (
        <details className="mt-4 border-t border-stone-200 pt-3">
          <summary className="cursor-pointer font-bold">Squads below capacity ({short.length})</summary>
          <ul className="mt-2 divide-y divide-stone-200">
            {short.map((team) => {
              const missing = team.capacity - team.players.length
              const needed = team.playingTeamSize - team.players.length
              return (
                <li key={team.id} className="flex flex-wrap justify-between gap-2 py-3 text-sm">
                  <strong>{team.name} · {team.players.length}/{team.capacity}</strong>
                  <span>
                    {missing} {missing === 1 ? 'place' : 'places'} open
                    {needed > 0 && <b className="text-amber-800"> · Needs {needed} more to field a team</b>}
                  </span>
                </li>
              )
            })}
          </ul>
        </details>
      ) : squads.length > 0 && !over.length && <p className="mt-3 font-bold">All squads are full.</p>}
    </section>
  )
}

export function Teams({ approved }: { approved?: number }) {
  const query = useSquads()
  const [search, setSearch] = useState('')
  const [openOnly, setOpenOnly] = useState(false)
  return (
    <Load query={query}>
      {({ squads, withdrawn }) => {
        const results = squads.filter((team) =>
          (!openOnly || team.players.length < team.capacity) &&
          [team.name, team.owner, ...team.players.map((p) => p.name)].some((name) =>
            name.toLowerCase().includes(search.trim().toLowerCase()),
          ),
        )
        return (
          <div className="grid gap-5">
            <SquadSummary withdrawn={withdrawn} squads={squads} approved={approved} />
            {squads.length > 0 && (
              <div className="flex items-end flex-wrap gap-4">
                <label className="grow max-w-lg">
                  Find a squad
                  <input
                    type="search"
                    placeholder="Team, owner or player"
                    value={search}
                    onChange={(e) => setSearch(e.target.value)}
                  />
                </label>
                <label className="grid-cols-[auto_1fr] items-center min-h-12 cursor-pointer">
                  <input type="checkbox" checked={openOnly} onChange={(e) => setOpenOnly(e.target.checked)} />
                  Only squads with openings
                </label>
              </div>
            )}
            <p>Use Players for manual assignments and Owners to upload logos. Auction sales are final.</p>
            {!squads.length ? (
              <p className="panel">Approve an owner to create the first franchise.</p>
            ) : results.length ? (
              <div className="split">
                {results.map((team) => (
                  <AdminTeam key={team.id} team={team} />
                ))}
              </div>
            ) : (
              <p>No matching squads.</p>
            )}
          </div>
        )
      }}
    </Load>
  )
}

function Visibility({player}:{player:boolean}) {
  const path='/api/me/visibility'
  const query=useData<boolean>(path)
  const save=useMutation({
    mutationFn:(publish:boolean)=>http.put(path,JSON.stringify(publish),{headers:{'Content-Type':'application/json'}}),
    onSuccess:()=>cache.invalidateQueries()
  })
  return <Load query={query}>{visible=><div>
    <label className="pick"><input type="checkbox" checked={visible} disabled={save.isPending}
      onChange={e=>save.mutate(e.target.checked)}/>Show my {player?'photo':'logo'} on public team pages</label>
    {save.isError && <div role="alert">{message(save.error)}</div>}
  </div>}</Load>
}
