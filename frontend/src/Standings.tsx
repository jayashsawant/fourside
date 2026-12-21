import { BracketGame, DirectBracket } from './Bracket'
import { Fragment, useState } from 'react'
import { Link } from 'react-router-dom'
import { useMutation } from '@tanstack/react-query'
import { http, message, useData } from './api'
import { Load, Screen } from './ui'
import { BreakChoice, MatchFields, toIndiaTime, toInput, type Calendar, type Match } from './Fixtures'
import { useScoreUpdates, updateScores, groupName, roundTitle, type Stage, type Side } from './scores'

type Standing = {
  team: Side
  rank: number
  played: number
  won: number
  drawn: number
  lost: number
  goalsFor: number
  goalsAgainst: number
  difference: number
  points: number
  seed: number | null
}
type Group = { number: number; rows: Standing[]; played: number; total: number }
type Table = {
  groups: Group[] | null
  qualifiersPerGroup: number | null
  openingByes: number
  calendar: Calendar | null
  nextKickoffs: string[]
  rows: Standing[]
  played: number
  total: number
  scheduled: number
  unscored: number
  playoffs: Match[]
  champion: Side | null
  nextStage: Stage | null
  knockoutByes: Side[] | null
  slots: Side[][]
  earliestKickoff: string | null
  version: string
}
function League({ table, group }: { table: Table; group?: Group }) {
  const [expanded, expand] = useState('')
  const { rows, total, played } = group ?? table
  const title = group ? groupName(group.number) : 'League table'
  const places = table.qualifiersPerGroup ?? (rows.length >= 4 ? 4 : 2)
  const difference = (n: number) => (n > 0 ? '+' + n : n)
  return (
    <section className="league">
      <div className="flex justify-between items-center flex-wrap gap-3 mb-4">
        <h2 className="m-0">{title}</h2>
        <Link className="link" to={group ? '/fixtures?group=' + group.number : '/fixtures'}>
          View fixtures ↗
        </Link>
      </div>
      {rows.length ? (
        <>
          <div className="table-frame">
            <div className="table-progress">
              <strong>
                {total === 0
                  ? 'Awaiting fixtures'
                  : played + ' of ' + total + (total === 1 ? ' match scored' : ' matches scored')}
              </strong>
              <span>
                {rows.length} {rows.length === 1 ? 'team' : 'teams'}
              </span>
            </div>
            <div className="league-progress">
              <div style={{ width: (total ? (played / total) * 100 : 0) + '%' }} />
            </div>
            <table aria-label={group ? title + ' standings' : 'League standings'}>
              <thead>
                <tr>
                  <th scope="col">#</th>
                  <th scope="col">Team</th>
                  {['P', 'W', 'D', 'L', 'GF', 'GA', 'GD', 'Pts'].map((col) => (
                    <th scope="col" key={col}>
                      {col}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {rows.map((r) => {
                  const id = r.team.id
                  const open = expanded === id
                  const qualified =
                    r.seed !== null ||
                    (!table.playoffs.length &&
                      played > 0 &&
                      r.rank <= places &&
                      rows[places]?.rank !== r.rank)
                  return (
                    <Fragment key={id}>
                      <tr className={qualified ? 'in-places' : ''}>
                        <td>{played ? r.rank : '–'}</td>
                        <th scope="row">
                          <button aria-expanded={open} onClick={() => expand(open ? '' : id)}>
                            {r.team.name} <span aria-hidden="true">{open ? '−' : '+'}</span>
                          </button>
                          {r.seed !== null && <small>{group ? 'Qualified' : 'Seed ' + r.seed}</small>}
                        </th>
                        <td>{r.played}</td>
                        <td>{r.won}</td>
                        <td>{r.drawn}</td>
                        <td>{r.lost}</td>
                        <td>{r.goalsFor}</td>
                        <td>{r.goalsAgainst}</td>
                        <td>{difference(r.difference)}</td>
                        <td>{r.points}</td>
                      </tr>
                      {open && (
                        <tr className="team-detail">
                          <td colSpan={10}>
                            <div className="flex flex-wrap items-center gap-x-5 gap-y-2">
                              <strong>
                                {r.won} {r.won === 1 ? 'win' : 'wins'} · {r.drawn}{' '}
                                {r.drawn === 1 ? 'draw' : 'draws'} · {r.lost}{' '}
                                {r.lost === 1 ? 'loss' : 'losses'}
                              </strong>
                              <span>
                                {r.goalsFor} {r.goalsFor === 1 ? 'goal' : 'goals'} for · {r.goalsAgainst}{' '}
                                against
                              </span>
                              <Link className="link" to={'/fixtures?team=' + id}>
                                Team fixtures ↗
                              </Link>
                            </div>
                          </td>
                        </tr>
                      )}
                    </Fragment>
                  )
                })}
              </tbody>
            </table>
          </div>
          <div className="mt-4 flex flex-wrap items-center gap-x-5 gap-y-2 text-sm">
            {played > 0 && (
              <strong className="place-key">{table.playoffs.length ? 'Qualified' : 'Playoff places'}</strong>
            )}
            <span>P = played · GD = goal difference · Pts = points</span>
          </div>
          <p className="mt-2 text-sm">
            A win earns 3 points, a draw 1 and a loss 0. Ties go to goal difference, then goals scored. Teams
            still level share a rank. Select a team for details.
          </p>
        </>
      ) : (
        <p className="panel">The league table will appear when teams are approved.</p>
      )}
    </section>
  )
}

function Bracket({ table }: { table: Table }) {
  const semis = table.playoffs.filter((m) => m.stage === 'SemiFinal')
  const final = table.playoffs.find((m) => m.stage === 'Final')
  const four = table.rows.length >= 4
  return (
    <section>
      <h2>Playoffs</h2>
      <div className={'playoff-grid' + (four ? ' has-semis' : '')}>
        {four && (
          <div className="grid gap-4">
            <BracketGame game={semis[0]} label="Semi-final 1" first="1st place" second="4th place" />
            <BracketGame game={semis[1]} label="Semi-final 2" first="2nd place" second="3rd place" />
          </div>
        )}
        <BracketGame
          game={final}
          label="Final"
          first={four ? 'Winner of semi-final 1' : '1st place'}
          second={four ? 'Winner of semi-final 2' : '2nd place'}
        />
      </div>
    </section>
  )
}
function Publish({ table, done }: { table: Table; done: (text: string) => void }) {
  const name = roundTitle(table.nextStage!).toLowerCase()
  const calendar = table.calendar
  const reserved = table.nextKickoffs ?? []
  const [usePlan, useReserved] = useState(reserved.length > 0)
  const [picked, pick] = useState(() => table.slots.map((slot) => (slot.length === 1 ? slot[0].id : '')))
  const [preview, review] = useState<{
    kickoff: string
    venue: string
    matchMinutes: number
    breakMinutes: number
    usePlan: boolean
  }>()
  const publish = useMutation({
    mutationFn: () => http.post('/api/admin/playoffs', { ...preview, version: table.version, seeds: picked }),
    onSuccess: async () => {
      done(roundTitle(table.nextStage!) + ' published.')
      await updateScores()
    },
    onError: () => updateScores(),
  })
  const selected = table.slots.map((slot, i) => slot.find((t) => t.id === picked[i]))
  const teams = selected.slice(table.openingByes)
  function slotLabel(i: number, slot: Side[]) {
    if (table.knockoutByes) return 'Slot ' + (i + 1)
    if (table.groups) {
      const group = table.groups.find(g => g.rows.some(r => r.team.id === slot[0].id))!
      return groupName(group.number) + (i < table.groups.length ? ' winner' : ' runner-up')
        + (i < table.openingByes ? ' (bye)' : '')
    }
    return table.playoffs.length ? 'Semi-final ' + (i + 1) + ' winner' : 'Seed ' + (i + 1)
  }
  const tied = table.slots.some((s) => s.length > 1)
  const duplicate = new Set(picked.filter(Boolean)).size !== picked.filter(Boolean).length
  return (
    <section className="panel">
      <h2>Schedule {name}</h2>
      <p>
        Earliest kickoff ·{' '}
        {new Date(table.earliestKickoff!).toLocaleString('en-IN', {
          timeZone: 'Asia/Kolkata',
          dateStyle: 'medium',
          timeStyle: 'short',
        })}{' '}
        IST
      </p>
      <form
        className="mt-4"
        onChange={() => {
          review(undefined)
          publish.reset()
        }}
        onSubmit={(e) => {
          e.preventDefault()
          if (calendar && usePlan) {
            review({
              usePlan: true, kickoff: reserved[0], venue: calendar.venue,
              matchMinutes: calendar.matchMinutes, breakMinutes: calendar.breakMinutes,
            })
            return
          }
          const fields = new FormData(e.currentTarget)
          review({
            usePlan: false,
            kickoff: toIndiaTime(fields.get('kickoff')),
            venue: String(fields.get('venue')).trim(),
            matchMinutes: Number(fields.get('minutes')),
            breakMinutes: calendar?.breakMinutes ?? Number(fields.get('gap') ?? 5),
          })
        }}
      >
        <fieldset className="grid gap-4" disabled={publish.isPending}>
          {tied && (
            <p>
              Some teams are level on all three measures. Use the tournament’s tie decision to assign each
              seed once.
            </p>
          )}
          <div className="grid gap-3 sm:grid-cols-2">
            {table.slots.map((slot, i) => (
              <label key={i}>
                {slotLabel(i, slot)}
                {slot.length === 1 ? (
                  <strong className="block mt-1">{slot[0].name}</strong>
                ) : (
                  <select
                    required
                    value={picked[i]}
                    onChange={(e) => pick(picked.map((id, index) => (index === i ? e.target.value : id)))}
                  >
                    <option value="">Select team</option>
                    {slot.map((team) => (
                      <option key={team.id} value={team.id}>
                        {team.name}
                      </option>
                    ))}
                  </select>
                )}
              </label>
            ))}
          </div>
          {duplicate && <p role="alert">Each team can only be selected once.</p>}
          {calendar && reserved.length > 0 && (
            <div className="draw-info">
              <label className="flex items-center gap-3">
                <input type="checkbox" checked={usePlan} onChange={e => useReserved(e.target.checked)} />
                Use reserved tournament times
              </label>
              {usePlan && <p>{calendar.venue} &middot; {calendar.matchMinutes} min each &middot; {calendar.breakMinutes} min break &middot; {reserved.map(t =>
                toInput(Date.parse(t)).replace('T', ' ')).join(', ')} IST</p>}
            </div>
          )}
          {!usePlan && <div className="grid gap-4 sm:grid-cols-2">
            <MatchFields calendar={calendar} defaults={calendar ? {
              kickoff: reserved[0] ?? table.earliestKickoff!, venue: calendar.venue, matchMinutes: calendar.matchMinutes,
            } : undefined} />
            {calendar ? <p>Break between matches: {calendar.breakMinutes} minutes</p> :
              teams.length > 2 && <BreakChoice />}
          </div>}
          <button disabled={duplicate} className="btn justify-self-start">
            Review {name}
          </button>
        </fieldset>
      </form>
      {preview && (
        <div className="mt-5 grid gap-3">
          {table.openingByes > 0 && (
            <p>Byes: {selected.slice(0, table.openingByes).map(t => t?.name).join(', ')}</p>
          )}
          {teams.slice(0, teams.length / 2).map((team, i) => (
            <div className="border-t border-stone-300 pt-3" key={i}>
              <strong>
                {team?.name} vs {teams[teams.length - 1 - i]?.name}
              </strong>
              <p>
                {toInput(
                  preview.usePlan ? Date.parse(reserved[i]) : Date.parse(preview.kickoff) + i * (preview.matchMinutes + preview.breakMinutes) * 60000,
                ).replace('T', ' ')}{' '}
                IST · {preview.venue} · {preview.matchMinutes} min
              </p>
            </div>
          ))}
          <p>
            Publishing locks the previous round's results and lets everyone
            see these fixtures. You can reschedule before kickoff.
          </p>
          {publish.isError && <div role="alert">{message(publish.error)}</div>}
          <button
            className="btn lime justify-self-start"
            disabled={publish.isPending}
            onClick={() => publish.mutate()}
          >
            {publish.isPending ? 'Publishing…' : 'Publish ' + name}
          </button>
        </div>
      )}
    </section>
  )
}

function Overview({ admin }: { admin: boolean }) {
  const online = useScoreUpdates()
  const query = useData<Table>('/api/public/standings', online ? 20000 : 4000)
  const [notice, notify] = useState('')
  return (
    <Load query={query}>
      {(table) => (
        <div className="grid gap-8 min-w-0">
          {notice && (
            <div role="status" className="flex justify-between gap-4">
              {notice}
              <button className="link" onClick={() => notify('')}>
                Dismiss
              </button>
            </div>
          )}
          {table.champion && (
            <div className="champion">
              <div className="label">Tournament champions</div>
              <h2>{table.champion.name}</h2>
              <Link to={'/scores/' + table.playoffs.at(-1)!.id} className="link">
                Final score ↗
              </Link>
            </div>
          )}
          {table.groups && (
            <>
              <div className="draw-info">
                <h2>Group stage</h2>
                <p>{table.groups.length} groups &middot; {table.qualifiersPerGroup === 1 ? 'Group winners advance' : 'Top two per group advance'}</p>
                {!table.playoffs.length && <p>{table.nextStage
                  ? 'The group stage is complete. The knockout draw is ready for review.'
                  : 'Record a score for every group match before scheduling the knockout stage.'}</p>}
                {table.unscored > 0 && <p role="alert">Matches finished without a score: {table.unscored}. Reopen them in Fixtures and record the scores.</p>}
              </div>
              {admin && !table.playoffs.length && table.nextStage && (
                <Publish key={table.version} table={table} done={notify} />
              )}
              {table.groups.map(group => <League key={group.number} table={table} group={group} />)}
            </>
          )}
          {table.knockoutByes ? (
            <>
              {admin && table.nextStage && <Publish key={table.version} table={table} done={notify} />}
                <div className="draw-info">
                  <h2>{table.groups ? 'Knockout stage' : 'Direct Knockout'}</h2>
                  <p>{table.total + 1} teams &middot; {table.played} of {table.total} matches completed</p>
                  {table.knockoutByes.length > 0 && <p>First-round byes: {table.knockoutByes.map(team => team.name).join(', ')}</p>}
                  {!table.champion && <p>{table.nextStage ? 'The next round is ready to schedule.' :
                    'Winners advance once the round is complete. Ties go to penalties.'}</p>}
                </div>
              <DirectBracket games={table.playoffs} byes={table.knockoutByes} />
            </>
          ) : table.groups ? null : (
            <>
              <League table={table} />
              {table.unscored > 0 && (
                <p role="alert">
                  {table.unscored} {table.unscored === 1 ? 'match was' : 'matches were'} completed without a
                  score.{' '}
                  {admin
                    ? 'Reopen in Fixtures, then record the result in Scoring.'
                    : 'These matches are excluded until scored.'}
                </p>
              )}
              {table.rows.length < 2 ? (
                <p className="panel">At least two teams are needed to schedule matches.</p>
              ) : (
                <>
                  {admin && table.nextStage && <Publish key={table.version} table={table} done={notify} />}
                  <Bracket table={table} />
                  {!table.champion && (
                    <p>
                      {table.nextStage
                        ? admin
                          ? 'Review the pairings above before publishing.'
                          : 'The next round is ready for the Admin to schedule.'
                        : table.scheduled < table.total
                          ? 'The league schedule is incomplete.'
                          : table.played < table.total
                            ? 'Playoff places will be confirmed after every league match has a score.'
                            : table.playoffs.some((m) => m.stage === 'Final')
                              ? 'The winner of the final takes the title.'
                              : 'Both semi-finals need a winner before the final can be scheduled.'}
                    </p>
                  )}
                </>
              )}
            </>
          )}
        </div>
      )}
    </Load>
  )
}

export function Standings({ admin = false }: { admin?: boolean }) {
  return admin ? (
    <Overview admin />
  ) : (
    <Screen kicker="Tournament" title="Standings">
      <Link className="link inline-block mb-5" to="/teams">Teams &amp; players ↗</Link>
      <Overview admin={false} />
      <Leaders />
    </Screen>
  )
}

type Totals = { id:string; name:string; team:string; appearances:number; goals:number; assists:number; yellow:number; red:number; cleanSheets:number; goalkeeperMatches:number; goalsConceded:number; goldenGloveLeader:boolean; awards:number }

function Leaders() {
  const query = useData<Totals[]>('/api/public/statistics',30000)
  return <section className="panel mt-6" id="leaders">
    <h2>Player statistics</h2>
    <Load query={query}>{rows=>{
      if (!rows.length) return <p>Statistics appear after the first recorded match.</p>
      const top = Math.max(...rows.map(r => r.goals))
      const leaders = rows.filter(r => r.goldenGloveLeader)
      const fewest = leaders[0]?.goalsConceded
      return <>
        <div className="grid gap-3 sm:grid-cols-2 my-4">
          <div className="rounded-xl bg-[#14291e] text-white p-5">
            <small className="text-[#bcf279] font-bold">Golden Boot · {top} {top === 1 ? 'goal' : 'goals'}</small>
            <div className="font-bold text-xl mt-1">{top ? rows.filter(r=>r.goals===top).map(r=>r.name).join(', ') : 'No leader yet'}</div>
          </div>
          <div className="rounded-xl bg-[#14291e] text-white p-5">
            <small className="text-[#bcf279] font-bold">Golden Glove · {fewest == null ? 'Fewest goals conceded' :
              fewest + (fewest === 1 ? ' goal conceded' : ' goals conceded')}</small>
            {leaders.length ? leaders.map(r => <div key={r.id} className="mt-1">
              <div className="font-bold text-xl">{r.name}</div>
              <div className="text-sm">{r.team} · {r.goalkeeperMatches} {r.goalkeeperMatches === 1 ? 'match' : 'matches'} in goal</div>
            </div>) : <div className="mt-1">No goalkeeper recorded in a completed match yet.</div>}
          </div>
        </div>
        <div className="overflow-x-auto">
          <table className="w-full min-w-[880px] text-left text-sm">
            <thead><tr>{['Player','Played','Goals','Assists','Yellow','Red','Matches in goal','Goals conceded','Clean sheets','Awards'].map(k=><th className="py-3" key={k}>{k}</th>)}</tr></thead>
            <tbody>{rows.map(r=><tr className="border-t border-stone-200" key={r.id}>
              <td className="py-3"><b>{r.name}</b><p>{r.team}</p></td>
              <td>{r.appearances}</td><td>{r.goals}</td><td>{r.assists}</td><td>{r.yellow}</td><td>{r.red}</td>
              <td>{r.goalkeeperMatches || '—'}</td><td>{r.goalkeeperMatches ? r.goalsConceded : '—'}</td>
              <td>{r.goalkeeperMatches ? r.cleanSheets : '—'}</td><td>{r.awards}</td>
            </tr>)}</tbody>
          </table>
        </div>
        <p className="text-sm mt-3">Appearances include starters and substitutes credited with an event or award. Golden Glove goes to the named goalkeeper with the fewest total goals conceded. Only completed matches with a goalkeeper selected for that side count. Shootouts and walkovers are excluded.</p>
      </>
    }}</Load>
  </section>
}
