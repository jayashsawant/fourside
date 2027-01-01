import { useEffect, useRef, useState } from 'react'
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
  const [offline,setOffline] = useState(!navigator.onLine)
  const [alerts,enable] = useState(false)
  const [denied,deny] = useState(false)
  const last = useRef('')
  useEffect(() => {
    const update = () => setOffline(!navigator.onLine)
    window.addEventListener('online',update)
    window.addEventListener('offline',update)
    return () => { window.removeEventListener('online',update); window.removeEventListener('offline',update) }
  },[])
  const newest = inbox.data?.items.find(i=>i.unread)
  useEffect(() => {
    if (!active) { enable(false); last.current = ''; return }
    if (!inbox.data) return
    const id = newest ? newest.at + newest.kind + newest.text : 'none'
    if (alerts && newest && last.current && last.current !== id && Notification.permission === 'granted') {
      try { new Notification('Fourside · ' + newest.kind,{body:'Open your tournament inbox for an update.'}) }
      catch { deny(true); enable(false) }
    }
    last.current = id
  },[alerts,active,newest,inbox.data])
  const current=cups.data?.find(c=>cupLink(c.cupId)===cupPath)
  const unread=inbox.data?.items.filter(i=>i.unread).length ?? 0
  return <div className="cup-strip">
    {offline && <div role="status">Offline · Showing the last update. Live updates will resume when connected.</div>}
    <nav className="wrap" aria-label="Tournament links">
      {current && <select aria-label="Choose tournament" value={cupPath}
        onChange={e=>location.assign(e.target.value+'/')}>
        {cups.data?.map(c=><option key={c.cupId} value={cupLink(c.cupId)}>{c.name}{c.demo?' · Test':''}</option>)}
      </select>}
      {cupPath && !current && !cups.isPending && <a href="/">Return to main tournament</a>}
      <NavLink to="/teams">Teams</NavLink>
      <NavLink to="/fans">Fan zone</NavLink>
      {active && <NavLink to="/inbox">Notifications {unread>0 && <b>{unread}</b>}</NavLink>}
      {active && 'Notification' in window && <button className="link" aria-pressed={alerts} onClick={async()=>{
        if (alerts) return enable(false)
        const granted = await Notification.requestPermission().catch(()=>'denied') === 'granted'
        deny(!granted); enable(granted)
      }}>Tab alerts {alerts?'on':'off'}</button>}
      {denied && <span role="status">Browser alerts unavailable. Check Notifications.</span>}
    </nav>
    {current?.demo && <div className="preview-notice">Test tournament · No real payments or payment information</div>}
  </div>
}
