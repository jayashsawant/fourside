import { Countdown } from './Sharing'
import type { Schedule } from './Fixtures'
﻿import { Link } from 'react-router-dom'
import { localPreview, pages, settingsPath, useData, useSession, type Page, type Settings } from './api'
import { Load, Screen } from './ui'

const icons = [
  'M2 5h28v22H2z M16 5v22 M2 12h4v8H2 M30 12h-4v8h4 M21 16a5 5 0 1 1-10 0 5 5 0 1 1 10 0',
  'M11 4l-9 5 4 8 4-2v13h12V15l4 2 4-8-9-5c-1 6-9 6-10 0z',
  'M7 4h18v5q0 12-9 12T7 9z M7 7H2q0 9 7 9 M25 7h5q0 9-7 9 M16 21v6 M10 28h12',
  'M15 4l12 12-6 6L9 10z M12 13L2 23l4 4 10-10 M16 28h14 M17 2l12 12 M7 12l12 12',
]
export function Stats({ settings: s }: { settings: Settings }) {
  const values = [
    s.playingTeamSize + 'v' + s.playingTeamSize,
    (s.squadSize - 1) + ' + owner',
    s.maxTeams + ' teams',
    'Auction',
  ]
  return (
    <div className="stats">
      <div className="wrap grid grid-cols-2 md:grid-cols-4">
        {['Match format', 'Squad size', 'Team limit', 'Player selection'].map((label, i) => (
          <div key={label} className="metric">
            <svg viewBox="0 0 32 32" aria-hidden="true">
              <path d={icons[i]} />
            </svg>
            <div>
              <strong>{values[i]}</strong>
              <span>{label}</span>
            </div>
          </div>
        ))}
      </div>
    </div>
  )
}

const matchDate = new Intl.DateTimeFormat('en-IN', {
  timeZone: 'Asia/Kolkata', day: 'numeric', month: 'short', hour: 'numeric', minute: '2-digit',
})

function MatchCentre() {
  const schedule = useData<Schedule>('/api/public/fixtures', 30000)
  const matches = schedule.data?.matches ?? []
  const live = matches.find(m => m.started && !m.completed)
  const next = matches.find(m => !m.started && !m.completed && Date.parse(m.endsAt) > Date.now())
  const match = live || next || matches.filter(m => m.completed).at(-1)
  return (
    <section className="match-centre">
      <div className="wrap">
        <div className="match-heading">
          <div className="label">Match centre</div>
          {next && !live && <Countdown at={next.kickoff}/>}
          <Link to="/teams">Teams &amp; players ↗</Link>
          <Link to="/fixtures">All fixtures &rarr;</Link>
        </div>
        {match ? (
          <Link className="featured-match" to={'/scores/' + match.id}>
            <div className="match-time">
              <strong>{live ? 'In play' : next ? 'Next match' : 'Last result'}</strong>
              <span>{matchDate.format(new Date(match.kickoff))} IST</span>
            </div>
            <h2>{match.home.name}</h2>
            <strong className="match-score">{next && !live ? 'VS' : match.homeGoals + ' - ' + match.awayGoals}</strong>
            <h2>{match.away.name}</h2>
            <span className="match-venue">{match.venue} &#8599;</span>
          </Link>
        ) : (
          <p>{schedule.isError ? 'The schedule is unavailable right now.' : schedule.isPending
            ? 'Loading fixtures...' : 'Check back for the next fixture.'}</p>
        )}
      </div>
    </section>
  )
}

export function Home() {
  const settings = useData<Settings>(settingsPath)
  const signedIn = useSession() === 'active'
  const size = settings.data?.playingTeamSize
  const open = settings.data?.registrationOpen
  const action = signedIn ? '/dashboard' : open === false ? '/tournament-details' : '/register'
  return (
    <main className="league-home">
      <section className="kickoff">
        <img className="pitch-photo" alt="" fetchPriority="high" width="1774" height="887"
          src="/pitch-1774.webp" srcSet="/pitch-1080.webp 1080w, /pitch-1774.webp 1774w"
          sizes="(max-width: 700px) 180vw, 100vw" />
        <div className="wrap">
          <div className="label">Fourside football league</div>
          <h1>{size && size + 'v' + size + ' '}Football<br /><span>Tournament.</span></h1>
          <p>Take the pitch as a player or build your squad as a team owner in the player auction.</p>
          <div className="kickoff-actions">
            <Link className="btn lime" to={action}>
              {signedIn ? 'My dashboard' : open === false ? 'Tournament details' : 'Register now'}
              <span aria-hidden="true">&#8599;</span>
            </Link>
            <Link className="btn watch-link" to="/auction">
              <svg viewBox="0 0 20 20" width="18" aria-hidden="true" fill="currentColor"><path d="M4 2L18 10 4 18Z"/></svg>
              Watch auction
            </Link>
          </div>
          <div className="registration-state">
            {settings.data && <><i className={open ? 'open' : ''}/>Registration {open ? 'open' : 'closed'}</>}
          </div>
        </div>
      </section>
      <Load query={settings}>{(s) => <Stats settings={s} />}</Load>
      <MatchCentre />
      <section className="wrap roles">
        <div className="label">Join the league</div>
        <h2>Choose your role.</h2>
        <div className="role-grid">
          {['Player', 'Owner'].map((role, i) => (
            <Link key={role} to={signedIn ? '/dashboard' : '/register?role=' + role.toLowerCase()}>
              <svg viewBox="0 0 32 32" aria-hidden="true"><path d={icons[i + 1]} /></svg>
              <h3>{role} <span aria-hidden="true">&#8599;</span></h3>
              <p>{i ? 'Bid for players, manage your budget and pick the starting lineup.' :
                'Enter the auction with your position and jersey size, then follow your squad on match day.'}</p>
            </Link>
          ))}
        </div>
        <details>
          <summary>How does registration work?</summary>
          <p>
            {(localPreview || settings.data?.demo)
              ? 'Use the sample transaction ID and a test screenshot. No payment is needed.'
              : 'Complete the form with your transaction ID and payment screenshot.'}
            {' '}Sign in to check your approval status.
          </p>
        </details>
        <details>
          <summary>How are squads selected?</summary>
          <p>The owner plays as one member of the squad and bids for the remaining players. Each team must keep enough points to fill
            every remaining spot at the base price. <Link className="link" to="/rules">Read the rules</Link></p>
        </details>
      </section>
      <footer className="league-footer">
        <div className="wrap">
          <strong className="brand">Fourside</strong>
          <Link to="/tournament-details">Tournament details</Link>
          <Link to="/standings">Standings</Link>
          <Link to="/rules">Rules</Link>
          <a href="#top">Back to top &uarr;</a>
        </div>
      </footer>
    </main>
  )
}

export function Content({ slug }: { slug: keyof typeof pages }) {
  const query = useData<Page>('/api/public/pages/' + slug)
  return (
    <Load query={query}>
      {(page) => (
        <Screen title={page.title} kicker="Tournament guide">
          <p className="whitespace-pre-wrap max-w-3xl">
            {page.body || 'The organisers haven’t published this page yet.'}
          </p>
          <Link className="btn mt-8" to="/register">
            Registration ↗
          </Link>
        </Screen>
      )}
    </Load>
  )
}
