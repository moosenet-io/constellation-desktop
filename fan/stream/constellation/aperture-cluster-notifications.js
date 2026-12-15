(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;else root.ApertureClusterNotifications=api;})(globalThis,function(){'use strict';
const COLORS={review:'#f6c75f',failure:'#ff5a6a',done:'#37e08a',info:'#c4a5fb'};
const SOURCES=['/constellation.json','/constellation/steam.json','/constellation/launchers.json'];
const clean=(x,n=160)=>String(x==null?'':x).replace(/[\u0000-\u001f]/g,' ').slice(0,n);
const cluster=msg=>msg==='G:1'?'games':msg==='B:1'?'services':null;
function normalize(raw,now){if(!raw||!['games','services'].includes(raw.cluster)||!raw.id||!raw.title)return null;
 const time=typeof raw.at==='number'?raw.at:Date.parse(raw.at);if(!Number.isFinite(time)||time>now+60000||time<now-86400000)return null;
 return {id:clean(raw.id,120),cluster:raw.cluster,source:clean(raw.source||raw.cluster,64),title:clean(raw.title),at:Math.min(time,now),severity:COLORS[raw.severity]?raw.severity:'info',item:clean(raw.item||raw.id,120)};}
function model(clock=Date.now){const items=new Map(),prior=new Map();let state='active';
 function prune(){const now=clock();for(const [key,n]of items)if(n.at<now-86400000)items.delete(key);if(items.size>50){const sorted=[...items].sort((a,b)=>b[1].at-a[1].at||a[0].localeCompare(b[0]));items.clear();sorted.slice(0,50).forEach(([k,v])=>items.set(k,v));}}
 function add(raw){const n=normalize(raw,clock());if(!n)return;const key=n.cluster+':'+n.id,old=items.get(key);if(!old||n.at>=old.at)items.set(key,n);prune();}
 function observed(key,status,data,initial){const previous=prior.get(key);prior.set(key,status);if(prior.size>512)prior.delete(prior.keys().next().value);if(previous===status)return;if(previous!==undefined||initial)add({...data,id:key+':'+status,at:clock()});}
 function ingest(source,value){if(!value||typeof value!=='object')return;
  if(source===SOURCES[0]){const s=value.sections||{};for(const [name,section]of [['games',s.games],['services',s.cluster],['services',s.lumina],['services',s.harmony],['services',s.plex]]){
   if(!section)continue;for(const n of Array.isArray(section.notifications)?section.notifications:[])add({...n,cluster:name});
   if(name==='services')for(const service of (Array.isArray(section.services)?section.services:[]).slice(0,200)){
    const status=String(service.state||'').toLowerCase(),name=clean(service.name,64);if(!name||!['up','down','failed','error','healthy','degraded'].includes(status))continue;
    const failed=['down','failed','error'].includes(status);observed('service:'+name,status,{cluster:'services',source:'Service health',title:name+' · '+status,severity:failed?'failure':status==='degraded'?'review':'done',item:name},failed||status==='degraded');}
   for(const [kind,rows]of [['build',section.builds],['transcode',section.transcodes],['alert',section.alerts]])for(const row of (Array.isArray(rows)?rows:[]).slice(0,200)){
    const status=String(row.state||row.status||'').toLowerCase(),id=clean(row.id||row.name,100);if(!id||!status)continue;const failed=/^(failed|failure|error|critical)$/.test(status),done=/^(done|complete|completed|success)$/.test(status);
    observed(kind+':'+id,status,{cluster:'services',source:kind,title:clean(row.title||row.name||id)+' · '+status,severity:failed?'failure':done?'done':'review',item:id},failed||!done);}
  }}
  if(source===SOURCES[1])for(const d of (Array.isArray(value.downloads)?value.downloads:[]).slice(0,200)){
   if(d.appid==null)continue;const status=d.error?'failed':d.dl_pct>=100?'done':d.dl_pct!=null?'downloading':'queued';
   observed('steam:'+clean(d.appid),status,{cluster:'games',source:'Steam',title:clean(d.name||d.appid)+' · '+status,severity:status==='failed'?'failure':status==='done'?'done':'review',item:String(d.appid)},status!=='done');}
  if(source===SOURCES[2])for(const app of (Array.isArray(value.launchers)?value.launchers:[]).slice(0,100)){
   if(!app.id||typeof app.running!=='boolean')continue;observed('launcher:'+clean(app.id),String(app.running),{cluster:'games',source:'Launcher',title:clean(app.name||app.id)+(app.running?' · opened':' · closed'),severity:'info',item:String(app.id)},false);}
 }
 return {add,ingest,setState:s=>{if(['active','idle','asleep','gaming-parked','gaming-revealed'].includes(s))state=s;},list:c=>{prune();return [...items.values()].filter(n=>n.cluster===c&&state!=='asleep'&&(!state.startsWith('gaming-')||n.severity==='failure')).sort((a,b)=>b.at-a.at||a.id.localeCompare(b.id));},getState:()=>state,size:()=>items.size};
}
function create(options){const env=options.env||window,doc=env.document,m=model(options.clock||Date.now);let bus=null,off=[],timer=null,pending=false,closed=false,popup=null,hovered=null,hideTimer=null;
 const changed=()=>{if(hovered)render();options.invalidate();};
 function connect(next){off.splice(0).forEach(fn=>fn());bus=next;if(bus&&typeof bus.on==='function'){
  for(const source of SOURCES)off.push(bus.on(source,v=>{m.ingest(source,v);changed();}));
  off.push(bus.on('state',v=>{m.setState(typeof v==='string'?v:v&&v.state);changed();}));m.setState(bus.state);changed();
 }}
 function getPopup(){if(popup)return popup;popup=doc.createElement('section');popup.id='ap-grabber-notifications';popup.setAttribute('aria-label','Cluster notifications');
  popup.style.cssText='position:fixed;z-index:12;display:none;width:320px;max-width:calc(100vw - 16px);max-height:300px;overflow:auto;box-sizing:border-box;padding:10px;border-radius:10px;border:1px solid #66597e;background:#161130;color:#f4f2fb;font:13px Segoe UI,sans-serif;box-shadow:0 12px 32px #0006';
  popup.addEventListener('mouseenter',()=>env.clearTimeout(hideTimer));popup.addEventListener('mouseleave',()=>hover(null));popup.addEventListener('keydown',e=>{if(e.key==='Escape'){hover(null,true);e.stopPropagation();}});doc.body.appendChild(popup);return popup;}
 function open(n){if(!n)return;options.open(n.cluster,n);hover(null,true);}
 function render(){const el=getPopup();el.replaceChildren();const title=doc.createElement('strong');title.textContent=(hovered==='games'?'Games':'Services')+' notifications';el.append(title);
  const rows=m.list(hovered).slice(0,5);if(!rows.length){const p=doc.createElement('p');p.textContent='No recent notifications';el.append(p);}
  rows.forEach(n=>{const button=doc.createElement('button');button.style.cssText='display:block;width:100%;min-height:48px;margin-top:6px;text-align:left;padding:8px;background:#221a40;border:1px solid '+COLORS[n.severity]+';border-radius:6px;color:#f4f2fb;cursor:pointer';
   const label=doc.createElement('div');label.textContent=n.title;const meta=doc.createElement('small');meta.textContent=n.severity+' · '+n.source+' · '+new Date(n.at).toLocaleTimeString([],{hour:'2-digit',minute:'2-digit'});button.append(label,meta);button.addEventListener('click',e=>{e.stopPropagation();open(n);});el.append(button);});
 }
 function hover(msg,x,y){env.clearTimeout(hideTimer);const c=cluster(msg);if(!c){if(popup&&popup.contains(doc.activeElement)&&x!==true)return;hideTimer=env.setTimeout(()=>{hovered=null;if(popup)popup.style.display='none';options.invalidate();},x===true?0:240);return;}
  const previous=hovered;hovered=c;if(previous!==c||!popup)render();const el=getPopup();el.style.display='block';el.style.left=Math.max(8,Math.min(env.innerWidth-el.offsetWidth-8,x||8))+'px';el.style.top=Math.max(8,Math.min(env.innerHeight-el.offsetHeight-8,(y||env.innerHeight)-el.offsetHeight-12))+'px';options.invalidate();
 }
 async function fallback(){if(closed||pending||doc.hidden||bus&&bus.connected||m.getState()==='asleep')return;pending=true;
  try{m.ingest(SOURCES[0],options.legacyFeed&&options.legacyFeed());await Promise.all(SOURCES.slice(1).map(async source=>{try{const response=await env.fetch(source,{cache:'no-store',signal:AbortSignal.timeout(4000)});if(response.ok)m.ingest(source,await response.json());}catch(_){}}));changed();}finally{pending=false;}}
 function draw(ctx,msg,x,y,w,h){const list=m.list(cluster(msg));if(!list.length)return false;const n=list[0];ctx.save();ctx.fillStyle=COLORS[n.severity];ctx.beginPath();ctx.roundRect(x+w-25,y+3,22,13,4);ctx.fill();ctx.fillStyle='#0d0b1a';ctx.font='700 9px Segoe UI';ctx.textAlign='center';ctx.fillText(list.length>9?'9+':String(list.length),x+w-14,y+13);
  if(w<70){ctx.restore();return true;}ctx.beginPath();ctx.rect(x+22,y+h/2,w-44,h/2);ctx.clip();ctx.textAlign='left';ctx.fillStyle='#f4f2fb';ctx.font='500 8px Segoe UI';let text=n.title;while(text.length>1&&ctx.measureText(text+'…').width>w-44)text=text.slice(0,-1);ctx.fillText(text===n.title?text:text+'…',x+22,y+h-4);ctx.restore();return true;}
 function regions(scale){if(!popup||popup.style.display==='none')return[];const r=popup.getBoundingClientRect();return [[[r.left/scale,r.top/scale],[r.right/scale,r.top/scale],[r.right/scale,r.bottom/scale],[r.left/scale,r.bottom/scale]].map(p=>p.map(Math.round))];}
 function click(e){if(e.target.closest&&e.target.closest('#ap-grabber-notifications'))return;const msg=options.hit(e.clientX,e.clientY),list=m.list(cluster(msg));if(list.length){e.preventDefault();e.stopImmediatePropagation();open(list[0]);}}
 const ready=e=>connect(e.detail&&e.detail.bus),leave=e=>{if(!e.relatedTarget)hover(null);};
 connect(options.bus);env.addEventListener('aperture:bus-ready',ready);env.addEventListener('click',click,true);env.addEventListener('mouseout',leave);
 if(!options.sample){timer=env.setInterval(fallback,30000);fallback();}
 return {model:m,draw,hover,regions,connect,legacy(feed,tray){if(bus&&bus.connected)return;m.ingest(SOURCES[0],feed);if(tray&&tray.overnight==='1')m.setState('asleep');else if(tray&&tray.game==='1')m.setState('gaming-parked');else if(tray&&tray.game==='0')m.setState('active');changed();},close(){closed=true;off.splice(0).forEach(fn=>fn());env.clearInterval(timer);env.clearTimeout(hideTimer);env.removeEventListener('aperture:bus-ready',ready);env.removeEventListener('click',click,true);env.removeEventListener('mouseout',leave);if(popup)popup.remove();},open};
}
const FOCUS_KEY='aperture.cluster.notification-focus.v1';
function publishFocus(env,n){const payload={...n,selectedAt:Date.now()};try{env.localStorage.setItem(FOCUS_KEY,JSON.stringify(payload));}catch(_){}return payload;}
function receive(env,target,onFocus){function accept(text){let n;try{n=JSON.parse(text);}catch(_){return;}if(!n||n.cluster!==target||!Number.isFinite(n.selectedAt)||Math.abs(Date.now()-n.selectedAt)>15000)return;
 const safe=normalize(n,Date.now());if(safe)onFocus(safe);}
 const handler=e=>{if(e.key===FOCUS_KEY)accept(e.newValue);};env.addEventListener('storage',handler);try{accept(env.localStorage.getItem(FOCUS_KEY));}catch(_){}return()=>env.removeEventListener('storage',handler);}
return {model,normalize,create,COLORS,SOURCES,publishFocus,receive};
});
