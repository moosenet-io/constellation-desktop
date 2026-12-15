/* PERF-BURNDOWN: host-owned state, bounded data rates, confirmed motion only. */
(function(root,factory){if(typeof module==='object'&&module.exports)module.exports=factory;else {const api=factory(root);root.ApertureBurndown=api;root.fetch=api.fetch;}})(typeof window==='undefined'?globalThis:window,function(env){
'use strict';
env=env||{};
const nativeFetch=env.fetch?.bind(env);
const states=['active','idle','gaming-parked','gaming-revealed','asleep'];
const modes=['auto','full','balanced','saver'];
const cache=new Map(), jobs=new Set();let previous='',lastPaint=-Infinity;
const clock=env.now||(()=>Date.now());
function context(){const b=env.ApertureUI?.bus;return {state:states.includes(b?.state)?b.state:'active',mode:modes.includes(b?.mode)?b.mode:'auto',connected:b?.connected===true,page:(env.location?.pathname||'').split('/').pop()};}
function source(url){const p=String(url).split('?')[0];if(/dock-reveal\.json$/.test(p))return 'reveal';if(/studio|links|apps\.json|tray\.json|steam|launcher|geo\//.test(p))return 'slow';if(/lanes|harmony|node\/menu|constellation\.json|build/.test(p))return 'work';return 'status';}
function rate(kind,state='active',mode='auto',page='',activeContent=false){
 if(state==='asleep')return kind==='reveal'?100:Infinity;
 const override=env.ApertureUI?.performancePolicy?.(state,page);if(kind!=='reveal'&&kind!=='slow'&&override?.dataMs!=null)return override.dataMs;
 if(kind==='reveal')return 100;
 if(kind==='slow'||/studio\.html$/.test(page))return 60000;
 if(/gamebar/.test(page)&&state.startsWith('gaming'))return activeContent?5000:30000;
 let s=state;
 // Side panels retain the balanced gaming tier, never the parked draw blackout.
 const side=/cluster|core|controls|devices|forge|strip|plex|studio|portrait/.test(page);
 if(mode==='full'&&!state.startsWith('gaming'))s='active';
 let ms=(kind==='work'?[1000,5000,15000,2000]:[2000,10000,15000,2000])[states.indexOf(s)]||2000;
 if(mode==='balanced'||side&&state.startsWith('gaming'))ms=Math.max(ms,2000);
 if(mode==='saver')ms=Math.max(ms,15000);
 return ms;
}
function fps(state='active',mode='auto',page=''){
 if(state==='asleep')return 0;
 if(state==='gaming-parked'&&!/cluster|core|controls|devices|forge|strip|plex|studio|portrait|gamebar/.test(page))return 0;
 if(mode==='saver')return 10;
 if(state.startsWith('gaming'))return 10;
 if(mode==='balanced'||state==='idle')return 15;
 return 60;
}
function interpolate(current,confirmed,dt,tau=3500){
 if(!Number.isFinite(confirmed))return Number.isFinite(current)?current:0;
 if(!Number.isFinite(current)||confirmed<current)return confirmed;
 const k=1-Math.exp(-Math.max(0,Number.isFinite(dt)?dt:0)/Math.max(1,tau));
 return Math.min(confirmed,Math.max(current,current+(confirmed-current)*k));
}
function active(value){const s=value?.sections||value||{};return !!(s.msfs?.connected||s.msfs?.flight_active||s.games?.msfs?.running||s.build?.active||s.builder?.state==='building'||s.state==='building'||s.tdarr?.transcoding||s.lanes?.running?.length||s.plex?.sessions?.some(x=>x.transcoding)||s.items?.some(x=>/^Job:\s*(?!none\b)[^|\s]/i.test(x.title||''))||/Transcod/i.test(s.tooltip||''));}
let hasContent=false;const content=new Map();
function observe(key,value){content.set(key,active(value));hasContent=[...content.values()].some(Boolean);}
function dataRate(kind,c){const ms=rate(kind,c.state,c.mode,c.page,hasContent);return c.connected||kind==='reveal'?ms:Math.max(ms,/gamebar/.test(c.page)?5000:c.state==='active'?2000:10000);}
function sync(){const c=context(),key=c.state+':'+c.mode+':'+c.connected;if(key!==previous){
 for(const entry of cache.values()){const next=dataRate(entry.kind,c);if(next<entry.period)entry.at=-Infinity;entry.period=next;}
 for(const job of jobs)job.wake();previous=key;
 }return c;}
async function get(input,options={}){
 const raw=typeof input==='string'?input:input?.url;
 const native=nativeFetch;if(!native)throw Error('fetch unavailable');
 const url=new URL(raw,env.location?.href||'http://127.0.0.1:4220/');
 const method=String(options.method||input?.method||'GET').toUpperCase();
 const local=new URL(env.location?.href||'http://127.0.0.1:4220/');
 if(method!=='GET'||url.search||url.origin!==local.origin||url.pathname.includes('/sample/')||(!url.pathname.endsWith('.json')&&!url.pathname.endsWith('/node/menu'))||url.pathname.includes('/geo/'))return native(input,options);
 const c=sync(),kind=source(url.pathname),period=dataRate(kind,c),key=url.href;
 // A connected publisher already owns source freshness. Never hide a newly
 // pushed delta behind a second page-side cache/retry clock.
 const bus=env.ApertureUI?.bus;
 if(c.connected&&bus?.get?.(url.pathname)!==undefined&&bus.fetch){
  const response=await bus.fetch(input,options);try{observe(key,await response.clone().json())}catch(_){}return response;
 }
 let entry=cache.get(key);if(!entry){entry={kind,at:-Infinity,period,response:null,pending:null};cache.set(key,entry);while(cache.size>128)cache.delete(cache.keys().next().value);}
 if(entry.pending)return (await entry.pending).clone();
 if(clock()-entry.at<period||period===Infinity){if(entry.response)return entry.response.clone();throw Error('source sleeping or retry rate limited');}
 entry.at=clock();entry.period=period;
 entry.pending=(async()=>{const bus=env.ApertureUI?.bus;const r=await (bus?.connected&&bus.fetch?bus.fetch(input,options):native(input,options));if(!r.ok)throw Error('source HTTP '+r.status);entry.response=r.clone();try{observe(key,await r.clone().json());}catch(_){}return r;})();
 try{return (await entry.pending).clone();}finally{entry.pending=null;}
}
function repeat(fn,baseline,kind='status'){
 if(typeof env.ApertureUI?.onFrame!=='function')throw Error('Shared render scheduler required');
 let stopped=false,busy=false,last=clock(),period=baseline;
 const job={wake(){const c=context(),next=rate(kind,c.state,c.mode,c.page,hasContent);if(next<period)last=-Infinity;period=next;}};jobs.add(job);
 const off=env.ApertureUI.onFrame(()=>{if(stopped)return;const c=sync();period=rate(kind,c.state,c.mode,c.page,hasContent);if(!busy&&clock()-last>=period){busy=true;last=clock();Promise.resolve().then(fn).catch(()=>{}).finally(()=>{busy=false});}});
 return ()=>{stopped=true;if(typeof off==='function')off();jobs.delete(job);};
}
function due(now){const c=sync(),f=fps(c.state,c.mode,c.page);if(!f||now-lastPaint<1000/f-.5)return false;lastPaint=now;return true;}
function shine(now){const c=context();return now*(c.mode==='saver'?.2:c.state==='idle'?.4:1);}
return {rate,fps,interpolate,source,active,observe,fetch:get,repeat,due,shine,context};
});
