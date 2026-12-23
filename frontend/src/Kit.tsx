import { useState } from 'react'
import { cache, http, useData } from './api'
import { Load, Form } from './ui'

export type Colours = {shirt:string;trim:string;pattern:string}
const path='/api/owner/kit'
export function Shirt({kit}:{kit:Colours}){
  return <svg width="78" height="84" viewBox="0 0 100 104" role="img" aria-label={kit.pattern+' jersey'}>
    <path fill={kit.shirt} stroke="currentColor" strokeWidth="1" d="M35 6Q50 20 65 6L84 14 98 38 80 49 75 40V98H25V40L20 49 2 38 16 14Z"/>
    {kit.pattern==='Stripes' && <path stroke={kit.trim} strokeWidth="8" d="M34 13V98M50 17V98M66 13V98"/>}
    {kit.pattern==='Sash' && <path fill={kit.trim} d="M25 82V64L75 19V37Z"/>}
    <path stroke={kit.trim} strokeWidth="5" fill="none" d="M35 7Q50 26 65 7M4 35L21 46M96 35L79 46M25 94H75"/>
  </svg>
}
export function KitEditor(){
  const query=useData<Colours>(path)
  return <Load query={query}>{kit=><Design saved={kit}/>}</Load>
}
function Design({saved}:{saved:Colours}){
  const [kit,set]=useState(saved)
  return <Form className="panel" submit="Save jersey" success="Team kit saved." action={async()=>{
    const result=await http.put<Colours>(path,kit)
    cache.setQueryData([path],result.data)
    await cache.invalidateQueries({queryKey:['/api/public/clubs']})
  }}>
    <h2>Team kit</h2>
    <div className="flex items-center gap-4 flex-wrap">
      <Shirt kit={kit}/>
      <label>Shirt<input type="color" value={kit.shirt} onChange={e=>set({...kit,shirt:e.target.value})}/></label>
      <label>Trim<input type="color" value={kit.trim} onChange={e=>set({...kit,trim:e.target.value})}/></label>
    </div>
    <label>Pattern<select value={kit.pattern} onChange={e=>set({...kit,pattern:e.target.value})}>
      <option>Solid</option><option>Stripes</option><option>Sash</option>
    </select></label>
    <small>Shown beside your logo on the Teams page. Manage your logo and its visibility in your profile.</small>
  </Form>
}
