import { useEffect, useState } from 'react'
import type { Board } from './scores'

export function Share({title}:{title:string}){
  const [notice,setNotice]=useState('')
  async function share(){
    try{
      if(navigator.share) await navigator.share({title,text:title,url:location.href})
      else {await navigator.clipboard.writeText(location.href);setNotice('Link copied.')}
    }catch(error){if((error as Error).name!=='AbortError')setNotice('Copy the address from your browser to share.')}
  }
  return <span><button className="link" onClick={share}>Share ↗</button> <small aria-live="polite">{notice}</small></span>
}

export function Countdown({at}:{at:string}){
  const [now,tick]=useState(Date.now)
  useEffect(()=>{const t=setInterval(()=>tick(Date.now()),1000);return ()=>clearInterval(t)},[])
  const s=Math.ceil((Date.parse(at)-now)/1000)
  return s>0?<span className="tabular-nums">Kickoff in {Math.floor(s/86400)}d {Math.floor(s/3600)%24}h {Math.floor(s/60)%60}m {s%60}s</span>:null
}

export function ResultCard({game:g}:{game:Board}){
  const [feedback,note]=useState('')
  async function save(share=false){
    const canvas=document.createElement('canvas')
    canvas.width=1080
    canvas.height=1080
    const pen=canvas.getContext('2d')!
    pen.fillStyle='#10221a'
    pen.fillRect(0,0,1080,1080)
    pen.strokeStyle='#ffffff22'
    pen.lineWidth=5
    pen.strokeRect(44,44,992,992)
    pen.beginPath()
    pen.arc(540,540,235,0,2*Math.PI)
    pen.stroke()
    pen.textAlign='center'
    function line(text:string,y:number,size:number,color='#fff'){
      pen.fillStyle=color
      pen.font='bold '+size+'px sans-serif'
      pen.fillText(text,540,y,915)
    }
    line('FOURSIDE   /   '+(g.walkoverWinner?'WALKOVER':'FULL TIME'),150,38,'#bcf279')
    line(g.home.name,335,78)
    line(g.homeGoals+'  –  '+g.awayGoals,605,200,'#bcf279')
    line(g.away.name,780,78)
    if(g.homePenalties!=null)line('Penalties  '+g.homePenalties+' – '+g.awayPenalties,850,35)
    line(g.venue+' · '+new Date(g.kickoff).toLocaleDateString('en-IN',{timeZone:'Asia/Kolkata'}),950,34)
    if(share){
      const blob=await new Promise<Blob|null>(resolve=>canvas.toBlob(resolve))
      if(blob){
        const files=[new File([blob],'Fourside-result.png',{type:'image/png'})]
        if(navigator.canShare?.({files})){
          try{await navigator.share({files,title:'Fourside result'});return}
          catch(e){if((e as Error).name==='AbortError')return}
        }
      }
      note('Image downloaded. Attach it in WhatsApp or Instagram.')
    }
    const link=document.createElement('a')
    link.download='Fourside-result.png'
    link.href=canvas.toDataURL()
    link.click()
  }
  return <div className="flex gap-5 items-center flex-wrap">
    <button className="btn" onClick={()=>save()}>Download result PNG</button>
    <button className="btn" onClick={()=>save(true)}>Share result image</button>
    <small aria-live="polite">{feedback}</small>
    <Share title={g.home.name+' '+g.homeGoals+'–'+g.awayGoals+' '+g.away.name}/>
  </div>
}
