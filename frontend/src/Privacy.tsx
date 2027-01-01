import { useState } from 'react'
import { cache, http, useData } from './api'
import { Field, Form, Load } from './ui'

export function ProofRetention() {
  const [days,select] = useState(90)
  const [done,setDone] = useState(false)
  const preview = useData<number>('/api/admin/privacy/proofs?days='+days)
  return <details className="panel mt-5">
    <summary>Payment screenshot retention</summary>
    <p>Remove only reviewed screenshots in this tournament. Pending entries and transaction records stay intact. This is permanent.</p>
    <label>Keep reviewed screenshots for
      <select value={days} onChange={e => { select(Number(e.target.value)); setDone(false) }}>
        {[30,90,180,365].map(n=><option key={n} value={n}>{n} days</option>)}
      </select>
    </label>
    {done && <p role="status">Screenshots removed.</p>}
    <Load query={preview}>{count => count > 0 ?
      <Form key={days} submit={'Remove '+count+' screenshots'} action={async form=>{
        await http.post('/api/admin/privacy/proofs',{days,count,confirmation:form.get('confirmation')})
        cache.removeQueries({predicate:q=>String(q.queryKey[0]).endsWith('/screenshot')})
        await cache.invalidateQueries({predicate:q=>String(q.queryKey[0]).startsWith('/api/admin/')})
        setDone(true)
      }}>
        <Field label={'Type REMOVE to permanently delete '+count+' screenshots'} name="confirmation" pattern="REMOVE"/>
      </Form> : <p>No eligible screenshots.</p>}</Load>
  </details>
}

export function DeleteRejected({id,back}:{id:string;back:(notice:string)=>void}){
  return <details>
    <summary>Remove rejected registration</summary>
    <p>Permanently remove the profile and proof. If this is the only registration, the login will also be deleted.</p>
    <Form submit="Delete registration" action={async data=>{
      await http.post('/api/admin/privacy/rejected/'+id,Object.fromEntries(data))
      cache.removeQueries({predicate:q=>String(q.queryKey[0]).includes(id)})
      back('Rejected registration deleted.')
      await cache.invalidateQueries({predicate:q=>String(q.queryKey[0]).startsWith('/api/admin/')})
    }}>
      <Field label="Confirm participant email" name="email" type="email" autoComplete="off"/>
      <Field label="Type DELETE to confirm" pattern="DELETE" name="confirmation"/>
    </Form>
  </details>
}
