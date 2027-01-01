import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { http, message, origin, useData, useSession } from './api'
import { Form, Load, Screen } from './ui'
import { inboxPath, type Messages } from './TournamentBar'

type Post={id:string;kind:string;text:string;created:string;hasImage:boolean}
type Candidate={id:string;fullName:string;team:string;auctionNumber:number;votes:number}
const feed='/api/public/posts'
const date=(s:string)=>new Date(s).toLocaleString('en-IN',{timeZone:'Asia/Kolkata',dateStyle:'medium',timeStyle:'short'})+' IST'

export function Inbox(){
  const query=useData<Messages>(inboxPath,30000)
  return <Screen kicker="Tournament" title="Notifications">
    <Load query={query}>{box=><section className="panel">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <h2>{box.items.filter(i=>i.unread).length} unread</h2>
        {box.items.some(i=>i.unread) && <Form submit="Mark all as read" action={async()=>{
          await http.put(inboxPath,JSON.stringify(box.now),{headers:{'Content-Type':'application/json'}})
          await query.refetch()
        }}><span className="sr-only">Read notifications</span></Form>}
      </div>
      {!box.items.length && <p>You’re up to date. Announcements and match reminders will appear here.</p>}
      {box.items.map((item,i)=><article className="cup-line" key={i}>
        <div><strong>{item.unread?'● ':''}{item.kind}</strong><p>{item.text}</p></div>
        <small>{date(item.at)}</small>
      </article>)}
    </section>}</Load>
  </Screen>
}

function PostContent({post}:{post:Post}){
  return <figure className={'cup-post '+post.kind}>
    {post.hasImage && <img loading="lazy" alt={post.text} src={origin+feed+'/'+post.id+'/image'}/>}
    <figcaption><small>{post.kind} · {date(post.created)}</small><p>{post.text}</p></figcaption>
  </figure>
}

export function Sponsors(){
  const posts=useData<Post[]>(feed,60000)
  const sponsors=posts.data?.filter(p=>p.kind==='Sponsor')
  if(!sponsors?.length) return null
  return <aside aria-label="Tournament sponsors" className="cup-sponsors">
    {sponsors.map(p=><img key={p.id} src={origin+feed+'/'+p.id+'/image'} alt={p.text}/>)}
  </aside>
}

export function Publisher(){
  const [kind,set]=useState('Announcement')
  const [version,reset]=useState(0)
  const posts=useData<Post[]>(feed)
  return <div className="split">
    <Form key={version} className="panel" submit="Publish to fan zone" action={async data=>{
      if(!data.get('image') || !(data.get('image') as File).size) data.delete('image')
      await http.post('/api/admin/posts',data)
      reset(n=>n+1)
      await posts.refetch()
    }}>
      <h2>Publish an update</h2>
      <label>Post type<select name="kind" value={kind} onChange={e=>set(e.target.value)}>
        <option>Announcement</option><option>Highlight</option><option value="Sponsor">Sponsor banner</option>
      </select></label>
      <label>{kind==='Sponsor'?'Sponsor name':'Message'}<textarea required name="text" maxLength={400} rows={4}/></label>
      {kind!=='Announcement' && <label>Photo or banner · up to 500 KB<input type="file" name="image" required={kind==='Sponsor'} accept="image/jpeg,image/png,image/webp"/></label>}
      <p>Public to everyone. Share only images you have permission to publish. Announcements also appear in the notification centre.</p>
      <Link className="link" to="/fans">Open fan zone ↗</Link>
    </Form>
    <section className="panel">
      <h2>Published posts</h2>
      <Load query={posts}>{rows=>rows.length?rows.map(p=><div key={p.id} className="mb-4">
        <PostContent post={p}/>
        <details><summary>Remove post</summary>
          <Form submit="Confirm removal" action={async()=>{await http.delete('/api/admin/posts/'+p.id);await posts.refetch()}}>
            <p>This will remove it from the public site.</p>
          </Form>
        </details>
      </div>):<p>No updates published yet.</p>}</Load>
    </section>
  </div>
}

function Voting(){
  const verifiedOnly=useData<{verifiedOnly:boolean}>('/api/public/vote-policy').data?.verifiedOnly
  const session=useSession()
  const active=session==='active'
  const endpoint=active?'/api/me/vote':'/api/fans/choice'
  const poll=useData<Candidate[]>('/api/public/poll',30000)
  const mine=useQuery({queryKey:[endpoint],enabled:session!=='checking' && !!poll.data?.length,
    queryFn:async()=>(await http.get<{player:string|null}>(endpoint,{withCredentials:!active})).data})
  const [error,setError]=useState('')
  const [busy,setBusy]=useState(false)
  async function vote(id:string){
    setBusy(true)
    setError('')
    try{
      await http.put(endpoint+'/'+id,null,{withCredentials:!active})
      await Promise.all([mine.refetch(),poll.refetch()])
    }catch(e){setError(message(e))}finally{setBusy(false)}
  }
  return <section className="panel">
    <h2>Fans’ favourite</h2>
    <p>{verifiedOnly?'Sign in with a verified, approved account to vote.':active?'One vote per approved account.':'One vote per browser using a 30-day cookie.'} Change your pick anytime. This poll has no effect on official awards.</p>
    {mine.isError && <button className="link" onClick={()=>mine.refetch()}>Retry loading your vote</button>}
    {error && <p role="alert">{error}</p>}
    <Load query={poll}>{rows=><div className="cup-scroll">
      {!rows.length && <p>Voting opens when players join squads.</p>}
      {rows.map(p=><div className="cup-line" key={p.id}>
        <div><strong>#{p.auctionNumber} · {p.fullName}</strong><p>{p.team} · {p.votes} votes</p></div>
        {(!verifiedOnly || active) && mine.isSuccess && <button className="btn" aria-pressed={mine.data?.player===p.id} disabled={busy||mine.data?.player===p.id} onClick={()=>vote(p.id)}>
          {mine.data?.player===p.id?'Your vote':'Vote'}</button>}
      </div>)}
    </div>}</Load>
  </section>
}

export function FanZone(){
  const query=useData<Post[]>(feed,30000)
  return <Screen kicker="From the ground" title="Fan zone">
    <div className="flex gap-5 flex-wrap mb-5">
      <Link className="btn" to="/auction">Watch auction ↗</Link>
      <Link className="btn" to="/fixtures">Matches & live scores ↗</Link>
      <Link className="btn" to="/teams">Player cards ↗</Link>
    </div>
    <Sponsors/>
    <div className="split">
      <section className="panel">
        <h2>News & highlights</h2>
        <Load query={query}>{rows=>{
          const news=rows.filter(p=>p.kind!=='Sponsor')
          return news.length?news.map(p=><PostContent key={p.id} post={p}/>):<p>Match highlights, photos and announcements will appear here.</p>
        }}</Load>
      </section>
      <Voting/>
    </div>
  </Screen>
}
