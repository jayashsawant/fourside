import { bidKey, limitError } from './bid'
import { useEffect, useState } from 'react'
import { HubConnectionBuilder, HubConnectionState } from '@microsoft/signalr'
import { useMutation } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { Sponsors } from './Community'
import { cache, http, message, origin, useData } from './api'
import { Load, Picture, Screen } from './ui'

type Mode = 'admin' | 'owner' | 'watch'
type Player = { id: string; number: number; name: string; position: string; hasPhoto: boolean; photoVersion: string }
type Lot = {
  id: string
  player: Player
  price: number
  state: string
  leader: string | null
  leaderId: string | null
  remaining: number
  endsAt: string
  seconds: number
  bids: { team: string; amount: number; at: string }[]
}
type Team = { id: string; name: string; places: number; balance: number; maxBid: number }
type State = {
  now: string
  basePrice: number | null
  increment: number | null
  teams: Team[]
  current: Lot | null
  history: Lot[]
}
const path = '/api/auction'
const points = (n: number) => n.toLocaleString('en-IN') + ' pts'

function refresh() {
  return cache.invalidateQueries({
    predicate: (q) => {
      const key = String(q.queryKey[0])
      return key === path + '/live' || key === path + '/players'
    },
  })
}

export function LiveAuction({ mode }: { mode: Mode }) {
  const [connected, setConnected] = useState(false)
  // Stagger safety checks so spectators don't all hit the API together.
  const [offset] = useState(() => Math.floor(Math.random() * 1000))
  const query = useData<State>(path + '/live', connected ? 25000 + offset * 10 : 2500 + offset)
  useEffect(() => {
    const hub = new HubConnectionBuilder()
      .withUrl(origin + '/live-auction', { withCredentials: false })
      .withAutomaticReconnect()
      .build()
    let mounted = true
    let reconnect: number | undefined
    let resync: number | undefined
    let attempts = 0
    function checkSoon() {
      window.clearTimeout(resync)
      resync = window.setTimeout(() => { if (mounted) void refresh() }, Math.random() * 600)
    }
    function ready() {
      if (!mounted) return
      attempts = 0
      setConnected(true)
      // A bid could have landed between loading the page and joining the hub.
      checkSoon()
    }
    function scheduleReconnect() {
      if (!mounted) return
      setConnected(false)
      window.clearTimeout(reconnect)
      const wait = Math.min(15000, 1000 * 2 ** Math.min(attempts++, 4))
      reconnect = window.setTimeout(start, wait + Math.random() * 800)
    }
    function start() {
      if (!mounted || hub.state !== HubConnectionState.Disconnected) return
      window.clearTimeout(reconnect)
      void hub.start().then(ready).catch(scheduleReconnect)
    }
    function receive(board?: State) {
      if (!mounted) return
      if (!board) return checkSoon()
      window.clearTimeout(resync)
      const queryKey = [path + '/live']
      // A slower HTTP fallback must never overwrite the newly delivered board.
      void cache.cancelQueries({ queryKey, exact: true })
      cache.setQueryData<State>(queryKey, board)
    }
    function resume() {
      if (document.hidden) return
      start()
      checkSoon()
    }
    hub.on('Changed', receive)
    hub.onreconnecting(() => { if (mounted) setConnected(false) })
    hub.onreconnected(ready)
    hub.onclose(scheduleReconnect)
    window.addEventListener('online', resume)
    document.addEventListener('visibilitychange', resume)
    start()
    return () => {
      mounted = false
      window.clearTimeout(reconnect)
      window.clearTimeout(resync)
      window.removeEventListener('online', resume)
      document.removeEventListener('visibilitychange', resume)
      hub.off('Changed', receive)
      void hub.stop()
    }
  }, [])
  return (
    <div className="grid gap-5 mb-8">
      <div className="flex flex-wrap gap-3 justify-between items-center">
        <strong role="status">{query.isError || query.fetchStatus === 'paused'
          ? 'Connection interrupted · Reconnecting automatically…'
          : connected ? '● Live updates' : 'Checking for updates…'}</strong>
        {mode === 'watch' ? (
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
        ) : (
          <Link className="link" to="/auction" target="_blank" rel="noopener">
            Open projector view ↗
          </Link>
        )}
      </div>
      {query.data ? <Board data={query.data} mode={mode} /> :
        <p role="status">{query.isError ? 'Waiting for the auction to reconnect…' : 'Connecting to the auction…'}</p>}
    </div>
  )
}

export function Spectator() {
  return (
    <Screen title="Live auction" kicker="Fourside">
      <Sponsors/>
      <div className="projector"><LiveAuction mode="watch" /></div>
    </Screen>
  )
}

function Timer({ lot, now }: { lot: Lot; now: string }) {
  const [stamp, setStamp] = useState({ now, received: Date.now() })
  if (stamp.now !== now) setStamp({ now, received: Date.now() })
  const [, tick] = useState(0)
  useEffect(() => {
    if (lot.state === 'Paused') return
    const handle = setInterval(() => tick((v) => v + 1), 250)
    return () => clearInterval(handle)
  }, [lot.state])
  const seconds =
    lot.state === 'Paused'
      ? lot.remaining
      : Math.max(
          0,
          Math.ceil((Date.parse(lot.endsAt) - Date.parse(now) - (Date.now() - stamp.received)) / 1000),
        )
  useEffect(() => {
    if (seconds || lot.state !== 'Open') return
    // The server closes the lot. Only check if the result didn't arrive.
    const timer = window.setTimeout(() => void refresh(), 1200 + Math.random() * 1800)
    return () => window.clearTimeout(timer)
  }, [seconds, lot.id, lot.endsAt, lot.state])
  return (
    <div className="clockface">
      <strong>{seconds}s</strong>
      <div>{lot.state === 'Paused' ? 'Paused' : seconds ? 'Time left' : 'Closing…'}</div>
    </div>
  )
}

// Reversing an earlier sale changes a team's balance and places even when
// the most recent lot stays the same. Individual bids never change these.
function resultsKey(data: State) {
  const last = data.history[0]
  if (!last) return ''
  return [last.id, last.state, ...data.teams.map(t => t.id + ':' + t.places + ':' + t.balance)].join('|')
}

function Board({ data, mode }: { data: State; mode: Mode }) {
  const lot = data.current
  const latest = resultsKey(data)
  // A sale changes rosters and balances. Individual bids do not.
  useEffect(() => {
    if (latest && mode !== 'watch')
      void cache.invalidateQueries({
        predicate: (q) => /^\/api\/(me\/entry|admin\/squads|admin\/members)/.test(String(q.queryKey[0])),
      })
  }, [latest, mode])
  const [confirm, setConfirm] = useState(false)
  const [undo, setUndo] = useState('')
  const [audio, setAudio] = useState<AudioContext>()
  useEffect(() => () => { void audio?.close() }, [audio])
  useEffect(() => {
    if (!audio || !lot?.price) return
    const tone = audio.createOscillator()
    const gain = audio.createGain()
    gain.gain.value = 0.06
    gain.gain.exponentialRampToValueAtTime(0.001, audio.currentTime + 0.12)
    tone.frequency.value = 680
    tone.connect(gain).connect(audio.destination)
    tone.start()
    tone.stop(audio.currentTime + 0.13)
  }, [audio, lot?.id, lot?.price])
  const [closing, setClosing] = useState('')
  const command = useMutation({
    mutationFn: ({ action, body }: { action: string; body: object }) => http.post(path + '/' + action, body),
    onSettled: async () => {
      setClosing('')
      setUndo('')
      await refresh()
    },
  })
  const pending = command.isPending
  function send(action: string, limit?: number) {
    if (lot) command.mutate({ action, body: { lotId: lot.id, expectedPrice: lot.price, limit } })
  }
  const closeKey = lot?.id + '-' + lot?.price
  return (
    <>
      <div className="flex flex-wrap gap-4 my-3">
        {typeof AudioContext !== 'undefined' && <button className="link" aria-pressed={!!audio}
          onClick={() => setAudio(audio ? undefined : new AudioContext())}>Bid sound {audio ? 'on' : 'off'}</button>}
        <a className="link" target="_blank" rel="noopener noreferrer"
          href={'https://wa.me/?text=' + encodeURIComponent('Watch the live auction ' + location.origin + location.pathname.replace(/dashboard.*$/, 'auction'))}>Share on WhatsApp</a>
      </div>
      {lot ? (
        <section className="liveboard">
          <div className="flex gap-5 items-center flex-wrap">
            {lot.player.hasPhoto && (
              <div className="avatar w-28">
                <Picture key={lot.id} src={origin + path + '/photo/' + lot.player.id + '?v=' + encodeURIComponent(lot.player.photoVersion)} alt={lot.player.name} />
              </div>
            )}
            <div>
              <span>
                #{lot.player.number} · {lot.player.position}
              </span>
              <h2>{lot.player.name}</h2>
            </div>
          </div>
          <div className="flex gap-6 justify-between items-center flex-wrap">
            <div>
              <span>{lot.leader || 'Starting price'}</span>
              <h2 className="bidprice" aria-live="polite">{points(lot.price || data.basePrice || 0)}</h2>
            </div>
            <Timer lot={lot} now={data.now} />
          </div>
          {mode === 'admin' && (
            <div className="flex flex-wrap gap-3">
              {closing === closeKey ? (
                <>
                  <button className="btn lime" disabled={pending} onClick={() => send('close')}>
                    Confirm {lot.leader ? 'sale to ' + lot.leader : 'unsold'}
                  </button>
                  <button onClick={() => setClosing('')}>Cancel</button>
                </>
              ) : (
                <>
                  <button
                    className="btn lime"
                    disabled={pending}
                    onClick={() => send(lot.state === 'Paused' ? 'resume' : 'pause')}
                  >
                    {lot.state === 'Paused' ? 'Resume' : 'Pause'}
                  </button>
                  <button className="link" disabled={pending} onClick={() => setClosing(closeKey)}>
                    Close now
                  </button>
                  {lot.state === 'Paused' && lot.price > 0 && (undo === closeKey ?
                    <><button className="btn" disabled={pending} onClick={() => send('undo')}>Confirm undo {points(lot.price)}</button>
                      <button className="link" onClick={() => setUndo('')}>Cancel</button></> :
                    <button className="link" onClick={() => setUndo(closeKey)}>Undo last bid</button> )}
                </>
              )}
            </div>
          )}
          {mode === 'owner' && <Bid key={lot.id} confirm={confirm} setConfirm={setConfirm} data={data} lot={lot} pending={pending} bid={limit => send('bid', limit)} />}
          <div className="flex gap-4 flex-wrap text-sm">
            {lot.bids.slice(0, 4).map((b) => (
              <span key={b.amount}>
                {b.team} · {points(b.amount)}
              </span>
            ))}
          </div>
        </section>
      ) : (
        <section className="panel">
          <h2>{data.history.length ? 'Between players' : 'Waiting for the first player'}</h2>
          {data.history[0] && <p>Last result · {result(data.history[0])}</p>}
          {mode === 'owner' && data.basePrice && data.increment && <OwnerPlan data={data} />}
          {mode === 'admin' &&
            (data.basePrice ? (
              <Start pending={pending} start={(body) => command.mutate({ action: 'start', body })} />
            ) : (
              <p>Set the budget, base price and increment below to start.</p>
            ))}
        </section>
      )}
      {command.isError && (
        <div role="alert">
          {message(command.error)}{' '}
          <button className="link" onClick={() => command.reset()}>
            Dismiss
          </button>
        </div>
      )}
      {mode === 'owner' ? (
        <details className="club-results">
          <summary>Team budgets &amp; auction history</summary>
          <Results data={data} />
        </details>
      ) : <Results data={data} admin={mode === 'admin'} />}
    </>
  )
}

function Results({ data, admin }: { data: State; admin?: boolean }) {
  const latest = resultsKey(data)
  return (
    <div className="split">
      <section className="panel">
        <h2>Team budgets</h2>
        {!data.teams.length && <p>No approved teams yet.</p>}
        {data.teams.map((t) => (
          <div key={t.id} className="py-3 border-t border-stone-300">
            <strong>{t.name}</strong>
            <p>
              {data.basePrice ? points(t.balance) + ' left · ' : ''}
              {t.places} spaces
            </p>
          </div>
        ))}
      </section>
      <section className="panel">
        <h2>History</h2>
        {latest ? <History key={latest} admin={admin} /> : <p>Completed rounds will appear here.</p>}
      </section>
    </div>
  )
}

function History({ admin }: { admin?: boolean }) {
  const [page, setPage] = useState(1)
  const query = useData<{ items: Lot[]; hasMore: boolean }>(path + '/history?page=' + page)
  return (
    <Load query={query}>
      {({ items, hasMore }) => (
        <>
          {items.map((l) => (
            <details key={l.id} className="border-t border-stone-300 py-3">
              <summary className="cursor-pointer font-bold">{result(l)}</summary>
              {admin && l.state === 'Sold' && <ReverseSale id={l.id} />}
                {l.bids.length ? (
                l.bids.map((b) => (
                  <p key={b.amount}>
                    {new Date(b.at).toLocaleTimeString()} · {b.team} · {points(b.amount)}
                  </p>
                ))
              ) : (
                <p>No bids</p>
              )}
            </details>
          ))}
          {(page > 1 || hasMore) && (
            <div className="flex flex-wrap items-center justify-between gap-3 mt-3">
              <button
                className="link disabled:opacity-50"
                disabled={page === 1}
                onClick={() => setPage(page - 1)}
              >
                Newer
              </button>
              <span>Page {page}</span>
              <button
                className="link disabled:opacity-50"
                disabled={!hasMore}
                onClick={() => setPage(page + 1)}
              >
                Older
              </button>
            </div>
          )}
        </>
      )}
    </Load>
  )
}
function result(l: Lot) {
  return (
    '#' +
    l.player.number +
    ' ' +
    l.player.name +
    ' · ' +
    (l.state === 'Reversed' ? 'Reversed' : l.leader ? 'Sold to ' + l.leader + ' for ' + points(l.price) : 'Unsold')
  )
}

function Start({ start, pending }: { start: (body: object) => void; pending: boolean }) {
  const candidates = useData<Player[]>(path + '/players')
  return (
    <Load query={candidates}>
      {(players) =>
        players.length ? (
          <form
            className="mt-5"
            onSubmit={(e) => {
              e.preventDefault()
              const form = new FormData(e.currentTarget)
              start({ playerId: form.get('playerId'), seconds: Number(form.get('seconds')) })
            }}
          >
            <label>
              Next player
              <select name="playerId">
                {players.map((p) => (
                  <option key={p.id} value={p.id}>
                    #{p.number} · {p.name} · {p.position}
                  </option>
                ))}
              </select>
            </label>
            <label>
              Seconds per bid
              <input name="seconds" min={5} max={300} defaultValue={30} type="number" required />
            </label>
            <p>
              Each bid resets the timer. At zero the highest bidder wins, or the player goes unsold. The first
              sale locks the auction settings.
            </p>
            <button className="btn" disabled={pending}>
              Start bidding
            </button>
          </form>
        ) : (
          <p>No approved unassigned players available.</p>
        )
      }
    </Load>
  )
}

function Bid({ data, lot, bid, pending, confirm, setConfirm }: { confirm: boolean; setConfirm: (value:boolean)=>void; data: State; lot: Lot; bid: (limit?: number) => void; pending: boolean }) {
  const [maximum, setMaximum] = useState('')
  const [review, setReview] = useState('')
  const mine = useData<string>(path + '/team')
  const team = data.teams.find((t) => t.id === mine.data)
  const price = lot.price ? lot.price + data.increment! : data.basePrice!
  const key = bidKey(lot.id,price,maximum)
  const error = limitError(maximum,price,data.increment!,team?.maxBid ?? 0)
  const reason =
    lot.state === 'Paused'
      ? 'Bidding paused'
      : team?.id === lot.leaderId
        ? 'You lead'
        : !team?.places
          ? 'Squad full'
          : team.maxBid < price
            ? 'Bid exceeds available budget'
            : ''
  return (
    <Load query={mine}>
      {() => (
        <div>
            {!reason && <div className="grid gap-3 mb-4">
              <label className="flex items-center gap-2"><input type="checkbox" checked={confirm}
                onChange={e => { setConfirm(e.target.checked); setReview('') }} />Confirm each bid</label>
              <details>
                <summary>Automatic bidding</summary>
                <label>Private maximum (optional)
                  <input type="number" min={price} max={team?.maxBid} step={data.increment!} value={maximum}
                    onChange={e => { setMaximum(e.target.value); setReview('') }} />
                </label>
                <small>Bid by {points(data.increment!)} up to your limit for this player. The earlier bid wins a tie. Leave blank to bid once.</small>
              </details>
            </div>}
            {!reason && error && <p role="alert">{error}</p>}
            <button className="btn lime" disabled={pending || !!reason || !!error} onClick={() => {
              if ((confirm || maximum) && review !== key) return setReview(key)
              setReview('')
              bid(maximum ? Number(maximum) : undefined)
              setMaximum('')
            }}>
              {reason || ((review === key ? 'Confirm ' : '') +
                (maximum ? 'Bid up to ' + points(Number(maximum)) : 'Bid ' + points(price)))}
            </button>
          {team && team.places > 0 && (
            <SpendingGuide
              key={lot.id}
              team={team}
              base={data.basePrice!}
              step={data.increment!}
              offer={team.id === lot.leaderId ? lot.price : price}
              leading={team.id === lot.leaderId}
            />
          )}
        </div>
      )}
    </Load>
  )
}

function OwnerPlan({ data }: { data: State }) {
  const mine = useData<string>(path + '/team')
  const team = data.teams.find((t) => t.id === mine.data)
  if (!team) return null
  if (!team.places) return <strong>Squad full</strong>
  return <SpendingGuide team={team} base={data.basePrice!} step={data.increment!} offer={data.basePrice!} />
}

function SpendingGuide({ team, base, step, offer, leading }: {
  team: Team
  base: number
  step: number
  offer: number
  leading?: boolean
}) {
  const [trial, setTrial] = useState<number | null>(null)
  const slots = team.places - 1
  const reserve = slots * base
  // Only prices on the auction's bid ladder can be reached.
  const maximum = base + Math.floor((team.maxBid - base) / step) * step
  const target = base + Math.floor((team.balance / team.places - base) / step) * step
  const preview = trial !== null && trial > offer && trial <= maximum && (trial - base) % step === 0
  const amount = preview ? trial : offer
  const left = team.balance - amount
  const spare = left - reserve
  const label = leading ? 'Your leading bid' : leading === false ? 'Next bid' : 'Opening bid'
  return (
    <section className="spend-guide" aria-label="Spending guide">
      <div className="flex justify-between gap-2 flex-wrap">
        <strong>Spending guide</strong>
        <span>{points(team.balance)} available &middot; {team.places} open {team.places === 1 ? 'spot' : 'spots'}</span>
      </div>
      {offer > maximum ? (
        <p>{label} of {points(offer)} exceeds your limit of {points(maximum)}. Keep {points(reserve)} for the other spots.</p>
      ) : (
        <>
          <div className="flex gap-x-6 gap-y-1 flex-wrap">
            {slots > 0 && <span>Even split target <b>{points(target)}</b></span>}
            <span>Max bid <b>{points(maximum)}</b></span>
          </div>
          {preview && (
            <div className="text-sm">
              {label} of {points(offer)} would leave {points(team.balance - offer)}
              {slots > 0 && ' (' + points(Math.floor((team.balance - offer) / slots)) + ' per player)'}.
            </div>
          )}
          <div className="spend-summary" aria-live="polite">
            <strong>{preview ? 'What if you spend' : label} &middot; {points(amount)}</strong>
            <div>
              {points(left)} left
              {slots > 0
                ? ' for ' + slots + (slots === 1 ? ' player' : ' players') + ' (' + points(Math.floor(left / slots)) + ' each on average)'
                : ' unused after filling your last spot'}
            </div>
            {slots > 0 && (
              <div className="text-sm">
                {spare < step
                  ? 'Only base-price bids would be possible for the rest of your squad.'
                  : (amount > target ? 'Above even split. ' : '') + points(reserve) + ' reserved for base prices, ' + points(spare) + ' extra to spend.'}
              </div>
            )}
          </div>
          {maximum > offer && (
            <div>
              <label>
                Preview a price without bidding
                <input type="range" min={offer} max={maximum} step={step} value={amount}
                  aria-valuetext={points(amount)} onChange={(e) => setTrial(e.currentTarget.valueAsNumber)} />
              </label>
              <div className="flex justify-between items-center text-sm gap-2">
                <span>{points(offer)}</span>
                {preview && <button type="button" className="link" onClick={() => setTrial(null)}>Reset preview</button>}
                <span>{points(maximum)}</span>
              </div>
            </div>
          )}
        </>
      )}
    </section>
  )
}

function ReverseSale({id}:{id:string}) {
  const [confirm,setConfirm] = useState(false)
  const reverse = useMutation({
    mutationFn: () => http.post('/api/admin/sales/'+id+'/reverse'),
    onSuccess: () => cache.invalidateQueries()
  })
  return <div className="my-3">
    {confirm ? <>
      <p>Return this player to the auction pool and restore the team’s points?</p>
      <button className="btn" disabled={reverse.isPending} onClick={()=>reverse.mutate()}>Confirm reversal</button>
      <button className="link ml-3" onClick={()=>setConfirm(false)}>Cancel</button>
    </> : <button className="link" onClick={()=>setConfirm(true)}>Reverse sale</button>}
    {reverse.isError && <p role="alert">{message(reverse.error)}</p>}
  </div>
}
