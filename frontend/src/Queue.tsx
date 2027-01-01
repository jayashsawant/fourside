import { useEffect, useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { cache, http, message, money, useData, type Row, type Details } from './api'
import { DeleteRejected } from './Privacy'
import { Load, Picture } from './ui'

const path = '/api/admin/registrations'

export function ProtectedImage({ url, alt }: { url: string; alt: string }) {
  // A direct image tag cannot send the Admin bearer token.
  const image = useQuery({
    queryKey: [url],
    gcTime: 0,
    queryFn: async ({ signal }) => (await http.get<Blob>(url, { responseType: 'blob', signal })).data,
  })
  const [src, setSrc] = useState('')
  useEffect(() => {
    if (!image.data) return
    const local = URL.createObjectURL(image.data)
    setSrc(local)
    return () => URL.revokeObjectURL(local)
  }, [image.data])
  return <Load query={image}>{() => src && <Picture key={src} src={src} alt={alt} />}</Load>
}

function Review({ id, back }: { id: string; back: (notice?: string) => void }) {
  const query = useData<Details>(path + '/' + id)
  const [reason, setReason] = useState('')
  const [choice, setChoice] = useState<'approve' | 'reject' | null>(null)
  const decision = useMutation({
    mutationFn: (action: 'approve' | 'reject') =>
      http.post(path + '/' + id + '/' + action, action === 'reject' ? { reason } : null),
    onSuccess: async (_, action) => {
      await cache.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith('/api/admin/') })
      back(
        action === 'approve'
          ? 'Registration approved. Dashboard access is now open.'
          : 'Registration rejected. The applicant can see your reason.',
      )
    },
  })
  return (
    <>
      <button className="link mb-5" disabled={decision.isPending} onClick={() => back()}>
        ← Back to queue
      </button>
      <Load query={query}>
        {({ registration: row, profile, screenshotUrl }) => (
          <div className="split">
            <section className="panel grid gap-3">
              <h2>{profile.fullName}</h2>
              <strong>
                {row.type} · {row.status}
              </strong>
              <p>
                {row.email} · {row.emailConfirmed ? "Verified" : "Unverified"}
                <br />
                {profile.phone}
              </p>
              {profile.position && (
                <p>
                  {profile.position} {profile.jerseySize}
                </p>
              )}
              <p>{new Date(row.submittedAt).toLocaleString('en-IN')}</p>
              <strong>
                {row.isDemo?'Test entry':money(row.amountDeclared)} · {row.transactionId}
              </strong>
              {row.rejectionReason && <p>{row.rejectionReason}</p>}
              {row.status === 'Pending' && (
                <fieldset disabled={decision.isPending} className="grid gap-4">
                  {choice ? (
                    <div className="grid gap-4 rounded-lg border border-stone-300 bg-stone-50 p-4">
                      {choice === 'approve' ? (
                        <div>
                          <strong>
                            Approve {row.isDemo?'test entry':money(row.amountDeclared)} for {profile.fullName}?
                          </strong>
                          <p>This unlocks the {row.type.toLowerCase()} dashboard. Rejected entries can submit corrected proof.</p>
                        </div>
                      ) : (
                        <label>
                          Reason for rejection
                          <textarea
                            autoFocus
                            maxLength={1000}
                            value={reason}
                            onChange={(e) => setReason(e.target.value)}
                          />
                        </label>
                      )}
                      {decision.isError && <div role="alert">{message(decision.error)}</div>}
                      <div className="flex flex-wrap gap-3">
                        <button
                          className="btn outlineBtn"
                          onClick={() => {
                            decision.reset()
                            setChoice(null)
                          }}
                        >
                          Cancel
                        </button>
                        <button
                          className={choice === 'approve' ? 'btn lime' : 'btn'}
                          disabled={choice === 'reject' && !reason.trim()}
                          onClick={() => decision.mutate(choice)}
                        >
                          {choice === 'approve' ? 'Confirm approval' : 'Confirm rejection'}
                        </button>
                      </div>
                    </div>
                  ) : (
                    <>
                      <p>{row.isDemo?'Test registration. No payment required.':'Verify the payment in your UPI history. Rejected entries can submit corrected proof.'}</p>
                      <div className="flex flex-wrap gap-3">
                        <button className="btn lime" onClick={() => setChoice('approve')}>
                          Approve
                        </button>
                        <button className="btn outlineBtn" onClick={() => setChoice('reject')}>
                          Reject
                        </button>
                      </div>
                    </>
                  )}
                  {decision.isPending && <p role="status">Saving decision…</p>}
                </fieldset>
              )}
            </section>
            <section className="panel">
              <h2>{row.isDemo?'Sample image':'Payment proof'}</h2>
              {row.hasProof ? <ProtectedImage alt="Payment screenshot" url={screenshotUrl} /> : <p>Screenshot removed.</p>}
              {row.status === 'Rejected' && <DeleteRejected id={id} back={back}/>}
            </section>
          </div>
        )}
      </Load>
    </>
  )
}

export function Queue() {
  const [status, setStatus] = useState('Pending')
  const [type, setType] = useState('')
  const [id, setId] = useState('')
  const query = useData<Row[]>(path + '?status=' + status + '&type=' + type, 30000)
  const [notice, setNotice] = useState('')
  if (id)
    return (
      <Review
        id={id}
        back={(text = '') => {
          setNotice(text)
          setId('')
        }}
      />
    )
  return (
    <>
      {notice && (
        <div role="status" className="mb-5 flex items-center justify-between gap-3">
          {notice}
          <button className="link" onClick={() => setNotice('')}>
            Dismiss
          </button>
        </div>
      )}
      <div className="grid grid-cols-2 gap-4 max-w-lg mb-6">
        <label>
          Status
          <select value={status} onChange={(e) => setStatus(e.target.value)}>
            <option value="">All statuses</option>
            <option>Pending</option>
            <option>Approved</option>
            <option>Rejected</option>
          </select>
        </label>
        <label>
          Role
          <select value={type} onChange={(e) => setType(e.target.value)}>
            <option value="">All roles</option>
            <option>Player</option>
            <option>Owner</option>
          </select>
        </label>
      </div>
      <Load query={query}>
        {(rows) =>
          rows.length ? (
            <div className="grid gap-3">
              {rows.map((row) => (
                <button
                  className="panel grid gap-2 text-left md:grid-cols-4 hover:bg-lime-100"
                  key={row.id}
                  onClick={() => setId(row.id)}
                >
                  <strong>{row.email}</strong>
                  <span>
                    {row.type} · {row.status}
                  </span>
                  <span>
                    {row.isDemo?'Test entry':money(row.amountDeclared)} · {row.transactionId}
                  </span>
                  <span className="md:text-right">View details ↗</span>
                </button>
              ))}
            </div>
          ) : (
            <p className="panel">No registrations match these filters.</p>
          )
        }
      </Load>
    </>
  )
}
