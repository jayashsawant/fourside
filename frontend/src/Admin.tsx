import { ProofRetention } from './Privacy'
import { Cups, Finance, Readiness } from './Operations'
import { Publisher } from './Community'
import { MatchDay } from './MatchDay'
import { ScoreCounters } from './ScoreCounters'
import { Standings } from './Standings'
import { ScoringDesk } from './ScoringDesk'
import { AdminFixtures } from './Fixtures'
import { LiveAuction } from './LiveAuction'
import { Overview, Auction, useOverview } from './Overview'
import { Directory } from './Directory'
import { Teams } from './Roster'
import { useEffect, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { cache, http, origin, pages, settingsPath, useData, type Settings, type Page } from './api'
import { Field, Form, Load, Picture } from './ui'
import { Queue } from './Queue'

const path = '/api/admin/settings'
const numeric = {
  playerRegistrationFee: 'Player fee (₹)',
  ownerFranchiseFee: 'Owner fee (₹)',
  squadSize: 'Squad size (including the playing owner)',
  playingTeamSize: 'Playing team size',
  maxTeams: 'Maximum teams',
}

function SettingsEditor() {
  const query = useData<Settings>(path)
  const [version, setVersion] = useState(0)
  const [file, setFile] = useState<File>()
  const [preview, setPreview] = useState<string>()
  useEffect(() => {
    if (!file || file.size > 512000) {
      setPreview(undefined)
      return
    }
    const url = URL.createObjectURL(file)
    setPreview(url)
    return () => URL.revokeObjectURL(url)
  }, [file])

  async function save(data: FormData) {
    const paymentUpiId = String(data.get('paymentUpiId') ?? '').trim()
    const registrationOpen = data.has('registrationOpen')
    const image = data.get('image')
    const upload = image instanceof File && image.name !== ''
    if (!query.data?.demo && registrationOpen && !paymentUpiId) throw Error('Enter a UPI ID before opening registration.')
    if (!query.data?.demo && registrationOpen && !upload && !query.data?.paymentQrImageUrl)
      throw Error('Choose a payment QR image before opening registration.')
    if (upload && (!image.size || image.size > 512000))
      throw Error('Choose a non-empty QR image up to 500 KB.')

    const values = Object.fromEntries(Object.keys(numeric).map((key) => [key, Number(data.get(key))]))
    data.set('registrationOpen', String(registrationOpen))
    const result = upload
      ? await http.put<Settings>(path + '/with-qr', data)
      : await http.put<Settings>(path, { ...values, paymentUpiId, registrationOpen })
    cache.setQueryData([path], result.data)
    cache.setQueryData([settingsPath], result.data)
    setFile(undefined)
    setVersion((v) => v + 1)
  }

  return (
    <Load query={query}>
      {(s) => (
        <Form className="panel payment-settings" submit="Save settings"
          success={s.registrationOpen ? 'Settings saved. Registration is open.' : 'Settings saved. Registration is closed.'}
          action={save}>
          <div className="split" key={version}>
            <section className="grid min-w-0 gap-4">
              <h2>Tournament settings</h2>
              {Object.entries(numeric).map(([key, label]) => {
                const fee = key.endsWith('Fee')
                return (
                  <Field
                    key={key}
                    name={key}
                    type="number"
                    min={fee ? 0 : 1}
                    step={fee ? 0.01 : 1}
                    label={label}
                    defaultValue={s[key as keyof typeof numeric]}
                  />
                )
              })}
            </section>
            <section className="grid min-w-0 content-start gap-4">
              {s.demo ? <p>Test mode · No payment details required.</p> : <><h2>Registration payment</h2>
              <Field optional name="paymentUpiId" label="UPI ID" defaultValue={s.paymentUpiId} />
              <Field
                optional
                type="file"
                label="Payment QR image"
                accept="image/png,image/jpeg,image/webp"
                name="image"
                aria-describedby="qr-help"
                onChange={(e) => setFile(e.currentTarget.files?.[0])}
              />
              <small id="qr-help">PNG, JPEG or WebP up to 500 KB. Save settings uploads the selected image.</small>
              {file ? (
                file.size > 512000 || !file.size
                  ? <div role="alert">Choose a non-empty QR image up to 500 KB.</div>
                  : <div className="payment-qr">
                      <strong>New QR selected · Save to apply</strong>
                      {preview && <img src={preview} alt="Selected payment QR preview" />}
                    </div>
              ) : s.paymentQrImageUrl ? (
                <div className="payment-qr">
                  <strong>Saved payment QR</strong>
                  <Picture src={origin + s.paymentQrImageUrl + '?v=' + version} alt="Current QR code" />
                </div>
              ) : <small>No QR saved yet. Choose an image to open registration.</small>}
              </>}
              <label className="registration-switch">
                <input type="checkbox" name="registrationOpen" defaultChecked={s.registrationOpen} />
                Registration open
              </label>
            </section>
          </div>
        </Form>
      )}
    </Load>
  )
}

function ContentEditor() {
  const [slug, setSlug] = useState('about')
  const query = useData<Page>('/api/public/pages/' + slug)
  return (
    <div className="panel max-w-3xl">
      <label className="mb-6">
        Page
        <select value={slug} onChange={(e) => setSlug(e.target.value)}>
          {Object.entries(pages).map(([name, title]) => (
            <option key={name} value={name}>
              {title}
            </option>
          ))}
        </select>
      </label>
      <Load query={query}>
        {(page) => (
          <Form
            key={slug}
            submit="Publish changes"
            success="Page published."
            action={async (data) => {
              await http.put('/api/admin/pages/' + slug, Object.fromEntries(data))
              await cache.invalidateQueries({ queryKey: ['/api/public/pages/' + slug] })
            }}
          >
            <Field label="Title" name="title" defaultValue={page.title} />
            <label>
              Page content
              <textarea name="body" required rows={10} defaultValue={page.body} />
            </label>
          </Form>
        )}
      </Load>
    </div>
  )
}

const groups = {
  Management: ['Overview', 'Tournaments', 'Finance', 'Community', 'Registrations', 'Players', 'Owners'],
  Competition: ['Auction', 'Squads', 'Match day', 'Fixtures', 'Playoffs', 'Scoring'],
  Administration: ['Score counters', 'Settings', 'Content', 'Activity'],
} as const
type Section = (typeof groups)[keyof typeof groups][number]

const icons: Record<Section, string> = {
  Tournaments: 'M4 5h16v14H4z M8 3v4 M16 3v4 M4 10h16',
  Finance: 'M3 5h16v14H3z M19 10h-6v5h6 M7 9h2',
  Community: 'M4 4h16v12H9l-5 4z M8 8h8 M8 12h5',
  Overview: 'M3 3h7v7H3z M14 3h7v7h-7z M3 14h7v7H3z M14 14h7v7h-7z',
  Registrations: 'M8 5H5v16h14V5h-3 M8 3h8v4H8z M8 14l3 3 5-6',
  Players: 'M15 21v-2a6 6 0 0 0-12 0v2 M13 7a4 4 0 1 1-8 0 4 4 0 1 1 8 0 M16 4a4 4 0 0 1 0 7 M17 14q4 1 4 7',
  Owners: 'M3 6l5 5 4-8 4 8 5-5-2 11H5z M6 21h12',
  Auction: 'M5 8l6-6 8 8-6 6z M8 5l8 8 M15 14l7 7 M3 21h10 M5 18h6',
  Squads: 'M12 2l9 4v5q0 7-9 11-9-4-9-11V6z M8 12l3 3 5-6',
  'Match day': 'M4 4h16v16H4z M7 12l3 3 7-7',
  Fixtures: 'M3 5h18v16H3z M7 3v4 M17 3v4 M3 10h18 M8 15h2 M14 15h2',
  Playoffs: 'M7 3h10v7a5 5 0 0 1-10 0z M7 5H3q0 7 4 7 M17 5h4q0 7-4 7 M12 15v6 M7 21h10',
  Scoring: 'M2 5h20v14H2z M12 5v14 M6 10l1-1v6 M16 10l1-1v6',
  'Score counters': 'M11 21H3v-2a6 6 0 0 1 10-4 M13 7a4 4 0 1 1-8 0 4 4 0 1 1 8 0 M15 18l2 2 5-6',
  Settings: 'M3 7h3m6 0h9 M3 17h9m6 0h3 M6 7a3 3 0 1 0 6 0 3 3 0 1 0-6 0 M12 17a3 3 0 1 0 6 0 3 3 0 1 0-6 0',
  Activity: 'M3 4h18v16H3z M7 9h10 M7 14h7',
  Content: 'M5 3h9l5 5v13H5z M14 3v6h5 M9 13h6 M9 17h4',
}

function Activity() {
  const [page, setPage] = useState(1)
  const query = useData<{id:number; at:string; email:string; action:string}[]>('/api/admin/audit?page=' + page)
  return <Load query={query}>{rows => <section className="panel">
    <h2>Admin activity</h2>
    {!rows.length && <p>No changes recorded yet.</p>}
    {rows.slice(0, 30).map(row => <div className="border-b border-stone-200 py-3" key={row.id}>
      <small>{new Date(row.at).toLocaleString('en-IN')} · {row.email}</small>
      <p>{row.action}</p>
    </div>)}
    <div className="mt-4 flex justify-between">
      <button disabled={page === 1} onClick={() => setPage(page-1)}>Previous</button>
      <button disabled={rows.length <= 30} onClick={() => setPage(page+1)}>Next</button>
    </div>
  </section>}</Load>
}

export function Admin() {
  const [params,setParams] = useSearchParams()
  const tab = Object.values(groups).flat().find(name=>name===params.get('section')) ?? 'Overview'
  const overview = useOverview()
  function select(name: Section) {
    setParams({section:name})
    window.scrollTo(0, 0)
  }
  const screens: Record<Section, React.ReactNode> = {
    Overview: <><Readiness /><Overview query={overview} select={select} /></>,
    Tournaments: <Cups />,
    Finance: <Finance />,
    Community: <Publisher />,
    Registrations: <Queue />,
    Players: <Directory key="players" player totals={overview.data?.players} />,
    Owners: <Directory key="owners" player={false} totals={overview.data?.owners} />,
    Squads: <Teams approved={overview.data?.players.approved} />,
    'Match day': <MatchDay />,
    Fixtures: <AdminFixtures />,
    Playoffs: <Standings admin />,
    Scoring: <ScoringDesk admin />,
    'Score counters': <ScoreCounters />,
    Auction: (
      <>
        <LiveAuction mode="admin" />
        <Auction />
      </>
    ),
    Settings: <><SettingsEditor /><Seasons /><ProofRetention /></>,
    Content: <ContentEditor />,
    Activity: <Activity />,
  }
  return (
    <main className="wrap admin-desk">
      <nav aria-label="Tournament desk" className="desk-menu">
        {Object.entries(groups).map(([group, items]) => (
          <div key={group}>
            <strong>{group}</strong>
            {items.map((name) => (
              <button key={name} aria-current={tab === name ? 'page' : undefined} onClick={() => select(name)}>
                <svg viewBox="0 0 24 24" aria-hidden="true"><path d={icons[name]} /></svg>
                {name}
              </button>
            ))}
          </div>
        ))}
      </nav>
      <section className="min-w-0">
        <label className="desk-picker">
          Admin section
          <select value={tab} onChange={(e) => select(e.target.value as Section)}>
            {Object.entries(groups).map(([group, items]) => (
              <optgroup key={group} label={group}>
                {items.map((name) => <option key={name}>{name}</option>)}
              </optgroup>
            ))}
          </select>
        </label>
        <div className="desk-heading">
          <div>
            <div className="label">Tournament desk</div>
            <h1>{tab}</h1>
          </div>
          <div className="desk-counts" role="group" aria-label="Total registrations across all statuses">
            {(['Players', 'Owners'] as const).map((name) => (
              <button key={name} aria-pressed={tab === name} onClick={() => select(name)}>
                <b>{(name === 'Players' ? overview.data?.players : overview.data?.owners)?.registered ?? '—'}</b>
                {name}
              </button>
            ))}
          </div>
        </div>
        {overview.isError && tab !== 'Overview' && (
          <div role="alert" className="mb-4">
            Couldn’t refresh registration totals. <button className="link" onClick={() => overview.refetch()}>Retry</button>
          </div>
        )}
        {screens[tab]}
      </section>
    </main>
  )
}

function Seasons() {
  const query = useData<{id:string;name:string;isActive:boolean}[]>('/api/admin/seasons')
  const [error,setError] = useState('')
  async function download(id:string) {
    try {
      const response = await http.get('/api/admin/seasons/'+id,{responseType:'blob'})
      const a = document.createElement('a')
      a.href = URL.createObjectURL(response.data)
      a.download = 'tournament-'+id+'.json'
      a.click()
      setTimeout(()=>URL.revokeObjectURL(a.href),10000)
    } catch {setError('Unable to download the archive. Try again.')}
  }
  return <Load query={query}>{rows => {
    const current=rows.find(s=>s.isActive)!
    return <section className="panel mt-5">
      <h2>{current.name}</h2>
      {rows.filter(s=>!s.isActive).map(s=><button key={s.id} className="link block mb-2" onClick={()=>download(s.id)}>Download archive · {s.name}</button>)}
      {error && <p role="alert">{error}</p>}
      <details key={current.id}><summary className="cursor-pointer font-bold">Start another season with the same registrations</summary>
        <Form className="mt-4" submit="Archive and start new season" action={async data=>{
          await http.post('/api/admin/seasons',{current:current.id,...Object.fromEntries(data)})
          await cache.invalidateQueries()
        }}>
          <p>This archives the draw, match events, results, squads and auction. Teams and registrations carry over. Players return to the pool and registration closes.</p>
          <Field label="New tournament name" name="name" maxLength={120}/>
          <Field label="Type ARCHIVE to confirm" name="confirmation"/>
        </Form>
      </details>
    </section>
  }}</Load>
}
