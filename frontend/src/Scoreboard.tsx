import { ResultCard } from './Sharing'
import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useData } from './api'
import { Load, Screen } from './ui'
import { stageName, scorePath, useScoreUpdates, type Board, type MatchLog } from './scores'

import { Sponsors } from './Community'
export function clockText(ms: number) {
  const seconds = Math.floor(Math.max(0, ms) / 1000)
  return String(Math.floor(seconds / 60)).padStart(2, '0') + ':' + String(seconds % 60).padStart(2, '0')
}
const actions = {
  Start: 'Kickoff',
  Pause: 'Clock paused',
  Resume: 'Play resumed',
  Finish: 'Full time',
  Reopen: 'Match reopened',
  Goal: 'Goal',
  YellowCard: 'Yellow card',
  RedCard: 'Red card',
}

export function useMatchTime(game: Board, received: number) {
  const [, tick] = useState(0)
  useEffect(() => {
    if (game.status !== 'Live') return
    const timer = setInterval(() => tick((x) => x + 1), 250)
    return () => clearInterval(timer)
  }, [game.status])
  // The server persists elapsed play. Advance only the time since this response arrived.
  return game.elapsedMs + (game.status === 'Live' ? Math.max(0, Date.now() - received) : 0)
}

export function ScoreHeader({ game, received, online }: { game: Board; received: number; online: boolean }) {
  const ms = useMatchTime(game, received)
  const active = game.status === 'Live' || game.status === 'Paused'
  const unrecorded = game.status === 'Finished' && !game.events.length
  const scheduled = game.status === 'Scheduled'
  return (
    <section className="score-header">
      <div className="flex items-center justify-center gap-3 flex-wrap">
        <span className={'phase ' + game.status}>
          {game.status === 'Finished' ? 'Full time' : game.status}
        </span>
        {!scheduled && !unrecorded && <span className="match-clock">{clockText(ms)}</span>}
        <small>
          {stageName(game)} · {game.durationMinutes} min match
        </small>
      </div>
      <div className="score-line">
        <h2>{game.home.name}</h2>
        <strong aria-live="polite" aria-label="Score">
          {scheduled || unrecorded ? 'VS' : game.homeGoals + ' : ' + game.awayGoals}
        </strong>
        <h2>{game.away.name}</h2>
      </div>
      {active && game.events.map(event => {
        if (event.voided || event.outUntilMs == null || event.outUntilMs <= ms) return null
        const team = event.teamId === game.home.id ? game.home : game.away
        return <div className="card-timeout" key={event.id}>
          <span><span className="match-card RedCard" aria-hidden="true" />
            {event.playerName} · {team.name}</span>
          <strong>Out for <time>{clockText(Math.ceil((event.outUntilMs - ms) / 1000) * 1000)}</time></strong>
        </div>
      })}
      {game.homePenalties !== null && (
        <strong>
          Penalties {game.homePenalties} – {game.awayPenalties}
        </strong>
      )}
      {game.walkoverWinner && <strong>Walkover · 3–0</strong>}
      {game.awardName && <div>Player of the match · <strong>{game.awardName}</strong></div>}
      {unrecorded && <div>Final score not recorded</div>}
      <div className="text-sm">
        {game.venue} ·{' '}
        {new Date(game.kickoff).toLocaleString('en-IN', {
          dateStyle: 'medium',
          timeStyle: 'short',
          timeZone: 'Asia/Kolkata',
        })}{' '}
        IST
      </div>
      <small>{online ? '● Live updates' : 'Checking for updates…'}</small>
    </section>
  )
}

export function Timeline({ game, edit }: { game: Board; edit?: (event: MatchLog) => void }) {
  return (
    <section className="panel">
      <h2>{edit?'Match events':'Live commentary'}</h2>
      {!game.events.length && <p>No events recorded.</p>}
      <ol className="divide-y divide-stone-200">
        {game.events.map((event) => {
          const team = event.teamId === game.home.id ? game.home : game.away
          const secondYellow = event.action === 'YellowCard' && event.outUntilMs != null
          return (
            <li key={event.id} className="timeline-event">
              <time>{clockText(event.elapsedMs)}</time>
              <div>
                <strong className={event.voided ? 'line-through text-stone-500' : ''}>
                  {event.action.endsWith('Card') && (
                    <span className={'match-card ' + event.action} aria-hidden="true" />
                  )}
                  {secondYellow && <span className="match-card RedCard" aria-hidden="true" />}
                  {secondYellow ? 'Second yellow → Red card' : actions[event.action]}
                  {event.teamId && ' · ' + team.name}
                </strong>
                {!edit && !event.voided && event.action==='Goal' && <p>{event.playerName || team.name} scores{event.playerName?' for '+team.name:''}!</p>}
                {event.teamId && (
                  <p>
                    {event.playerName
                      ? (event.playerNumber == null ? 'Owner · ' : '#' + event.playerNumber + ' ') + event.playerName
                      : 'Scorer not listed'}
                  </p>
                )}
                {event.outUntilMs != null && !event.voided && <small>Two minutes out · Eligible at {clockText(Math.ceil(event.outUntilMs / 1000) * 1000)}</small>}
                {event.assistName && <p>Assist · {event.assistName}</p>}
                {event.voided ? (
                  <small>Removed from score sheet</small>
                ) : (
                  event.replacesId && <small>Corrected entry</small>
                )}
              </div>
              {edit && event.teamId && !event.voided && (
                <button className="link" onClick={() => edit(event)}>
                  Correct
                </button>
              )}
            </li>
          )
        })}
      </ol>
    </section>
  )
}

export function PublicScoreboard() {
  const [tv,setTV]=useState(false)
  useEffect(()=>{
    const escape=(e:KeyboardEvent)=>{if(e.key==='Escape')setTV(false)}
    window.addEventListener('keydown',escape)
    return ()=>window.removeEventListener('keydown',escape)
  },[])
  const { id } = useParams()
  const online = useScoreUpdates()
  const query = useData<Board>(scorePath + id, online ? 15000 : 3000)
  return (
    <Screen kicker="Match centre" title="Scoreboard">
      <div className="flex justify-between mb-5 gap-2">
        <Link className="link" to="/fixtures">
          ← Fixtures
        </Link>
        <button className="link" onClick={()=>setTV(true)}>TV mode</button>
        {document.fullscreenEnabled && (
          <button
            className="link"
            onClick={() =>
              document.fullscreenElement
                ? document.exitFullscreen()
                : document.documentElement.requestFullscreen()
            }
          >
            Toggle fullscreen
          </button>
        )}
      </div>
      <Load query={query}>
        {(game) => (
          <div className={tv?'tv-board':'grid gap-6'}>
            {tv && <button className="link self-end" onClick={()=>setTV(false)}>Exit TV mode</button>}
            <ScoreHeader game={game} received={query.dataUpdatedAt} online={online} />
            <Sponsors />
            {!tv && game.status==='Finished' && game.events.length>0 && <ResultCard game={game}/>}
            {!tv && <Timeline game={game} />}
          </div>
        )}
      </Load>
    </Screen>
  )
}
