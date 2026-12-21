import { http, money, useData } from './api'
import { Field, Form, Load } from './ui'
import { refresh, SquadSummary, useSquads } from './Roster'

export interface Totals {
  registered: number
  pending: number
  approved: number
  rejected: number
  fees: number
}

export function useOverview() {
  return useData<{ players: Totals; owners: Totals }>('/api/admin/overview', 30000)
}

export function Overview({ select, query }: {
  select: (value: 'Registrations' | 'Players' | 'Owners' | 'Squads') => void
  query: ReturnType<typeof useOverview>
}) {
  const teams = useSquads()
  return (
    <Load query={query}>
      {({ players, owners }) => (
        <div className="grid gap-5">
          <div className="summary">
            <section>
              <span>Approved fees</span>
              <h2>{money(players.fees + owners.fees)}</h2>
              <small>
                Players {money(players.fees)} · Owners {money(owners.fees)}
              </small>
            </section>
            <div className="grid gap-3">
              <strong>{players.pending + owners.pending} awaiting review</strong>
              <button className="btn lime" onClick={() => select('Registrations')}>
                Review payments ↗
              </button>
            </div>
          </div>
          <Load query={teams}>
            {({ squads, withdrawn }) => (
              <SquadSummary withdrawn={withdrawn} squads={squads} approved={players.approved} openTeams={() => select('Squads')} />
            )}
          </Load>
          <div className="split">
            {[players, owners].map((stats, i) => {
              const title = i ? 'Owners' : 'Players'
              return (
                <section key={title} className="panel">
                  <div className="flex items-center justify-between">
                    <h2>{title}</h2>
                    <button className="link" onClick={() => select(title)}>
                      Manage ↗
                    </button>
                  </div>
                  <div className="grid grid-cols-2 gap-3 mt-4">
                    {(['registered', 'approved', 'pending', 'rejected'] as const).map((k) => (
                      <div className="border-t border-stone-300 pt-3" key={k}>
                        <p className="capitalize">{k}</p>
                        <strong className="text-3xl">{stats[k]}</strong>
                      </div>
                    ))}
                  </div>
                </section>
              )
            })}
          </div>
          <p>Fees use the amount recorded at registration and count only approved payments.</p>
        </div>
      )}
    </Load>
  )
}

type Rules = { teamBudget: number | null; basePrice: number | null; bidIncrement: number | null }
export function Auction() {
  const url = '/api/admin/auction-settings'
  const rules = useData<Rules>(url)
  const settings = useData<{ squadSize: number }>('/api/admin/settings')
  return (
    <Load query={rules}>
      {(s) => (
        <Form
          className="panel max-w-xl"
          submit="Save auction settings"
          success="Auction settings saved."
          action={async (data) => {
            await http.put(url, Object.fromEntries([...data].map(([key, value]) => [key, Number(value)])))
            await refresh()
          }}
        >
          <h2>Auction settings</h2>
          <Load query={settings}>
            {(v) => (
              <p>
                The owner takes one squad place at no cost. Budget for {v.squadSize - 1} players at the base price.
              </p>
            )}
          </Load>
          {Object.entries({
            teamBudget: 'Team budget',
            basePrice: 'Player base price',
            bidIncrement: 'Bid increment',
          }).map(([key, label]) => (
            <Field
              key={key}
              label={label}
              name={key}
              type="number"
              min={1}
              max={100000000}
              defaultValue={s[key as keyof Rules] ?? ''}
            />
          ))}
        </Form>
      )}
    </Load>
  )
}
