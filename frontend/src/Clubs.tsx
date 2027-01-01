import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { origin, useData } from './api'
import { Load, Screen } from './ui'
import { Share } from './Sharing'

type Player = {id:string;name:string;position:string;number:number;price:number|null;photo:boolean;updatedAt:string}
import { Shirt, type Colours } from './Kit'
type Club = Colours & {id:string;name:string;owner:string;logo:boolean;updatedAt:string;players:Player[]}
type Stats = {id:string;goals:number;assists:number;awards:number;appearances:number;yellow:number;red:number;cleanSheets:number;goalsConceded:number;goalkeeperMatches:number}

export function Clubs(){
  const [params,setParams]=useSearchParams()
  const [search,setSearch]=useState('')
  const query=useData<Club[]>('/api/public/clubs',30000)
  const stats=useData<Stats[]>('/api/public/statistics',30000)
  const id=params.get('team')
  function photo(key:string,name:string,show:boolean,version:string){
    return show ? <img loading="lazy" className="rounded-xl size-14 object-cover" alt={name} src={origin+'/api/public/clubs/'+key+'/image?v='+encodeURIComponent(version)}/>
      : <span className="team-mark">{name.trim().slice(0,2).toUpperCase()}</span>
  }
  return <Screen kicker="Tournament" title="Teams & players">
    <Load query={query}>{clubs=>{
      const selected=clubs.find(c=>c.id===id)
      const visible=selected?[selected]:clubs.filter(c=>[c.name,c.owner,...c.players.map(p=>p.name)].join(' ').toLowerCase().includes(search.trim().toLowerCase()))
      return <>
        <div className="flex flex-wrap gap-4 items-center justify-between mb-5">
          {selected?<button className="link" onClick={()=>setParams({})}>← All teams</button>:
            <input type="search" className="max-w-md" value={search} placeholder="Find a team, player or owner" aria-label="Find a team, player or owner" onChange={e=>setSearch(e.target.value)}/>}
          <Link className="link" to="/standings#leaders">Player statistics ↗</Link>
        </div>
        {!visible.length && <p>No matching teams.</p>}
        <div className={selected?'':'split'}>
          {visible.map(c=><section key={c.id} className="panel">
            <div className="flex flex-wrap gap-4 items-center">
              <Shirt kit={c}/>{photo(c.id,c.name,c.logo,c.updatedAt)}
              <div><h2 className="mb-1">{c.name}</h2><p>{c.owner} · Playing owner</p></div>
            </div>
            {selected ? <>
              <div className="flex flex-wrap gap-4 my-5">
                <Share title={c.name}/><Link className="link" to={'/fixtures?team='+c.id}>Team fixtures</Link>
              </div>
              <div className="grid md:grid-cols-2 gap-4">{c.players.map(p=>{
                const row=stats.data?.find(s=>s.id===p.id)
                return <article key={p.id} className="profile-card">
                  <div className="flex items-center gap-4">
                    {photo(p.id,p.name,p.photo,p.updatedAt)}
                    <div><strong>#{p.number} · {p.name}</strong><div>{p.position}</div></div>
                  </div>
                  <small>{p.price ? p.price.toLocaleString('en-IN')+' points' : 'Squad selection'}</small>
                  <div className="grid grid-cols-4 gap-2 mt-4">
                    {(['appearances','goals','assists','awards'] as const).map(k=>
                      <div key={k}><b className="block text-xl">{row?.[k]??0}</b><small className="capitalize">{k==='appearances'?'Played':k}</small></div>)}
                  </div>
                  {row && <p className="mt-3 text-sm">{row.yellow} yellow · {row.red} red
                    {row.goalkeeperMatches>0 && ' · '+row.cleanSheets+' clean sheets · '+row.goalsConceded+' conceded'}</p>}
                </article>
              })}</div>
            </> : <>
              <p className="my-4">{c.players.map(p=>p.name).join(' · ') || 'Awaiting player selection'}</p>
              <button className="link" onClick={()=>setParams({team:c.id})}>View squad · {c.players.length+1} members ↗</button>
            </>}
          </section>)}
        </div>
      </>
    }}</Load>
  </Screen>
}
