import { NavLink } from 'react-router-dom'
import { cupPath, useData } from './api'
import './competition.css'

export type Cup = { cupId:string; name:string; demo:boolean }
export const cupLink = (id:string) => id==='00000000-0000-0000-0000-000000000000' ? '' : '/cup/'+id
export const cupsPath = '/api/public/cups'
export const inboxPath = '/api/me/inbox'
export type Messages = {now:string;items:{kind:string;text:string;at:string;unread:boolean}[]}

export function TournamentBar({active}:{active:boolean}){
  const cups=useData<Cup[]>(cupsPath)
  const inbox=useData<Messages>(inboxPath,30000,active)
  const current=cups.data?.find(c=>cupLink(c.cupId)===cupPath)
  const unread=inbox.data?.items.filter(i=>i.unread).length ?? 0
  return <div className="cup-strip">
    <nav className="wrap" aria-label="Tournament links">
      {current && <select aria-label="Choose tournament" value={cupPath}
        onChange={e=>location.assign(e.target.value+'/')}>
        {cups.data?.map(c=><option key={c.cupId} value={cupLink(c.cupId)}>{c.name}{c.demo?' · Test':''}</option>)}
      </select>}
      {cupPath && !current && !cups.isPending && <a href="/">Return to main tournament</a>}
      <NavLink to="/teams">Teams</NavLink>
      <NavLink to="/fans">Fan zone</NavLink>
      {active && <NavLink to="/inbox">Notifications {unread>0 && <b>{unread}</b>}</NavLink>}
    </nav>
    {current?.demo && <div className="preview-notice">Test tournament · No real payments or payment information</div>}
  </div>
}
