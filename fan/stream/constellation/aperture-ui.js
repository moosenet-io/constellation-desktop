/* Aperture visual kit v1. No data fetches, commands or synthetic telemetry. */
(function(root,factory){if(typeof module==='object'&&module.exports)module.exports=factory();else root.ApertureUI=factory(root);})(typeof window==='undefined'?globalThis:window,function(env){
'use strict';
const spacing=Object.freeze({xxs:2,xs:4,gap:6,sm:8,md:12,panel:16,lg:24,xl:32,safe:48});
const radius=Object.freeze({small:4,icon:6,well:8,control:12,card:16,panel:20,bar:22,pill:999});
const motion=Object.freeze({hover:80,fast:120,open:180,close:160,wedge:250,array:320,dockSide:180,dockHeight:120,dockClock:180});
const curves=Object.freeze({out:[.2,.8,.2,1],card:[.22,1,.36,1],close:[.4,0,.2,1]});
const tiers=Object.freeze({high:{fps:60,glow:true,blur:true,gradient:true},balanced:{fps:30,glow:false,blur:false,gradient:false},low:{fps:15,glow:false,blur:false,gradient:false}});
const order=['low','balanced','high'];const valid=v=>order.includes(v)?v:'high';
function controller(requested='high'){let req=valid(requested),current=req,game=false,bad=0,good=0,last=-Infinity;let listeners=[];
 function cap(){return Math.min(order.indexOf(req),game?1:2)}
 function change(v,reason){v=order[Math.min(order.indexOf(v),cap())];if(v===current)return;current=v;last=-Infinity;bad=good=0;listeners.forEach(fn=>fn({quality:current,reason}));}
 return {get quality(){return current},get effects(){return tiers[current]},get requested(){return req},onChange(fn){listeners.push(fn)},setRequested(v){req=valid(v);change(req,'setting')},setGameRunning(v){game=v===true;change(order[Math.min(order.indexOf(current),cap())],'game')},due(now){return Number.isFinite(now)&&now-last>=1000/tiers[current].fps-.5},painted(now){last=now},sample(paintMs,frameMs,active){if(!active||!Number.isFinite(paintMs)||paintMs<0)return;let budget=1000/tiers[current].fps,late=Number.isFinite(frameMs)&&frameMs>budget*1.35&&frameMs<budget*4,slow=paintMs>budget*.65||late;if(slow){bad++;good=0}else{good++;bad=Math.max(0,bad-1)}if(bad>=24&&current!=='low')change(order[order.indexOf(current)-1],'frame-cost');else if(good>=180&&order.indexOf(current)<cap())change(order[order.indexOf(current)+1],'recovered')},snapshot(){return {quality:current,requested:req,gameRunning:game,fps:tiers[current].fps}}};}
function strokeWidth(ctx,logical=1){let m=ctx.getTransform(),s=Math.hypot(m.a,m.b)||1;return Math.max(1,Math.round(logical*s))/s;}
function snap(value,scale=1,width=1){if(!Number.isFinite(value)||!(scale>0))return value;let w=Math.max(1,Math.round(width*scale));return (Math.round(value*scale)+(w%2?.5:0))/scale;}
function ellipsis(ctx,value,width){let s=String(value??'—');if(ctx.measureText(s).width<=width)return s;let lo=0,hi=s.length;while(lo<hi){let m=Math.ceil((lo+hi)/2);if(ctx.measureText(s.slice(0,m)+'…').width<=width)lo=m;else hi=m-1}return lo?s.slice(0,lo)+'…':'';}
/* cb 2026-12-11 19:50 (operator 19:39 "corners not rounded ... each edge finished"): round only real corners. Arc-sampled
   outlines have many short segments; capping a fillet by its neighbouring segment made every arc/line junction sharp.
   Corners are vertices that turn >= 18 deg; each gets a fillet of up to r, capped at 45% of the run to the next corner. */
function roundPoly(pts,r=14,P=(typeof Path2D==='function'?new Path2D():null)){const p=[];for(const q of pts||[]){const l=p[p.length-1];if(!l||Math.hypot(q[0]-l[0],q[1]-l[1])>.01)p.push(q)}
 if(p.length>2&&Math.hypot(p[0][0]-p[p.length-1][0],p[0][1]-p[p.length-1][1])<.01)p.pop();const n=p.length;if(!P||n<3){if(P&&n){P.moveTo(p[0][0],p[0][1]);for(let i=1;i<n;i++)P.lineTo(p[i][0],p[i][1]);P.closePath()}return P}
 const at=i=>p[(i%n+n)%n],L=[0];for(let i=1;i<=n;i++)L[i]=L[i-1]+Math.hypot(at(i)[0]-at(i-1)[0],at(i)[1]-at(i-1)[1]);const tot=L[n];
 const S=[];for(let i=0;i<n;i++){const a=at(i-1),b=at(i),c=at(i+1),v1=[b[0]-a[0],b[1]-a[1]],v2=[c[0]-b[0],c[1]-b[1]],m=Math.hypot(...v1)*Math.hypot(...v2);if(!m)continue;const cs=Math.max(-1,Math.min(1,(v1[0]*v2[0]+v1[1]*v2[1])/m));if(Math.acos(cs)>=.314)S.push(i)}
 if(!S.length){P.moveTo(p[0][0],p[0][1]);for(let i=1;i<n;i++)P.lineTo(p[i][0],p[i][1]);P.closePath();return P}
 const m=S.length,D=S.map((i,k)=>{const gp=k?L[i]-L[S[k-1]]:L[i]+tot-L[S[m-1]],gn=k<m-1?L[S[k+1]]-L[i]:L[S[0]]+tot-L[i];return Math.min(r,.45*(m===1?tot:gp),.45*(m===1?tot:gn))});
 const pt=s=>{s=((s%tot)+tot)%tot;let lo=0,hi=n;while(hi-lo>1){const md=(lo+hi)>>1;if(L[md]<=s)lo=md;else hi=md}const a=at(lo),b=at(lo+1),u=(L[lo+1]-L[lo])?(s-L[lo])/(L[lo+1]-L[lo]):0;return[a[0]+(b[0]-a[0])*u,a[1]+(b[1]-a[1])*u]};
 const k0=.5523;let cur=L[S[0]]+D[0],st=pt(cur);P.moveTo(st[0],st[1]);
 for(let k=1;k<=m;k++){const idx=S[k%m],c=L[idx]+(k===m?tot:0),d=D[k%m];
  for(let j=0;j<=2*n;j++){const sj=L[j%n]+Math.floor(j/n)*tot;if(sj>cur+1e-6&&sj<c-d-1e-6){const q=at(j);P.lineTo(q[0],q[1])}}
  const a=pt(c-d),b=at(idx),e=pt(c+d);P.lineTo(a[0],a[1]);P.bezierCurveTo(a[0]+(b[0]-a[0])*k0,a[1]+(b[1]-a[1])*k0,e[0]+(b[0]-e[0])*k0,e[1]+(b[1]-e[1])*k0,e[0],e[1]);cur=c+d}
 P.closePath();return P}
/* PERF-DRAW scheduler. No polling, host commands, or inferred game state. */
function createScheduler(host,qualityCap=()=>60){
 const clients=new Set(),once=new Map(),dirty=new Set(),layers=new Map();
 let state=host?.ApertureIdle?.state??'active',pending=0,timer=0,last=-Infinity,serial=0,frames=0,paintMs=0,disposed=false,painting=false,externalBus=null,unsubscribeBus=null;
 const now=()=>host?.performance?.now()??0;
 const hidden=()=>!!host?.document?.hidden||host?.ApertureIdle?.paused()===true;
 const caps={'active':60,'idle':15,'gaming-revealed':30,'gaming-parked':15,'asleep':0};
 const fps=()=>{const supplied=host?.ApertureBurndown?.fps?.(state,externalBus?.mode??'auto',host?.location?.pathname??'');return Math.min(caps[state]??60,qualityCap(),Number.isFinite(supplied)&&supplied>=0?supplied:60)};
 const raf=fn=>host?.requestAnimationFrame(fn);
 function stop(){if(pending)host.cancelAnimationFrame(pending);if(timer)host.clearTimeout(timer);pending=timer=0}
 function wake(){if(disposed||hidden()||!fps()||pending||timer||(!dirty.size&&!once.size))return;
  const wait=1000/fps()-(now()-last);if(wait>1)timer=host.setTimeout(()=>{timer=0;wake()},wait);else pending=raf(tick)||0;
 }
 function tick(t){pending=0;if(hidden()||!fps())return;last=t;const regions=[...dirty];dirty.clear();const jobs=[...once.values()];once.clear();const start=now();
  // A callback requests another frame only for an actual finite animation.
  // Updates arriving during paint are retained for the following frame.
  painting=true;try{for(const fn of regions.length?[...clients]:[])if(fn(t,regions)===true&&(state==='active'||state==='gaming-revealed'))dirty.add('animation');
  for(const fn of jobs)fn(t);}finally{painting=false;frames++;paintMs+=Math.max(0,now()-start);wake()}
 }
 function invalidate(region='all'){if(region==='all'){dirty.clear();dirty.add('all')}else if(!dirty.has('all'))dirty.add(region);wake()}
 function requestFrame(fn){const id=++serial;once.set(id,fn);wake();return id}
 function cancelFrame(id){once.delete(id);if(!once.size&&!dirty.size)stop()}
 function onFrame(fn){clients.add(fn);invalidate();return()=>clients.delete(fn)}
 function setState(value){if(!Object.hasOwn(caps,value))return;const changed=state!==value;state=value;if(changed){stop();last=-Infinity;invalidate();if(host?.CustomEvent)host.dispatchEvent(new host.CustomEvent('aperture:render-state',{detail:{state}}))}}
 function visibility(){stop();last=-Infinity;if(!hidden())invalidate()}
 host?.document?.addEventListener('visibilitychange',visibility);
 const idleUnsubscribe=host?.ApertureIdle?.onState(value=>{setState(value);visibility()});
 const stateEvent=e=>setState(e.detail?.state??e.detail?.performance?.state);
 host?.addEventListener('aperture:state',stateEvent);
 host?.addEventListener('aperture:perf-state',stateEvent);
 // PERF-BUS may expose state through its own client; its event adapter calls
 // setState. The bus facade is writable through this validated setter.
 const bus={get state(){return state},set state(v){setState(v)},get mode(){return externalBus?.mode??'auto'},get connected(){return externalBus?.connected===true},
  on(...args){return externalBus?.on(...args)??(()=>{})},get(...args){return externalBus?.get(...args)},fetch(...args){return externalBus?externalBus.fetch(...args):host.fetch(...args)}};
 function connectBus(client){if(!client||client===bus||typeof client.on!=='function')return false;if(unsubscribeBus)unsubscribeBus();externalBus=client;host?.ApertureIdle?.acceptState(client.state);setState(client.state);unsubscribeBus=client.on('state',value=>{const next=typeof value==='string'?value:value?.state;host?.ApertureIdle?.acceptState(next);setState(next)});return true}
 const readyEvent=e=>connectBus(e.detail?.bus??e.detail);
 host?.addEventListener('aperture:bus-ready',readyEvent);if(host?.ApertureBus?.on)connectBus(host.ApertureBus);
 function layer(ctx,key,bounds,paint){let item=layers.get(key);const [x,y,w,h]=bounds,m=ctx.getTransform(),scale=Math.min(3,Math.max(1,Math.hypot(m.a,m.b)));
  const signature=[...bounds,scale].join(':');if(!item||item.signature!==signature){const cv=host.document.createElement('canvas');cv.width=Math.ceil(w*scale);cv.height=Math.ceil(h*scale);const c=cv.getContext('2d');c.setTransform(scale,0,0,scale,-x*scale,-y*scale);paint(c);item={cv,signature};layers.delete(key);layers.set(key,item);const pixels=()=>[...layers.values()].reduce((n,v)=>n+v.cv.width*v.cv.height,0);while(layers.size>48||pixels()>16777216)layers.delete(layers.keys().next().value)}
  ctx.drawImage(item.cv,x,y,w,h);
 }
 return {bus,connectBus,setState,invalidate,markDirty(){if(!painting||state==='active'||state==='gaming-revealed')invalidate();return true},onFrame,requestFrame,cancelFrame,layer,
  renderStats(){return{frames,paintMs,state,pending:!!(pending||timer),clients:clients.size,layers:layers.size}},
  dispose(){disposed=true;stop();if(idleUnsubscribe)idleUnsubscribe();if(unsubscribeBus)unsubscribeBus();clients.clear();once.clear();layers.clear();host?.document?.removeEventListener('visibilitychange',visibility);host?.removeEventListener('aperture:state',stateEvent);host?.removeEventListener('aperture:perf-state',stateEvent);host?.removeEventListener('aperture:bus-ready',readyEvent)}};
}

const q=controller(env?new URLSearchParams(env.location.search).get('quality'):'high');
const render=createScheduler(env,()=>q.effects.fps);
const api={createScheduler,...render,spacing,radius,motion,curves,tiers,controller,strokeWidth,snap,ellipsis,roundPoly,get quality(){return q.quality},get effects(){return q.effects},due:q.due,painted:q.painted,sample:q.sample,setGameRunning:q.setGameRunning,setRequested:q.setRequested,snapshot:q.snapshot,material(build,flat){return q.effects.gradient?build():flat}};
if(env&&env.document){const doc=env.document;function sync(info){doc.documentElement.dataset.quality=q.quality;env.dispatchEvent(new CustomEvent('aperture:quality-changed',{detail:info||q.snapshot()}));}q.onChange(info=>{sync(info);render.invalidate()});sync();env.addEventListener('aperture:quality',e=>{if(e.detail?.quality)q.setRequested(e.detail.quality);if(typeof e.detail?.gameRunning==='boolean')q.setGameRunning(e.detail.gameRunning)});
 doc.addEventListener('pointerover',e=>{let el=e.target.closest?.('[data-full-text],.ap2 .nm,.ap2 .sb,.ap2 .tl b,.wsp .wh span,button');if(el&&(!el.hasAttribute('title')||el.dataset.apAutoTitle===el.title)){let t=el.getAttribute('data-full-text')||el.textContent.trim();if(t){el.title=t;el.dataset.apAutoTitle=t;}}},{passive:true});}
return Object.freeze(api);
});
