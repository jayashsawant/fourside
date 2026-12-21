import { Link } from 'react-router-dom'
import type { Match } from './Fixtures'
import { stageName, roundTitle, type Stage, type Side } from './scores'

export function BracketGame({
  game,
  label,
  first,
  second,
}: {
  game?: Match
  label: string
  first: string
  second: string
}) {
  if (!game)
    return (
      <div className="bracket-match pending-game">
        <strong>{label}</strong>
        <div>{first}</div>
        <div>{second}</div>
      </div>
    )
  const { homeGoals, awayGoals, homePenalties, awayPenalties } = game
  const homeWin =
    homeGoals === awayGoals ? (homePenalties ?? 0) > (awayPenalties ?? 0) : homeGoals > awayGoals
  return (
    <Link to={'/scores/' + game.id} className="bracket-match">
      <strong>
        {stageName(game)}{' '}
        <span>
          {game.completed ? 'Full time' : game.running ? 'Live' : game.started ? 'Paused' : 'Scheduled'} ↗
        </span>
      </strong>
      {[game.home, game.away].map((team, i) => (
        <div key={team.id} className={game.completed && homeWin === (i === 0) ? 'won-match' : ''}>
          <b>{team.name}</b>
          <b>{game.started ? (i ? awayGoals : homeGoals) : '–'}</b>
        </div>
      ))}
      {homePenalties !== null && (
        <small>
          Penalties {homePenalties} – {awayPenalties}
        </small>
      )}
      <small>
        {new Date(game.kickoff).toLocaleString('en-IN', {
          timeZone: 'Asia/Kolkata',
          day: 'numeric',
          month: 'short',
          hour: 'numeric',
          minute: '2-digit',
        })}{' '}
        IST · {game.venue}
      </small>
    </Link>
  )
}

export function DirectBracket({ games, byes, preview = false }: {
  games: Match[]
  byes: Side[]
  preview?: boolean
}) {
  const first = games.filter(game => game.stage === games[0].stage)
  const sections = []
  let count = first.length
  let size = 2 * (count + byes.length)
  let previous: string[] = []
  while (size >= 2) {
    const stage: Stage = size === 2 ? 'Final' : size === 4 ? 'SemiFinal' : size === 8 ? 'QuarterFinal' : `RoundOf${size}`
    const published = games.filter(g => g.stage === stage)
    const winners: string[] = []
    const cards = []
    for (let i = 0; i < count; i++) {
      const game = published[i]
      const label = stageName({ stage, round: i + 1 })
      cards.push(
        <BracketGame key={label} game={preview ? undefined : game} label={label}
          first={game?.home.name ?? previous[i]} second={game?.away.name ?? previous[previous.length - 1 - i]} />,
      )
      if (game?.completed) {
        const homeWon = game.homeGoals === game.awayGoals
          ? game.homePenalties! > game.awayPenalties! : game.homeGoals > game.awayGoals
        winners.push(homeWon ? game.home.name : game.away.name)
      } else winners.push('Winner of ' + label)
    }
    sections.push(
      <section key={stage}>
        <h3 className="font-bold mb-3">{roundTitle(stage)}</h3>
        <div className="draw-games">{cards}</div>
      </section>,
    )
    // The server pairs the first slot with the last, then moves inward.
    previous = previous.length ? winners : [...byes.map(team => team.name), ...winners]
    size /= 2
    count = size / 2
  }
  return (
    <div className="grid gap-6">
      {sections}
    </div>
  )
}
