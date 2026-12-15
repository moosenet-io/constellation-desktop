/* PANELS-1 shared material adapter. Existing pages own data, charts, hit tests and cadence. */
(function(root,factory){if(typeof module==='object'&&module.exports)module.exports=factory(null);else root.AxisPanels=factory(root)})(typeof window==='undefined'?globalThis:window,function(env){
'use strict';
const MODES=Object.freeze(['hide','peek','compact','deployed']);
const COLORS=Object.freeze({case:'#291B32',mid:'#1B1225',shadow:'#160F1D',bed:'#0C0B16',ink:'#FCF9FF',secondary:'#CDC5DE',lumina:'#B77CFF',claude:'#FD965D',chatgpt:'#CDD3E5',system:'#3FBF9A'});
function grain(span,d){if(!(span>0)||!Number.isFinite(d))return 0;const full=Math.min(79,span*.085),zero=Math.min(237,span*.28),t=Math.max(0,Math.min(1,(d-full)/(zero-full)));return 1-t*t*(3-2*t)}
function seatFor(document,id,mode='deployed',role=null){const list=Array.isArray(document?.panels)?document.panels:Object.entries(document?.panels||{}).map(([id,v])=>({id,...v}));const s=list.find(x=>(x.id===id||x.page===id)&&(!x.mode||x.mode===mode)&&(!role||!x.role||x.role===role));if(!s)return null;const r=s.rect||s.bounds||s;const a=[r.x,r.y,r.width??r.w,r.height??r.h];const native=document.coordinates?.startsWith('monitor-local px@1x');if(!a.every(Number.isFinite)||a[2]<=0||a[3]<0||a[3]===0&&(!native||mode!=='hide'))return null;const space=s.coordinate_space||document.coordinate_space||(native?'monitor-local-px@1x':null);if(!['client-css-px','screen-physical-px','monitor-local-px@1x'].includes(space))return null;return{id,coordinate_space:space,rect:{x:a[0],y:a[1],width:a[2],height:a[3]},attachment:s.attachment||s.receiver||null,monitor:s.monitor||null,...(native?{role:s.role,mode:s.mode,visible:a[3]>0,port:{part:s.portPart,point:s.portPoint,x:s.portX,y:s.portY,instance:s.portInstance},collar:{part:s.collarPart,x:s.collarX,y:s.collarY},variant:s.variant}:{})};}
function toPhysical(seat,monitor){if(seat?.coordinate_space!=='monitor-local-px@1x'||![monitor?.x,monitor?.y,monitor?.width,monitor?.height].every(Number.isFinite)||monitor.width<=0||monitor.height<=0)return null;const canvas=seat.role==='services'?[1440,2560]:seat.role==='gaming'?[2560,1440]:null;if(!canvas)return null;const fit=Math.min(monitor.width/canvas[0],monitor.height/canvas[1]),r=seat.rect;return{...seat,coordinate_space:'screen-physical-px',fit,rect:{x:monitor.x+r.x*fit,y:monitor.y+r.y*fit,width:r.width*fit,height:r.height*fit},port:{...seat.port,x:monitor.x+seat.port.x*fit,y:monitor.y+seat.port.y*fit},collar:{...seat.collar,x:monitor.x+seat.collar.x*fit,y:monitor.y+seat.collar.y*fit}};}
function summaryText(value){if(!value||value.stale===true||value.fresh===false)return 'Data unavailable or stale — open details';if(typeof value.observedAt!=='number'||!Number.isFinite(value.observedAt)||Date.now()-value.observedAt>15000||value.observedAt>Date.now()+5000)return 'Data unavailable or stale — open details';return String(value.text||'Open details').slice(0,500)}
const api={MODES,COLORS,grain,seatFor,toPhysical,summaryText};if(!env?.document)return api;
function pageSnapshot(data){const s=data?.sections||data||{},parts=[];const add=(label,v)=>{if(typeof v==='number'&&Number.isFinite(v))parts.push(label+' '+v)};
 if(page==='cluster'){if(Array.isArray(s.cluster?.nodes))add('Hosts',s.cluster.nodes.length);if(Array.isArray(s.cluster?.services))add('Services',s.cluster.services.length)}
 else if(['media','plex','plex-classic'].includes(page)){add('Streams',s.plex?.activity?.streams);add('Merged',s.lanes?.lineage?.merged_6h)}
 else if(['studio','core','lanes','lanes-forge','priority','strip','central','gamebar'].includes(page)){if(Array.isArray(s.harmony?.running))add('Running',s.harmony.running.length);if(Array.isArray(s.lanes?.door?.queue))add('Queue',s.lanes.door.queue.length)}
 else if(page==='devices'){add('Deck page',s.deck?.page);if(typeof s.pad?.profile==='string')parts.push('Profile '+s.pad.profile.slice(0,80))}
 return parts.length?'Page snapshot · '+parts.join(' · '):'Open details';}
const doc=env.document,script=doc.currentScript,base=new URL('panel-material/',script?.src||env.location.href),page=(script?.dataset.panel||env.location.pathname.split('/').pop().replace('.html','')).replace(/[^a-z0-9-]/g,'');
const images=new Map(),cache=new Map();let pixels=0,revision=0,disposed=false,mode='deployed',savedFocus=null,signal=null,signalError=null,unsubBus=null,summary=null,anchorDocument=null;
function invalidate(){env.ApertureUI?.invalidate?.('all')}
function image(name){if(images.has(name))return images.get(name);const im=new Image();im.onload=()=>{cache.clear();pixels=0;api.revision=++revision;invalidate()};im.src=new URL(name,base).href;images.set(name,im);return im}
for(const layer of ['l4-glass','l6-finish'])image('slices/atlas12-frame-'+layer+'-smooth@1x.png');
function nine(ctx,im,x,y,w,h){if(!im.complete||!im.naturalWidth)return false;const k=24,dx=Math.min(k,w/3),dy=Math.min(k,h/3),sx=[0,k,im.naturalWidth-k,im.naturalWidth],sy=[0,k,im.naturalHeight-k,im.naturalHeight],xx=[x,x+dx,x+w-dx,x+w],yy=[y,y+dy,y+h-dy,y+h];for(let j=0;j<3;j++)for(let i=0;i<3;i++)ctx.drawImage(im,sx[i],sy[j],sx[i+1]-sx[i],sy[j+1]-sy[j],xx[i],yy[j],xx[i+1]-xx[i],yy[j+1]-yy[j]);return true}
function texture(w,h){w=Math.ceil(w);h=Math.ceil(h);if(!(w>0&&h>0)||w*h>16777216)return null;const key=w+'x'+h;let item=cache.get(key);if(item)return item;const c=doc.createElement('canvas');c.width=w;c.height=h;const x=c.getContext('2d');x.fillStyle='rgba(18,14,34,.96)';x.fillRect(0,0,w,h);for(const layer of ['l4-glass','l6-finish'])nine(x,image('slices/atlas12-frame-'+layer+'-smooth@1x.png'),0,0,w,h);cache.set(key,c);pixels+=w*h;while(cache.size>48||pixels>16777216){const key=cache.keys().next().value,t=cache.get(key);pixels-=t.width*t.height;cache.delete(key)}return c}
function paint(ctx,rect,path){const {x,y,w,h}=rect;if(![x,y,w,h].every(Number.isFinite)||w<=0||h<=0)return false;ctx.save();if(path)ctx.clip(path);else{ctx.beginPath();ctx.roundRect(x,y,w,h,Math.min(20,w/2,h/2));ctx.clip()}const t=texture(w,h);if(t)ctx.drawImage(t,x,y,w,h);else{ctx.fillStyle='rgba(18,14,34,.96)';ctx.fillRect(x,y,w,h)}ctx.restore();return true}
// Canonical widget material provider. Frame-only drawing preserves existing content/hit geometry.
const widgetMounts=new WeakMap(),widgetHosts=new Set(),widgetPending=new Map();let nativeWidgetPresenter=null;
function paintWidgetFrame(ctx,rect,options={}){
 const {x,y,width:w,height:h}=rect;if(![x,y,w,h].every(Number.isFinite)||w<100||h<26)throw Error('Invalid widget frame bounds');
 ctx.save();const ring=new Path2D();ring.roundRect(x,y,w,h,Math.min(20,w/2,h/2));ring.roundRect(x+2,y+2,w-4,h-4,Math.min(18,(w-4)/2,(h-4)/2));ctx.clip(ring,'evenodd');
 ctx.fillStyle=COLORS.case;ctx.fillRect(x,y,w,h);nine(ctx,image('slices/atlas12-frame-l1-case-smooth@1x.png'),x,y,w,h);nine(ctx,image('slices/atlas12-frame-l6-finish-smooth@1x.png'),x,y,w,h);ctx.restore();return true;
}
function mountWidgetFrame(host,options={}){
 if(!host?.ownerDocument)throw Error('Widget host required');let record=widgetMounts.get(host);if(record)return record;
 const position=host.style.position,isolation=host.style.isolation;host.style.position=position||'relative';host.style.isolation='isolate';host.classList.add('axis-widget-host');
 const layer=doc.createElement('div');layer.className='axis-widget-material';layer.setAttribute('aria-hidden','true');host.append(layer);let done=false;
 record={ensure(){if(!done&&host.isConnected&&layer.parentElement!==host)host.append(layer);},dispose(){if(done)return;done=true;layer.remove();host.classList.remove('axis-widget-host');host.style.position=position;host.style.isolation=isolation;widgetMounts.delete(host);widgetHosts.delete(host);}};widgetMounts.set(host,record);widgetHosts.add(host);return record;
}
function presentWidgetSignal(scope,payload){
 if(!['widget:studio','widget:cluster','widget:services'].includes(scope))return;
 if(payload!==null&&(!payload||payload.scopeKind!=='widget'||payload.telemetryIsNotWork!==true))return;
 if(payload===null)widgetPending.delete(scope);else widgetPending.set(scope,payload);
 api.presentWidgetSignal?.(scope,payload);nativeWidgetPresenter?.(scope,payload);
 env.dispatchEvent(new CustomEvent('aperture:widget-scoped-signal',{detail:{scope,payload,alwaysVisible:true}}));
}
const widgetFrameProvider=Object.freeze({mountFrame:mountWidgetFrame,paintCanvas:paintWidgetFrame,presentScopedSignal:presentWidgetSignal});
api.widgetFrameProvider=widgetFrameProvider;api.installWidgetSignalPresenter=fn=>{if(fn!==null&&typeof fn!=='function')throw Error('Signal presenter callback required');nativeWidgetPresenter=fn;for(const [scope,payload]of widgetPending)fn?.(scope,payload);return()=>{if(nativeWidgetPresenter===fn)nativeWidgetPresenter=null;}};
env.AperturePanelFrame=widgetFrameProvider;env.ApertureWidgetAxisFrame?.install(widgetFrameProvider);env.dispatchEvent(new CustomEvent('aperture:panel-frame-ready',{detail:widgetFrameProvider}));
function surfacePrimitive(p){if(p.k!=='r'||!p.f||p.w<80||p.h<40)return false;const color=String(p.f).toLowerCase();return /^#[0123][0-9a-f]{5}$/.test(color)||/^rgba?\((?:[0-4]?\d),/.test(color)}
api.paint=paint;api.surfacePrimitive=surfacePrimitive;
function boot(){
 const html=doc.documentElement;html.dataset.axisPanel=page;html.classList.add('axis-panel');
 // Embedded detail pages inherit their outer panel's controls and visibility; do not duplicate chrome.
 if(env.top!==env){html.dataset.panelMode='deployed';api.setMode=()=>{};api.setProvider=()=>{};api.refresh=()=>{};api.stats=()=>({page,mode:'deployed',embedded:true,signals:0});api.destroy=()=>{disposed=true;cache.clear();images.clear();html.classList.remove('axis-panel');delete html.dataset.panelMode;delete html.dataset.axisPanel};return;}
 const shell=doc.createElement('div');shell.className='axis-shell';shell.setAttribute('aria-hidden','true');doc.body.append(shell);
 const resize=new ResizeObserver(()=>{const span=Math.max(shell.offsetWidth,shell.offsetHeight),z=Math.min(237,span*.28),stops=Array.from({length:33},(_,i)=>'rgba(0,0,0,'+grain(span,z*i/32).toFixed(5)+') '+(i/32*100)+'%').join(',');shell.style.setProperty('--axis-grain-zero',z+'px');shell.style.setProperty('--axis-grain-mask','linear-gradient(to right,'+stops+')')});resize.observe(shell);
 const chrome=doc.createElement('div');chrome.className='axis-chrome';
 const title=doc.createElement('span');title.className='axis-title';title.textContent=doc.title||page;
 const select=doc.createElement('select');select.className='axis-mode';select.setAttribute('aria-label','Panel mode');for(const v of MODES){const op=doc.createElement('option');op.value=v;op.textContent=v[0].toUpperCase()+v.slice(1);select.append(op)}
 const pocket=doc.createElement('div');pocket.className='axis-pocket';pocket.setAttribute('aria-hidden','true');
 const glance=doc.createElement('p');glance.className='axis-glance';glance.textContent='Open details';
 chrome.append(title,pocket,select,glance);doc.body.append(chrome);
 const overlay=doc.createElement('div');overlay.className='axis-signals';overlay.setAttribute('aria-hidden','true');doc.body.append(overlay);
 // Signal overlay is a sibling, so Hide, Peek, quiet and game state cannot suppress agent routes.
 import(new URL('skin/signals.mjs',base).href).then(m=>{if(!disposed){signal=m.createSignals(overlay,{root:new URL('signals/',base).href});for(const [scope,payload]of widgetPending)api.presentWidgetSignal?.(scope,payload)}}).catch(e=>{signalError=String(e)});
 function contentRoots(){return [...doc.body.children].filter(e=>!e.matches('.axis-shell,.axis-chrome,.axis-signals,script,style,link'))}
 const inertBefore=new Map();
 function setMode(next){if(!MODES.includes(next))throw Error('Unknown panel mode');const stowed=next==='hide'||next==='peek';if(stowed&&!['hide','peek'].includes(mode))savedFocus=doc.activeElement;
  mode=next;html.dataset.panelMode=next;select.value=next;for(const el of contentRoots()){if(stowed){if(!inertBefore.has(el))inertBefore.set(el,el.inert);el.inert=true}else if(inertBefore.has(el)){el.inert=inertBefore.get(el);inertBefore.delete(el)}}
  refresh();chrome.setAttribute('aria-expanded',String(!stowed));if(!disposed){if(anchorDocument)attach(anchorDocument);doc.dispatchEvent(new CustomEvent('aperture:panel-mode-changed',{detail:{page,mode,seat:api.seat||null}}));invalidate()}if(!stowed&&savedFocus?.isConnected){savedFocus.focus?.();savedFocus=null}}
 let provider=null;function refresh(){if(mode!=='peek')return;let text=summary?summaryText(summary):'Open details';if(!summary&&provider)try{text=pageSnapshot(provider())}catch(e){}if(glance.textContent!==text)glance.textContent=text;}
 api.setProvider=fn=>{provider=typeof fn==='function'?fn:null;refresh()};api.refresh=refresh;
 const mutations=new MutationObserver(records=>{for(const host of widgetHosts)widgetMounts.get(host)?.ensure();if(records.some(r=>!r.target.closest?.('.axis-chrome,.axis-signals,.ap-frame-signal,.ap-frame-summary,.axis-widget-material')))refresh()});mutations.observe(doc.body,{childList:true,subtree:true,characterData:true});
 select.addEventListener('change',()=>setMode(select.value));
 function onMode(e){if(!e.detail?.page||e.detail.page===page)setMode(e.detail.mode)}
 function onSummary(e){if(e.detail?.page&&e.detail.page!==page)return;summary=e.detail;glance.textContent=summaryText(summary)}
 function onSignal(e){const v=e.detail;if(!v||v.demo||v.page!==page||typeof v.observedAt!=='number'||Math.abs(Date.now()-v.observedAt)>15000||v.stale)return;if(v.level==='still'){signal?.clear();return}if(!['event','flow'].includes(v.level))return;
  const r=pocket.getBoundingClientRect(),points=Array.isArray(v.points)?v.points:[[Math.max(0,r.left-56),r.top+r.height/2],[r.left+r.width/2,r.top+r.height/2]];
  try{const accepted=signal?.event({id:v.id,family:v.family,points,kind:v.level,duration:v.duration,mask:v.mask,expires:v.expiresAt||v.observedAt+15000});if(accepted===false)doc.dispatchEvent(new CustomEvent('aperture:panel-signal-cap',{detail:{page,id:v.id,coalesce:'streak'}}))}catch(e){signalError=String(e)}}
 const widgetFamilies=new Map([['#B77CFF','lumina'],['#FD965D','claude'],['#CDD3E5','chatgpt']]);
 api.presentWidgetSignal=(scope,payload)=>{
  const prefix='widget/'+scope+'/';for(const family of widgetFamilies.values())signal?.stop(prefix+family);
  const plan=payload?.plan;if(!plan||!['working','verifying','waiting','queued','paused','failed','completed','cancelled'].includes(plan.state))return;
  const families=new Set([plan.color,...(plan.marks||[]).map(m=>m?.color)].map(c=>widgetFamilies.get(String(c).toUpperCase())).filter(Boolean));
  const r=pocket.getBoundingClientRect(),points=[[Math.max(0,r.left-56),r.top+r.height/2],[r.left+r.width/2,r.top+r.height/2]];
  for(const family of families)signal?.event({id:prefix+family,family,points,kind:['working','verifying'].includes(plan.state)?'flow':'event',duration:1500,expires:Date.now()+15000});
 };
 function attach(document){anchorDocument=document;const q=new URLSearchParams(env.location.search),s=seatFor(document,q.get('panel-seat')||page,mode,q.get('panel-role'));if(!s)return false;shell.dataset.attached=String(s.attachment||s.port?.part||'seat');api.seat=s;
  // Physical-screen coordinates are for the native host, never used as CSS viewport coordinates.
  if(s.coordinate_space==='client-css-px'){Object.assign(shell.style,{left:s.rect.x+'px',top:s.rect.y+'px',width:s.rect.width+'px',height:s.rect.height+'px',right:'auto',bottom:'auto'});}
  env.dispatchEvent(new CustomEvent('aperture:panel-seat-request',{detail:s}));return true}
 function onAnchors(e){attach(e.detail)}
 function onKeys(e){if(e.altKey&&e.shiftKey&&e.code==='KeyP'){select.focus();e.preventDefault()}else if(e.key==='Escape'&&doc.activeElement===select){setMode(MODES[Math.max(0,MODES.indexOf(mode)-1)]);e.preventDefault()}}
 env.addEventListener('aperture:panel-mode',onMode);env.addEventListener('aperture:panel-summary',onSummary);env.addEventListener('aperture:panel-signal',onSignal);env.addEventListener('aperture:panel-anchors',onAnchors);doc.addEventListener('keydown',onKeys);
 const bindings={studio:['lane->harmony','harmony->lane','lane->review','chord->pvf1','pvf1->chord','lineage->lane','terminus->lane'],core:['conductor->runner','runner->conductor','door->builder','builder->door'],cluster:['tdarr->cluster','plex->cluster','transfer->cluster','announce->cluster'],media:['plex->cluster'],plex:['plex->cluster'],'plex-classic':['plex->cluster'],lanes:['lane->harmony','harmony->lane','lane->review','terminus->lane','lineage->lane'],'lanes-forge':['lane->harmony','harmony->lane'],forge:['door->builder','builder->door']};
 function busSignal(envelope){const v=envelope?.value||envelope;if(!v?.phase||!Number.isFinite(v.ts)||Math.abs(Date.now()-v.ts)>15000||v.demo||!(bindings[page]||[]).includes(v.route))return;const id=v.route+':'+v.corr;if(v.phase==='flow_stop'){signal?.stop(id);return}if(!['event','flow_start','flow_tick'].includes(v.phase))return;if(v.phase==='flow_tick')signal?.stop(id);onSignal({detail:{page,id,family:v.initiator,level:v.phase==='event'?'event':'flow',observedAt:v.ts,expiresAt:v.ts+15000,mask:v.rate>3?'streak':'blip'}})}
 function connect(bus){unsubBus?.();if(bus?.on){const off=bus.on('panel',v=>{if(v?.summary)onSummary({detail:v.summary});if(v?.signal)onSignal({detail:v.signal});if(v?.anchors)attach(v.anchors)}),offSignal=bus.on('signal',busSignal);unsubBus=()=>{if(typeof off==='function')off();if(typeof offSignal==='function')offSignal()}}}
 function onBus(e){connect(e.detail?.bus||e.detail)}env.addEventListener('aperture:bus-ready',onBus);if(env.ApertureBus)connect(env.ApertureBus);
 api.setMode=setMode;api.attachAnchors=attach;api.stats=()=>({page,mode,cacheEntries:cache.size,cachePixels:pixels,signals:signal?.count||0,signalError,seat:api.seat||null});
 let disconnectHost=null;
 api.installHostBridge=host=>{disconnectHost?.();if(typeof host?.place!=='function'||typeof host?.monitorFor!=='function'||typeof host?.seated!=='function')throw Error('Host bridge requires place, monitorFor and seated delegates');
  const forward=e=>{const s=e?.detail?.coordinate_space?e.detail:api.seat;if(!s)return;const physical=s.coordinate_space==='monitor-local-px@1x'?toPhysical(s,host.monitorFor(s.role)):s.coordinate_space==='screen-physical-px'?s:null;if(!physical)return;if(s.visible===false||host.seated(s)===true)host.place({page,...physical,reducedMotion:env.matchMedia('(prefers-reduced-motion:reduce)').matches})};
  env.addEventListener('aperture:panel-seat-request',forward);env.addEventListener('aperture:material-seated',forward);disconnectHost=()=>{env.removeEventListener('aperture:panel-seat-request',forward);env.removeEventListener('aperture:material-seated',forward)};if(api.seat)forward({detail:api.seat});return disconnectHost;};
 function onRender(e){html.dataset.axisRender=e.detail.state}env.addEventListener('aperture:render-state',onRender);html.dataset.axisRender=env.ApertureUI?.bus?.state||'active';
 api.destroy=()=>{disposed=true;for(const host of [...widgetHosts])widgetMounts.get(host)?.dispose();widgetPending.clear();nativeWidgetPresenter=null;disconnectHost?.();setMode('deployed');mutations.disconnect();resize.disconnect();unsubBus?.();signal?.destroy();for(const [name,fn] of [['aperture:panel-mode',onMode],['aperture:panel-summary',onSummary],['aperture:panel-signal',onSignal],['aperture:panel-anchors',onAnchors],['aperture:bus-ready',onBus],['aperture:render-state',onRender]])env.removeEventListener(name,fn);doc.removeEventListener('keydown',onKeys);shell.remove();chrome.remove();overlay.remove();cache.clear();images.clear();html.classList.remove('axis-panel');delete html.dataset.panelMode;delete html.dataset.axisPanel;delete html.dataset.axisRender;};
 const requested=new URLSearchParams(env.location.search).get('panel-mode');setMode(MODES.includes(requested)?requested:'deployed');
 env.fetch(new URL('panel-anchors.json',base).href).then(r=>r.ok?r.json():null).then(d=>{if(!disposed&&d)attach(d)}).catch(()=>{}); // one static geometry resource, never a polling loop
}
if(doc.readyState==='loading')doc.addEventListener('DOMContentLoaded',boot,{once:true});else boot();return api;
});
