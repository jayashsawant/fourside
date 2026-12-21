import { Share } from './Sharing'
import { DirectBracket } from './Bracket'
import { groupName, roundTitle, updateScores, stageName, useScoreUpdates, type Stage } from './scores'
import { useState, useEffect } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { useMutation } from '@tanstack/react-query'
import { cache, http, message, useData } from './api'
import { Field, Load, Screen, Tabs } from './ui'

type Team = { id: string; name: string }
export type Match = {
  walkoverWinner: string | null
  finishedAt: string | null
  groupNumber: number | null
  qualifiersPerGroup: number | null
  stage: Stage
  homePenalties: number | null
  awayPenalties: number | null
  id: string
  round: number
  home: Team
  away: Team
  kickoff: string
  endsAt: string
  venue: string
  started: boolean
  running: boolean
  homeGoals: number
  awayGoals: number
  completed: boolean
  version: string
}
export type Calendar = { days: number; matchMinutes: number; breakMinutes: number; venue: string; kickoffs: string[] }
export type Schedule = { teams: Team[]; matches: Match[]; calendar?: Calendar | null }
type Plan = { calendar: Calendar; previewKey: string; matches: Match[]; byes: Team[] | null }
const path = '/api/public/fixtures'
const adminPath = '/api/admin/fixtures'
const dateFormat = new Intl.DateTimeFormat('en-IN', {
  weekday: 'short',
  month: 'short',
  day: 'numeric',
  year: 'numeric',
  timeZone: 'Asia/Kolkata',
})
const timeFormat = new Intl.DateTimeFormat('en-IN', {
  hour: 'numeric',
  minute: '2-digit',
  hour12: true,
  timeZone: 'Asia/Kolkata',
})
const date = (value: string) => dateFormat.format(new Date(value))
const time = (value: string) => timeFormat.format(new Date(value))
// datetime-local has no zone. A visitor's device timezone must not shift kickoff.
export const toInput = (timestamp: number) => new Date(timestamp + 330 * 60000).toISOString().slice(0, 16)
export const toIndiaTime = (value: FormDataEntryValue | null) => String(value) + ':00+05:30'
const duration = (m: Match) => (Date.parse(m.endsAt) - Date.parse(m.kickoff)) / 60000
const refresh = () => cache.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith(path) })

function dayStart(calendar: Calendar, day: number) {
  return toInput(Date.parse(calendar.kickoffs[0]) + day * 86400000).slice(0, 10)
}

export function MatchFields({ match, defaults, calendar }: {
  calendar?: Calendar | null
  match?: Match
  defaults?: { kickoff: string; venue: string; matchMinutes: number }
}) {
  const initial = match ?? defaults
  return (
    <>
      <Field
        name="kickoff"
        type="datetime-local"
        min={calendar ? dayStart(calendar, 0) + "T00:00" : undefined}
        max={calendar ? dayStart(calendar, calendar.days - 1) + "T23:59" : undefined}
        label={match ? 'Kickoff (IST)' : 'First kickoff (IST)'}
        defaultValue={initial ? toInput(Date.parse(initial.kickoff)) : undefined}
      />
      <Field
        name="venue"
        label="Venue"
        maxLength={150}
        defaultValue={initial?.venue}
        placeholder="Ground or pitch name"
      />
      <Field
        name="minutes"
        label="Match length (minutes)"
        type="number"
        min={1}
        max={240}
        defaultValue={match ? duration(match) : defaults?.matchMinutes ?? 20}
      />
    </>
  )
}

function GroupDraw({ matches }: { matches: Match[] }) {
  const groups = new Map<number, Map<string, string>>()
  for (const match of matches) {
    if (!match.groupNumber) continue
    const members = groups.get(match.groupNumber) ?? new Map<string, string>()
    members.set(match.home.id, match.home.name)
    members.set(match.away.id, match.away.name)
    groups.set(match.groupNumber, members)
  }
  return (
    <div className="draw-games my-4">
      {[...groups].sort(([a], [b]) => a - b).map(([number, teams]) => (
        <div className="group-card" key={number}>
          <h3>{groupName(number)} <span>{teams.size} teams</span></h3>
          <ul>{[...teams].map(([id, name]) => <li key={id}>{name}</li>)}</ul>
        </div>
      ))}
    </div>
  )
}

export function BreakChoice({ value = 5 }: { value?: number }) {
  return (
    <label>
      Break between matches
      <select name="gap" defaultValue={value === 10 ? 10 : 5}>
        <option value={5}>5 minutes</option>
        <option value={10}>10 minutes</option>
      </select>
    </label>
  )
}

function DayPreview({ plan, previous }: { plan: Plan; previous: number }) {
  const calendar = plan.calendar
  const dates = [...new Set(calendar.kickoffs.map(date))]
  const published = previous + plan.matches.length
  return (
    <div className="draw-games my-4">
      {dates.map((day, i) => {
        const slots = calendar.kickoffs.filter(t => date(t) === day)
        const reserved = calendar.kickoffs.slice(published).filter(t => date(t) === day).length
        const end = Date.parse(slots[slots.length - 1]) + calendar.matchMinutes * 60000
        return (
          <section key={day} className="group-card">
            <h3>Day {i + 1} <span>{day}</span></h3>
            <div className="p-4">
              <strong>{time(slots[0])} &ndash; {time(new Date(end).toISOString())} IST</strong>
              <p>{slots.length} {slots.length === 1 ? 'match' : 'matches'}{reserved > 0 && ' including ' + reserved + ' reserved for playoffs'}</p>
            </div>
          </section>
        )
      })}
    </div>
  )
}

function Generate({ count, teamCount, done, move, calendar, teams }: {
  teams: Team[]
  count: number
  teamCount: number
  done: (notice: string) => void
  move?: Match
  calendar?: Calendar | null
}) {
  const [open, setOpen] = useState(!count)
  const [format, setFormat] = useState('RoundRobin')
  const options = Array.from({ length: Math.floor(teamCount / 2) }, (_, i) => i + 1)
    .filter(n => n >= 2 && teamCount % n === 0)
  const [manual, setManual] = useState(false)
  const [chosen, setChosen] = useState(0)
  const [places, setPlaces] = useState(1)
  const groups = options.includes(chosen) ? chosen : options[0] || 0
  const advancing = places * groups
  const groupGames = groups ? teamCount * (teamCount / groups - 1) / 2 : 0
  const grouped = !count && format === 'Groups'
  const direct = !count && format === 'DirectKnockout'
  const byes = 2 ** Math.ceil(Math.log2(teamCount)) - teamCount
  const preview = useMutation({
    mutationFn: async (data: FormData) => {
      const schedule = {
        format: move ? 'Reschedule' : count ? 'RoundRobin' : format,
        ...(grouped && { groupCount: groups, qualifiersPerGroup: places, draw: manual ? Object.fromEntries(teams.map(t => [t.id, Number(data.get(t.id))])) : undefined }),
        firstKickoff: toIndiaTime(data.get('kickoff')),
        venue: data.get('venue'),
        matchMinutes: Number(data.get('minutes')),
        breakMinutes: Number(data.get('gap') ?? calendar?.breakMinutes),
        tournamentDays: Number(data.get('days') ?? calendar?.days),
      }
      const { data: plan } = await http.post<Plan>(adminPath + '/preview', schedule)
      return { schedule, plan }
    },
  })
  const publish = useMutation({
    mutationFn: async () => {
      const { schedule, plan } = preview.data!
      await http.post(adminPath + '/publish', { schedule, previewKey: plan.previewKey })
      await updateScores()
      done(move ? 'Schedule updated. All pairings preserved.' : plan.matches.length + (plan.matches.length === 1 ? ' fixture published.' : ' fixtures published.'))
      preview.reset()
      setOpen(false)
    },
  })
  const pending = preview.isPending || publish.isPending
  return (
    <section className="panel mb-8">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          {count ? <h2>{move ? 'Tournament schedule' : 'Round Robin'}</h2> : (
            <label className="mb-4 max-w-sm">
              Tournament format
              <select value={format} disabled={pending} onChange={e => {
                setFormat(e.target.value)
                preview.reset()
                publish.reset()
              }}>
                <option value="RoundRobin">Round Robin</option>
                <option value="Groups">Groups</option>
                <option value="DirectKnockout">Direct Knockout</option>
              </select>
            </label>
          )}
          {move ? (
            <p>Move all fixtures before play starts, or edit individual matches below.</p>
          ) : grouped ? groups ? (
            <>
              <div className="grid sm:grid-cols-2 gap-4 mb-4">
                <label>
                  Number of groups
                  <select value={groups} disabled={pending} onChange={e => {
                    setChosen(Number(e.target.value))
                    preview.reset()
                    publish.reset()
                  }}>
                    {options.map(n => <option key={n} value={n}>{n} groups of {teamCount / n}</option>)}
                  </select>
                </label>
                <label>
                  Qualifiers per group
                  <select value={places} disabled={pending} onChange={e => {
                    setPlaces(Number(e.target.value))
                    preview.reset()
                    publish.reset()
                  }}>
                    <option value={1}>1 - Group winner</option>
                    <option value={2}>2 - Winner and runner-up</option>
                  </select>
                </label>
              </div>
              <label className="grid-cols-[auto_1fr] mb-3"><input type="checkbox" checked={manual} disabled={pending}
                onChange={e => {setManual(e.target.checked); preview.reset(); publish.reset()}} />Choose groups manually</label>
              {manual && <div key={groups} className="grid gap-3 sm:grid-cols-3 mb-4">
                {teams.map((team,i) => <label key={team.id}>{team.name}
                  <select name={team.id} disabled={pending} defaultValue={i % groups + 1}
                    onChange={() => {preview.reset(); publish.reset()}}>
                    {Array.from({length:groups},(_,j)=><option key={j} value={j+1}>{groupName(j+1)}</option>)}
                  </select>
                </label>)}
              </div>}
              <div className="draw-info">
                <strong>{groupGames} group matches + {advancing - 1} knockout {advancing === 2 ? 'match' : 'matches'} = {groupGames + advancing - 1} total</strong>
                <p>{teamCount} teams enter &middot; {teamCount / groups - 1} matches per team in the group stage &middot; {advancing} advance</p>
              </div>
              <p>Each team plays every other team in its group once. Only equal splits are available.</p>
              {advancing === teamCount && <p role="status">All teams advance. These games decide seeding only.</p>}
            </>
          ) : (
            <p role="alert">{teamCount} teams cannot form equal groups of at least two. Change the team count or format.</p>
          ) : direct ? (
            <>
              <strong>{teamCount} teams &middot; {teamCount - 1} matches in total &middot; {byes} byes</strong>
              <p>One loss eliminates a team. Ties go to penalties. The draw stays the same on repeat previews.</p>
              <p>Schedule the opening round here. After scoring, publish each next round in Playoffs.</p>
            </>
          ) : <p>Every team meets once. An odd team count gives one team a bye each round.</p>}
        </div>
        {!open && (
          <button className="btn" onClick={() => setOpen(true)}>
            {move ? 'Reschedule all fixtures' : 'Schedule missing matches'}
          </button>
        )}
      </div>
      {open && (!grouped || groups > 0) && (
        <>
          {count > 0 && (
            <p className="mt-3">
              {move ? 'This replaces all dates, times, match lengths, breaks and venues. The draw stays the same.'
                : 'Published fixtures stay in place. Start after the last match to add missing pairings.'}
            </p>
          )}
          <form
            className="mt-6"
            onChange={() => {
              preview.reset()
              publish.reset()
            }}
            onSubmit={(e) => {
              e.preventDefault()
              publish.reset()
              preview.mutate(new FormData(e.currentTarget))
            }}
          >
            <fieldset disabled={pending} className="grid sm:grid-cols-2 lg:grid-cols-3 gap-4">
              <label>
                Tournament duration
                <select name="days" defaultValue={calendar?.days ?? 1} disabled={!!count && !move && !!calendar}>
                  <option value={1}>1 day</option>
                  <option value={2}>2 days</option>
                </select>
              </label>
              <MatchFields defaults={move ? {
                kickoff: calendar?.kickoffs[0] ?? move.kickoff,
                venue: calendar?.venue ?? move.venue,
                matchMinutes: calendar?.matchMinutes ?? duration(move),
              } : undefined} />
              {count > 0 && !move && calendar ? (
                <p>Break between matches: {calendar.breakMinutes} minutes</p>
              ) : <BreakChoice value={calendar?.breakMinutes} />}
            </fieldset>
            <p>Matches are split evenly across consecutive days with the same start time (IST). The plan reserves time for later rounds.</p>
            <div className="flex flex-wrap gap-4">
              <button disabled={pending} className="btn">
                {preview.isPending ? 'Generating…' : 'Preview schedule'}
              </button>
              {count > 0 && (
                <button
                  type="button"
                  disabled={pending}
                  className="link"
                  onClick={() => {
                    setOpen(false)
                    preview.reset()
                    publish.reset()
                  }}
                >
                  Cancel
                </button>
              )}
            </div>
          </form>
          {preview.isError && <p role="alert">{message(preview.error)}</p>}
          {preview.data && (
            <div className="mt-6">
              <h2>Preview &middot; {preview.data.plan.matches.length} {preview.data.plan.matches.length === 1 ? 'match' : 'matches'}</h2>
              <p>
                {preview.data.plan.calendar.matchMinutes} minutes of play + {preview.data.plan.calendar.breakMinutes} minutes of rest.
                {' '}Kickoffs are {preview.data.plan.calendar.matchMinutes + preview.data.plan.calendar.breakMinutes} minutes apart each day.
              </p>
              <DayPreview plan={preview.data.plan} previous={move ? 0 : count} />
              {grouped && (
                <>
                  <GroupDraw matches={preview.data.plan.matches} />
                  <p>Publishing locks group membership and qualification rules. Schedule the knockout stage in Playoffs after scoring.</p>
                </>
              )}
              {preview.data.plan.byes && (
                <div className="draw-info">
                  <strong>{roundTitle(preview.data.plan.matches[0].stage)}</strong>
                  {preview.data.plan.byes.length > 0 && (
                    <p>Byes to the next round: {preview.data.plan.byes.map(t => t.name).join(', ')}</p>
                  )}
                  <p>Publishing locks the draw and tournament format.</p>
                  <details className="mt-3">
                    <summary className="cursor-pointer font-bold">Preview full bracket</summary>
                    <div className="mt-4">
                      <DirectBracket games={preview.data.plan.matches} byes={preview.data.plan.byes} preview />
                    </div>
                  </details>
                </div>
              )}
              <div className="max-h-96 overflow-auto my-4">
                <Games matches={preview.data.plan.matches} />
              </div>
              <p>{move ? 'Check the new schedule before applying it to all published matches.' :
                'Publishing makes these fixtures public. Confirm later rounds in Playoffs once the results are in.'}</p>
              {publish.isError && <p role="alert">{message(publish.error)}</p>}
              <button className="btn lime mt-3" disabled={pending} onClick={() => publish.mutate()}>
                {publish.isPending ? 'Saving...' : move ? 'Apply new schedule' : 'Publish fixtures'}
              </button>
            </div>
          )}
        </>
      )}
    </section>
  )
}

function Manage({ match, done, calendar }: { match: Match; calendar?: Calendar | null; done: (notice: string) => void }) {
  const [editing, setEditing] = useState(false)
  const url = adminPath + '/' + match.id
  const action = useMutation({
    mutationFn: async (form: FormData | null) => {
      if (form)
        await http.put(url, {
          version: match.version,
          venue: form.get('venue'),
          kickoff: toIndiaTime(form.get('kickoff')),
          matchMinutes: Number(form.get('minutes')),
        })
      else await http.put(url + '/completion', { version: match.version, completed: !match.completed })
      await updateScores(match.id)
      setEditing(false)
      done(form ? 'Schedule updated.' : match.completed ? 'Match reopened.' : 'Match marked complete.')
    },
  })
  return (
    <div className="match-edit">
      {editing ? (
        <form
          onSubmit={(e) => {
            e.preventDefault()
            action.mutate(new FormData(e.currentTarget))
          }}
        >
          <fieldset className="grid gap-3 md:grid-cols-3" disabled={action.isPending}>
            <MatchFields match={match} calendar={calendar} />
            {calendar && <p className="md:col-span-3">Allow a {calendar.breakMinutes}-minute break between matches.</p>}
          </fieldset>
          <div className="flex gap-4">
            <button className="btn" disabled={action.isPending}>
              Save changes
            </button>
            <button
              type="button"
              className="link"
              disabled={action.isPending}
              onClick={() => {
                setEditing(false)
                action.reset()
              }}
            >
              Cancel
            </button>
          </div>
        </form>
      ) : (
        <div className="flex flex-wrap gap-5">
          {!match.completed && (
            <button
              className="btn edit-fixture"
              onClick={() => {
                action.reset()
                setEditing(true)
              }}
            >
              Reschedule match
            </button>
          )}
          {match.stage === 'League' && (match.completed || Date.parse(match.kickoff) <= Date.now()) && (
            <button className="link" disabled={action.isPending} onClick={() => action.mutate(null)}>
              {match.completed ? 'Reopen match' : 'Mark completed'}
            </button>
          )}
        </div>
      )}
      {!match.completed && !editing && <MatchOptions match={match} done={done}/>}
      {action.isPending && <p role="status">Saving…</p>}
      {action.isError && (
        <div role="alert">
          {message(action.error)}{' '}
          <button className="link" onClick={() => refresh()}>
            Refresh
          </button>
        </div>
      )}
    </div>
  )
}

function Games({ matches, done, calendar }: { matches: Match[]; calendar?: Calendar | null; done?: (notice: string) => void }) {
  return (
    <div>
      {matches.map((m, i) => (
        <div key={m.home.id + m.away.id}>
          {(i === 0 || date(m.kickoff) !== date(matches[i - 1].kickoff)) && (
            <h3 className="game-date">{date(m.kickoff)}</h3>
          )}
          <article className="game">
            <div className="game-info">
              <div>
                <strong>{time(m.kickoff)}</strong>
                <small>to {time(m.endsAt)} IST</small>
              </div>
              <div className="opponents">
                <b>{m.home.name}</b>
                <span>{m.started ? m.homeGoals + ' : ' + m.awayGoals : 'VS'}</span>
                <b>{m.away.name}</b>
              </div>
              <div className="location">
                <strong>{m.venue}</strong>
                {m.homePenalties !== null && (
                  <small>
                    Penalties {m.homePenalties} – {m.awayPenalties}
                  </small>
                )}
                <small>
                  {stageName(m)} ·{' '}
                  {m.completed
                    ? 'Completed'
                    : m.running
                      ? 'Live'
                      : m.started
                        ? 'Paused'
                        : Date.parse(m.kickoff) > Date.now()
                          ? 'Upcoming'
                          : 'Scheduled'}
                </small>
              </div>
            </div>
            {m.id !== '00000000-0000-0000-0000-000000000000' && (
              <Link className="score-link" to={'/scores/' + m.id}>
                {m.walkoverWinner ? 'Walkover' : m.completed ? 'Match details' : 'Live scoreboard'} ↗
              </Link>
            )}
            {done && !m.started && <Manage key={m.version} match={m} done={done} calendar={calendar} />}
          </article>
        </div>
      ))}
    </div>
  )
}

function ScheduleBoard({ admin = false }: { admin?: boolean }) {
  const [params, setParams] = useSearchParams()
  const [tab, setTab] = useState('All')
  const [day, setDay] = useState('All days')
  const [notice, setNotice] = useState('')
  const online = useScoreUpdates()
  const query = useData<Schedule>(path, online ? 30000 : 4000)
  const team = params.get('team') || ''
  function done(text: string) {
    setNotice(text)
    setTab('All')
    setDay('All days')
  }
  return (
    <Load query={query}>
      {({ teams, matches, calendar }) => {
        const groups = [...new Set(matches.flatMap(m => m.groupNumber ? [m.groupNumber] : []))].sort((a,b) => a-b)
        const group = Number(params.get('group'))
        const dayLabels = calendar ? Array.from({ length: calendar.days }, (_, i) =>
          'Day ' + (i + 1) + ' / ' + date(dayStart(calendar, i) + 'T00:00:00+05:30')) : []
        const selectedDay = dayLabels.indexOf(day)
        const filtered = matches.filter(
          (m) =>
            (!calendar || selectedDay < 0 || dayStart(calendar, selectedDay) === toInput(Date.parse(m.kickoff)).slice(0, 10)) &&
            (!group || m.groupNumber === group) &&
            (!team || m.home.id === team || m.away.id === team) &&
            (tab === 'All' ||
              (tab === 'Live'
                ? m.started && !m.completed
                : tab === 'Completed'
                  ? m.completed
                  : !m.started && !m.completed && Date.parse(m.kickoff) > Date.now())),
        )
        return (
          <>
            {admin && matches.length > 0 && matches.every(m => !m.started && !m.completed) && (
              <Generate teams={teams} key="move" move={matches[0]} calendar={calendar} teamCount={teams.length} count={matches.length} done={done} />
            )}
            {admin && (matches.length === 0 || matches.length < teams.length * (teams.length - 1) / 2) &&
              !matches.some((m) => m.stage !== 'League' || m.groupNumber) &&
              (teams.length < 2 ? (
                <p className="panel mb-5">
                  Approve at least two franchise owners to generate a schedule. Currently registered teams:{' '}
                  {teams.length}.
                </p>
              ) : (
                <Generate teams={teams} key="generate" calendar={calendar} teamCount={teams.length} count={matches.length} done={done} />
              ))}
            {notice && (
              <div className="flex justify-between gap-3 mb-4" role="status">
                {notice}
                <button className="link" onClick={() => setNotice('')}>
                  Dismiss
                </button>
              </div>
            )}
            {groups.length > 0 && (
              <details className="draw-info">
                <summary className="cursor-pointer font-bold">Group draw &middot; {groups.length} groups &middot; {matches.find(m => m.groupNumber)?.qualifiersPerGroup} per group advance</summary>
                <GroupDraw matches={matches} />
                <Link className="link" to="/standings">View group standings</Link>
              </details>
            )}
            {matches.length > 0 && matches.every(m => m.stage !== 'League') && (
              <div className="draw-info">
                <strong>Direct Knockout</strong>
                <p>{admin ? 'Use Scoring to record winners. Open Playoffs to publish the next round.' :
                  'Winners advance. Tied matches are decided on penalties.'}</p>
                <Link className="link" to="/standings">View bracket</Link>
              </div>
            )}
            <RestClock matches={matches} calendar={calendar}/>
            {admin && <h2>Published fixtures</h2>}
            {calendar && matches.length > 0 && (
              <div className="my-4">
                {calendar.days === 2 ? (
                  <Tabs items={['All days', ...dayLabels]} selected={selectedDay < 0 ? 'All days' : day} select={setDay} />
                ) : <p>One-day tournament &middot; {date(calendar.kickoffs[0])} (IST)</p>}
              </div>
            )}
            <div className="flex flex-wrap gap-5 items-center justify-between">
              <Tabs items={['All', 'Live', 'Upcoming', 'Completed']} selected={tab} select={setTab} />
              {groups.length > 0 && (
                <label className="w-full sm:w-48">
                  Filter by group
                  <select value={group || ''} onChange={e =>
                    setParams(e.target.value ? { group: e.target.value } : {}, { replace: true })}>
                    <option value="">All groups and playoffs</option>
                    {groups.map(n => <option key={n} value={n}>{groupName(n)}</option>)}
                  </select>
                </label>
              )}
              <label className="w-full sm:w-64">
                Filter by team
                <select
                  value={team}
                  onChange={(e) =>
                    setParams(e.target.value ? { team: e.target.value } : {}, { replace: true })
                  }
                >
                  <option value="">All teams</option>
                  {teams.map((t) => (
                    <option key={t.id} value={t.id}>
                      {t.name}
                    </option>
                  ))}
                </select>
              </label>
            </div>
            {filtered.length ? (
              <Games matches={filtered} calendar={calendar} done={admin ? done : undefined} />
            ) : (
              <p className="panel mt-6">
                {matches.length
                  ? 'No matches for these filters.'
                  : 'The schedule has not been published yet.'}
              </p>
            )}
          </>
        )
      }}
    </Load>
  )
}
export function AdminFixtures() {
  return <ScheduleBoard admin />
}
export function Fixtures() {
  return (
    <Screen title="Fixtures" kicker="Match schedule · IST">
      <Link className="link inline-block mb-5" to="/standings">
        Standings & playoffs ↗
      </Link>
      <div className="mb-5 flex gap-4 items-center flex-wrap print:hidden">
        <Link to="/teams" className="link">Teams</Link>
        <button className="link" onClick={()=>window.print()}>Print / Save PDF</button>
        <Share title="Fourside fixtures"/>
      </div>
      <ScheduleBoard />
    </Screen>
  )
}
export function TeamFixtures({ id }: { id: string }) {
  const query = useData<Schedule>(path + '?teamId=' + id, 30000)
  return (
    <Load query={query}>
      {(data) => {
        const next = data.matches.find(
          (m) => !m.completed && (m.started || Date.parse(m.endsAt) > Date.now()),
        )
        return (
          <section className="next-game">
            <strong>Team fixtures</strong>
            {next ? (
              <p>
                {next.home.name} vs {next.away.name}
                <br />
                {date(next.kickoff)} · {time(next.kickoff)} IST
                <br />
                {next.venue}
              </p>
            ) : (
              <p>No upcoming match scheduled.</p>
            )}
            <Link className="link" to={'/fixtures?team=' + id}>
              Full team schedule ↗
            </Link>
          </section>
        )
      }}
    </Load>
  )
}

function MatchOptions({match,done}:{match:Match;done:(notice:string)=>void}) {
  const [choice,setChoice]=useState('delay')
  const [minutes,setMinutes]=useState('10')
  const action=useMutation({
    mutationFn:async ():Promise<unknown>=>choice==='delay'
      ? http.put(adminPath+'/'+match.id+'/delay',{minutes:Number(minutes),version:match.version})
      : http.post('/api/scoring/'+match.id+'/clock/'+choice,{version:match.version}),
    onSuccess:async()=>{await updateScores(); done(choice==='delay'?'Schedule shifted.':'Walkover recorded.')}
  })
  return <details className="my-3">
    <summary className="cursor-pointer font-bold">Delay or walkover</summary>
    <form className="mt-4" onSubmit={e=>{e.preventDefault();action.mutate()}}>
      <label>Action<select value={choice} onChange={e=>setChoice(e.target.value)}>
        <option value="delay">Delay this and all later matches</option>
        <option value="home-walkover">Award 3–0 to {match.home.name}</option>
        <option value="away-walkover">Award 3–0 to {match.away.name}</option>
      </select></label>
      {choice==='delay'? <label>Delay in minutes<input required type="number" min="1" max="240" value={minutes} onChange={e=>setMinutes(e.target.value)}/></label>
        : <p>Only after scheduled kickoff. This counts in standings without awarding individual goals.</p>}
      <button className="btn" disabled={action.isPending}>{choice==='delay'?'Confirm schedule shift':'Confirm walkover'}</button>
      {action.isError && <div role="alert">{message(action.error)}</div>}
    </form>
  </details>
}

function RestClock({matches,calendar}:{matches:Match[];calendar?:Calendar|null}) {
  const [,setNow]=useState(Date.now)
  const now = Date.now()
  const end=Math.max(0,...matches.filter(m=>m.completed&&m.finishedAt&&!m.walkoverWinner)
    .map(m=>Date.parse(m.finishedAt!)))+(calendar?.breakMinutes||0)*60000
  const active=end>now && matches.some(m=>!m.completed) && !matches.some(m=>m.started&&!m.completed)
  useEffect(()=>{
    if (!active) return
    const timer=window.setInterval(()=>setNow(Date.now()),1000)
    return ()=>clearInterval(timer)
  },[active])
  const remaining=Math.max(0,Math.ceil((end-now)/1000))
  return active ? <div className="summary mb-5"><b>Break between matches</b>
    <strong className="text-3xl tabular-nums">{Math.floor(remaining/60)}:{String(remaining%60).padStart(2,'0')}</strong>
  </div> : null
}
