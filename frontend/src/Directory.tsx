import { useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { http, message, money, useData } from './api'
import { Load, Form, Field } from './ui'
import { Media, refresh, type Squads } from './Roster'
import type { Totals } from './Overview'

interface Member {
  userId: string
  name: string
  email: string
  phone: string
  status: string
  isDemo: boolean
  fee: number
  position?: string
  jerseySize?: string
  auctionNumber?: number
  hasImage: boolean
  franchiseId?: string
  franchise?: string
}

const base = '/api/admin/members'

function Assignment({ member }: { member: Member }) {
  const teams = useData<Squads>('/api/admin/squads')
  return (
    <Load query={teams}>
      {({ capacity, squads }) => (
        <Form
          submit="Save assignment"
          success="Squad updated."
          action={async (data) => {
            await http.put(base + '/' + member.userId + '/squad', { franchiseId: data.get('team') || null })
            await refresh()
          }}
        >
          <label>
            Squad
            <select name="team" defaultValue={member.franchiseId || ''}>
              <option value="">Unassigned</option>
              {squads.map((t) => (
                <option
                  key={t.id}
                  value={t.id}
                  disabled={t.players.length >= capacity && t.id !== member.franchiseId}
                >
                  {t.name} ({t.players.length}/{capacity})
                </option>
              ))}
            </select>
          </label>
        </Form>
      )}
    </Load>
  )
}

function Editor({ member: m, player }: { member: Member; player: boolean }) {
  const url = base + '/' + m.userId
  return (
    <div className="split">
      <Form
        className="panel"
        submit="Save profile"
        success="Profile updated."
        action={async (data) => {
          await http.put(url, Object.fromEntries(data))
          await refresh()
        }}
      >
        <h2>
          {player ? '#' + m.auctionNumber + ' ' : ''}
          {m.name}
        </h2>
        <p>
          {m.email} · {m.status}
        </p>
        <Field name="name" label="Full name" maxLength={150} defaultValue={m.name} />
        <Field name="phone" label="Phone" type="tel" maxLength={30} defaultValue={m.phone} />
        {player && (
          <>
            <Field name="position" label="Position" maxLength={60} defaultValue={m.position} />
            <Field
              name="jerseySize"
              label="Jersey size"
              optional
              maxLength={20}
              defaultValue={m.jerseySize ?? ''}
            />
          </>
        )}
      </Form>
      <div className="panel grid gap-6">
        {m.status === 'Approved' && player && <Assignment member={m} />}
        {!player && <h2>{m.franchise || 'No franchise yet'}</h2>}
        {player || m.franchiseId ? (
          <Media base={url} hasImage={m.hasImage} player={player} />
        ) : (
          <p>Approve the owner before adding a franchise logo.</p>
        )}
      </div>
    </div>
  )
}

export function Directory({ player, totals }: { player: boolean; totals?: Totals }) {
  const [search, setSearch] = useState('')
  const [status, setStatus] = useState('')
  const [page, setPage] = useState(1)
  const [selected, setSelected] = useState<Member>()
  const type = player ? 'Player' : 'Owner'
  const filter = new URLSearchParams({ type, status, search }).toString()
  const query = useData<{ members: Member[]; total: number }>(base + '?' + filter + '&page=' + page, 30000)
  const download = useMutation({
    mutationFn: async () => {
      const result = await http.get<Blob>(base + '/export?' + filter, { responseType: 'blob' })
      const a = document.createElement('a')
      a.href = URL.createObjectURL(result.data)
      a.download = type + 's.xlsx'
      a.click()
      setTimeout(() => URL.revokeObjectURL(a.href), 10000)
    },
  })
  if (selected)
    return (
      <>
        <button className="link mb-5" onClick={() => setSelected(undefined)}>
          ← Back to {type.toLowerCase()}s
        </button>
        <Editor
          member={query.data?.members.find((m) => m.userId === selected.userId) ?? selected}
          player={player}
        />
      </>
    )
  return (
    <div className="grid gap-5">
      <div className="grid gap-4 md:grid-cols-[2fr_1fr_auto] items-end">
        <label>
          Search {type.toLowerCase()}s
          <input
            type="search"
            placeholder={player ? 'Name, number, position, team or contact' : 'Name, franchise or contact'}
            value={search}
            onChange={(e) => {
              setSearch(e.target.value)
              setPage(1)
            }}
          />
        </label>
        <label>
          Status
          <select
            value={status}
            onChange={(e) => {
              setStatus(e.target.value)
              setPage(1)
            }}
          >
            <option value="">All statuses{totals && ` (${totals.registered})`}</option>
            <option value="Pending">Pending{totals && ` (${totals.pending})`}</option>
            <option value="Approved">Approved{totals && ` (${totals.approved})`}</option>
            <option value="Rejected">Rejected{totals && ` (${totals.rejected})`}</option>
          </select>
        </label>
        <button
          className="btn"
          disabled={download.isPending || !query.data?.total}
          onClick={() => download.mutate()}
        >
          {download.isPending ? 'Preparing…' : 'Export Excel ↓'}
        </button>
      </div>
      {download.isError && <div role="alert">{message(download.error)}</div>}
      <Load query={query}>
        {({ members, total }) => (
          <>
            <div role="status" className="flex flex-wrap items-center justify-between gap-2 text-sm">
              <span>
                Showing <strong>{members.length ? `${(page - 1) * 10 + 1}–${(page - 1) * 10 + members.length}` : 0}</strong>
                {' '}of <strong>{total}</strong> {search.trim() || status ? 'matching ' : ''}
                {type.toLowerCase()}{total === 1 ? '' : 's'}
              </span>
              {(search || status) && (
                <button className="link" onClick={() => {
                  setSearch('')
                  setStatus('')
                  setPage(1)
                }}>Clear filters</button>
              )}
            </div>
            {members.length ? (
              <table className="directory">
                <thead>
                  <tr>
                    <th>{type}</th>
                    <th>Contact</th>
                    <th>Franchise</th>
                    <th>Registration</th>
                    <th>Profile</th>
                  </tr>
                </thead>
                <tbody>
                  {members.map((m) => (
                    <tr key={m.userId}>
                      <td>
                        <strong>
                          {player ? '#' + m.auctionNumber + ' · ' : ''}
                          {m.name}
                        </strong>
                        <p>{m.position}</p>
                      </td>
                      <td>
                        {m.email}
                        <p>{m.phone}</p>
                      </td>
                      <td>{m.franchise || 'Unassigned'}</td>
                      <td>
                        {m.status} · {m.isDemo?'Test entry':money(m.fee)}
                      </td>
                      <td>
                        <button className="link" onClick={() => setSelected(m)}>
                          Manage
                        </button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            ) : (
              <p className="panel">No matching {type.toLowerCase()}s.</p>
            )}
            <div className="flex items-center justify-between gap-2 flex-wrap">
              <small>
                {total} results · Page {page} of {Math.max(1, Math.ceil(total / 10))}
              </small>
              <div className="flex gap-4">
                <button disabled={page === 1} onClick={() => setPage(page - 1)}>
                  ← Previous
                </button>
                <button disabled={page * 10 >= total} onClick={() => setPage(page + 1)}>
                  Next →
                </button>
              </div>
            </div>
          </>
        )}
      </Load>
    </div>
  )
}
