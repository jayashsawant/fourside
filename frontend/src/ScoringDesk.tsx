import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { useMutation } from '@tanstack/react-query'
import { http, message, useData } from './api'
import { Load } from './ui'
import { ScoreHeader, Timeline, clockText, useMatchTime } from './Scoreboard'
import {
  stageName,
  scorePath,
  useScoreUpdates,
  updateScores,
  type Board,
  type MatchLog,
  type PlayType,
} from './scores'
import type { Schedule } from './Fixtures'

interface Option {
  id: string
  teamId: string
  name: string
  number: number | null
}
type Editor = { version: string; event?: MatchLog; type: PlayType; teamId: string }
type Command = { path: string; version: string; edit?: boolean; data?: object }
const labels: Record<PlayType, string> = { Goal: 'Goal', YellowCard: 'Yellow card', RedCard: 'Red card' }

function PlayForm({
  game,
  received,
  draft,
  send,
  cancel,
  pending,
}: {
  game: Board
  received: number
  draft: Editor
  send: (command: Command) => void
  cancel: () => void
  pending: boolean
}) {
  const roster = useData<Option[]>('/api/scoring/' + game.id + '/players', 15000)
  const [action, setAction] = useState(draft.type)
  const [teamId, setTeam] = useState(draft.teamId)
  const [playerId, setPlayer] = useState(draft.event?.playerId ?? '')
  const [assist,setAssist] = useState(draft.event?.assistId ?? '')
  const [removing, setRemoving] = useState(false)
  const old = draft.event
  const stale = game.version !== draft.version
  const elapsed = useMatchTime(game, received)
  // Historical corrections are checked against the event's original match time by the API.
  const out = (id: string) => !old && game.events.some(e => !e.voided && e.playerId === id &&
    e.outUntilMs != null && e.outUntilMs > elapsed)
  const secondYellow = !old && action === 'YellowCard' && playerId &&
    game.events.filter(e => !e.voided && e.playerId === playerId && e.action === 'YellowCard').length % 2 === 1
  return (
    <div className="panel grid gap-4">
      <h2>{old ? 'Correct event · ' + clockText(old.elapsedMs) : 'Record event'}</h2>
      {stale && !pending && (
        <p role="alert">A newer update arrived. Cancel and check the latest match events.</p>
      )}
      <fieldset className="grid gap-4" disabled={pending || stale}>
        {removing && old ? (
          <>
            <p>
              Remove this {labels[draft.type].toLowerCase()} from the score sheet? Its history will be
              retained.
            </p>
            <button
              className="btn"
              onClick={() => send({ path: 'events/' + old.id + '/void', version: draft.version })}
            >
              Confirm removal
            </button>
          </>
        ) : (
          <>
            <label>
              Event type
              <select value={action} onChange={(e) => setAction(e.target.value as PlayType)}>
                {Object.entries(labels).map(([value, text]) => (
                  <option key={value} value={value}>
                    {text}
                  </option>
                ))}
              </select>
            </label>
            <label>
              Team
              <select
                value={teamId}
                onChange={(e) => {
                  setTeam(e.target.value)
                  setPlayer('')
                    setAssist('')
                }}
              >
                {[game.home, game.away].map((t) => (
                  <option key={t.id} value={t.id}>
                    {t.name}
                  </option>
                ))}
              </select>
            </label>
            <Load query={roster}>
              {(options) => {
                const players = options.filter((p) => p.teamId === teamId)
                return (
                  <>
                    <label>
                      {action === 'Goal' ? 'Scorer' : 'Card recipient'}
                      <select value={playerId} onChange={(e) => {setPlayer(e.target.value);setAssist('')}}>
                        <option value="">
                          {action === 'Goal' ? 'Scorer not listed' : 'Choose a player'}
                        </option>
                        {players.map((p) => (
                          <option key={p.id} value={p.id} disabled={out(p.id)}>
                            {p.number == null ? 'Owner' : '#' + p.number} · {p.name}{out(p.id) ? ' · Out' : ''}
                          </option>
                        ))}
                      </select>
                    </label>
                    {action==='Goal' && playerId && <label>Assist
                      <select value={assist} onChange={e=>setAssist(e.target.value)}>
                        <option value="">No assist</option>
                        {players.filter(p=>p.id!==playerId).map(p=><option key={p.id} value={p.id} disabled={out(p.id)}>{p.name}{out(p.id) ? ' · Out' : ''}</option>)}
                      </select>
                    </label>}
                    {(secondYellow || action === 'RedCard') && (
                      <p className="draw-info">{secondYellow ? 'Second yellow → Red card.' : 'Red card.'} The player can return after two minutes of play.</p>
                    )}
                    {!players.length && (
                      <small>No players assigned to this team. A card requires a named player.</small>
                    )}
                    <button
                      className="btn lime"
                      disabled={
                        out(playerId) || (action === 'Goal' && out(assist)) ||
                        (!playerId && action !== 'Goal') ||
                        (!!playerId && !players.some((p) => p.id === playerId))
                      }
                      onClick={() =>
                        send({
                          path: old ? 'events/' + old.id : 'events',
                          version: draft.version,
                          edit: !!old,
                          data: { action, teamId, playerId: playerId || null, assistId: action==='Goal' && assist || null },
                        })
                      }
                    >
                      {old ? 'Save correction' : 'Record ' + labels[action].toLowerCase()}
                    </button>
                  </>
                )
              }}
            </Load>
            {old && (
              <button className="link" onClick={() => setRemoving(true)}>
                Remove event
              </button>
            )}
          </>
        )}
      </fieldset>
      <button className="link" onClick={cancel} disabled={pending}>
        Cancel
      </button>
    </div>
  )
}

function Controls({ game, admin, received }: { game: Board; admin: boolean; received: number }) {
  const [draft, setDraft] = useState<Editor>()
  const [confirm, setConfirm] = useState<{ action: string; version: string }>()
  const [notice, setNotice] = useState('')
  const form = useRef<HTMLDivElement>(null)
  const live = game.status === 'Live'
  const active = live || game.status === 'Paused'
  const action = useMutation({
    mutationFn: async (command: Command) => {
      const url = '/api/scoring/' + game.id + '/' + command.path
      const body = { version: command.version, ...command.data }
      if (command.edit) await http.put(url, body)
      else await http.post(url, body)
    },
    onSuccess: (_, command) => {
      setNotice(command.path.startsWith('clock/') ? 'Match status updated.' : 'Match events updated.')
      setDraft(undefined)
      setConfirm(undefined)
    },
    onSettled: () => updateScores(game.id),
  })
  function clear() {
    action.reset()
    setNotice('')
    setDraft(undefined)
    setConfirm(undefined)
  }
  function edit(event: MatchLog) {
    clear()
    setDraft({ version: game.version, event, type: event.action as PlayType, teamId: event.teamId! })
    form.current?.scrollIntoView({ block: 'start' })
  }
  const shootout =
    game.stage !== 'League' && game.homeGoals === game.awayGoals && confirm?.action === 'finish'
  const pending = action.isPending
  const clock = (operation: string) => action.mutate({ path: 'clock/' + operation, version: game.version })
  return (
    <div className="split">
      <div ref={form} className="grid gap-4">
        {pending && <p role="status">Saving…</p>}
        {action.isError && (
          <div role="alert">
            {message(action.error)}{' '}
            <button className="link" onClick={clear}>
              Dismiss
            </button>
          </div>
        )}
        {!pending && notice && <p role="status">{notice}</p>}
        {draft ? (
          <PlayForm
            key={draft.event?.id ?? 'new'}
            game={game}
            received={received}
            draft={draft}
            pending={pending}
            cancel={clear}
            send={(command) => action.mutate(command)}
          />
        ) : (
          <fieldset className="panel grid gap-4" disabled={pending}>
            <h2>Match controls</h2>
            {confirm ? (
              <>
                <p>
                  {confirm.action === 'finish'
                    ? 'Finish with this score? Only an Admin can reopen the match.'
                    : 'Reopen the match with the clock paused?'}
                </p>
                {confirm.version !== game.version && (
                  <p role="alert">The score sheet changed. Cancel and review it.</p>
                )}
                <form
                  className="grid gap-3"
                  onSubmit={(e) => {
                    e.preventDefault()
                    const fields = new FormData(e.currentTarget)
                    const data = shootout
                      ? {
                          homePenalties: Number(fields.get('homePenalties')),
                          awayPenalties: Number(fields.get('awayPenalties')),
                        }
                      : undefined
                    action.mutate({ path: 'clock/' + confirm.action, version: confirm.version, data })
                  }}
                >
                  {shootout && (
                    <>
                      <p>A tied playoff needs a shootout winner. Enter successful kicks only.</p>
                      <label>
                        {game.home.name} penalties
                        <input required name="homePenalties" type="number" min={0} max={999} />
                      </label>
                      <label>
                        {game.away.name} penalties
                        <input required name="awayPenalties" type="number" min={0} max={999} />
                      </label>
                    </>
                  )}
                  <button className="btn" disabled={confirm.version !== game.version}>
                    Confirm {confirm.action}
                  </button>
                </form>
                <button className="link" onClick={clear}>
                  Cancel
                </button>
              </>
            ) : (
              <>
                {game.status === 'Scheduled' && (
                  <>
                    <p>Start at kickoff. The clock runs until an official pauses or finishes the match.</p>
                    <button className="btn lime" onClick={() => clock('start')}>
                      Start match
                    </button>
                  </>
                )}
                {active && (
                  <>
                    <div className="flex flex-wrap gap-3">
                      <button className="btn" onClick={() => clock(live ? 'pause' : 'resume')}>
                        {live ? 'Pause' : 'Resume'}
                      </button>
                      <button
                        className="btn outlineBtn"
                        onClick={() => {
                          clear()
                          setConfirm({ action: 'finish', version: game.version })
                        }}
                      >
                        Finish match
                      </button>
                    </div>
                    {!live && <p>Clock paused. Events entered now use the paused time.</p>}
                    {[game.home, game.away].map((team) => (
                      <div className="grid gap-2 border-t border-stone-300 pt-4" key={team.id}>
                        <strong>{team.name}</strong>
                        <div className="score-buttons">
                          {(Object.keys(labels) as PlayType[]).map((type) => (
                            <button
                              key={type}
                              aria-label={team.name + ' ' + labels[type]}
                              onClick={() => {
                                clear()
                                setDraft({ type, version: game.version, teamId: team.id })
                              }}
                            >
                              {type === 'Goal' ? (
                                '+ Goal'
                              ) : (
                                <>
                                  <span className={'match-card ' + type} />
                                  {type === 'RedCard' ? 'Red' : 'Yellow'}
                                </>
                              )}
                            </button>
                          ))}
                        </div>
                      </div>
                    ))}
                  </>
                )}
                {game.status === 'Finished' && (
                  <>
                    {!game.walkoverWinner && game.events.length > 0 && <Award key={game.version} game={game}/>}
                    {admin && !game.locked && game.events.length > 0 ? (
                      <button
                        className="btn"
                        onClick={() => {
                          clear()
                          setConfirm({ action: 'reopen', version: game.version })
                        }}
                      >
                        Reopen match
                      </button>
                    ) : (
                      <p>
                        {game.locked
                          ? 'Result locked. The next stage has been published.'
                          : 'This match is closed.'}
                      </p>
                    )}
                  </>
                )}
              </>
            )}
          </fieldset>
        )}
      </div>
      <Timeline game={game} edit={active && !pending && !draft && !confirm ? edit : undefined} />
    </div>
  )
}

function DeskMatch({ id, admin, online }: { id: string; admin: boolean; online: boolean }) {
  const query = useData<Board>(scorePath + id, online ? 15000 : 3000)
  return (
    <Load query={query}>
      {(game) => (
        <>
          <ScoreHeader game={game} received={query.dataUpdatedAt} online={online} />
          <Controls game={game} admin={admin} received={query.dataUpdatedAt} />
        </>
      )}
    </Load>
  )
}

export function ScoringDesk({ admin = false }: { admin?: boolean }) {
  const online = useScoreUpdates()
  const query = useData<Schedule>('/api/public/fixtures', online ? 30000 : 4000)
  const [chosen, choose] = useState('')
  useEffect(() => {
    if (!chosen && query.data?.matches.length) {
      const matches = query.data.matches
      choose(
        (matches.find((m) => m.started && !m.completed) ?? matches.find((m) => !m.completed) ?? matches[0])
          .id,
      )
    }
  }, [chosen, query.data])
  return (
    <Load query={query}>
      {({ matches }) =>
        matches.length ? (
          <div className="grid gap-5">
            <div className="flex flex-wrap gap-4 items-end">
              <label className="grow">
                Select match
                <select value={chosen} onChange={(e) => choose(e.target.value)}>
                  {matches.map((m) => (
                    <option key={m.id} value={m.id}>
                      {stageName(m)} · {m.home.name} vs {m.away.name} ·{' '}
                      {m.completed
                        ? 'Finished'
                        : m.running
                          ? 'Live'
                          : m.started
                            ? 'Paused'
                            : new Date(m.kickoff).toLocaleString('en-IN', {
                                dateStyle: 'medium',
                                timeStyle: 'short',
                                timeZone: 'Asia/Kolkata',
                              }) + ' IST'}
                    </option>
                  ))}
                </select>
              </label>
              {chosen && (
                <Link className="btn outlineBtn" target="_blank" rel="noopener" to={'/scores/' + chosen}>
                  Open scoreboard ↗
                </Link>
              )}
            </div>
            {chosen && <DeskMatch key={chosen} id={chosen} admin={admin} online={online} />}
          </div>
        ) : (
          <p className="panel">No matches are scheduled. An Admin can publish the schedule in Fixtures.</p>
        )
      }
    </Load>
  )
}

function Award({game}:{game:Board}) {
  const players=useData<Option[]>('/api/scoring/'+game.id+'/players')
  // Eligibility lasts for the fixture even after the two-minute timeout expires.
  const ineligible = new Set(game.events.filter(e => !e.voided && e.outUntilMs != null).map(e => e.playerId))
  const [playerId,choose]=useState(game.awardId || '')
  const save=useMutation({
    mutationFn:()=>http.put('/api/scoring/'+game.id+'/award',{playerId:playerId||null,version:game.version}),
    onSuccess:()=>updateScores(game.id)
  })
  return <Load query={players}>{list=><div className="grid gap-3">
    <label>Player of the match<select value={playerId} onChange={e=>choose(e.target.value)}>
      <option value="">No award</option>
      {list.map(p=><option key={p.id} value={p.id} disabled={ineligible.has(p.id)}>
        {p.name} · {p.teamId===game.home.id?game.home.name:game.away.name}{ineligible.has(p.id) ? ' · Red card' : ''}
      </option>)}
    </select></label>
    {ineligible.size > 0 && <small>Players who received a red card cannot win Player of the Match for this game.</small>}
    <button className="btn" disabled={save.isPending || ineligible.has(playerId)} onClick={()=>save.mutate()}>Save award</button>
    {save.isError && <div role="alert">{message(save.error)}</div>}
  </div>}</Load>
}
