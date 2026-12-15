/* PERF-WIDGETS-IDLE-1: source-only local lifecycle and non-overlapping polling. */
(function(root,factory){if(typeof module==='object'&&module.exports)module.exports=factory;else root.ApertureIdle=factory(root)})(typeof window==='undefined'?globalThis:window,function(host){
'use strict';
let state='active',visible=true,authority=false,alarm=0,disposed=false;const jobs=new Map(),listeners=[];
const paused=()=>!visible||host.document.hidden||state==='asleep';
const delay=j=>state==='idle'?Math.max(j.ms,10000):state==='gaming-parked'?Math.max(j.ms,15000):j.ms;
function emit(){host.document.documentElement.dataset.apIdle=paused()?'asleep':state;for(const fn of listeners)fn(state);for(const j of jobs.values()){if(j.timer)host.clearTimeout(j.timer);j.timer=0;if(!paused()&&!j.running)arm(j,0)}}
function set(next){if(!['active','idle','gaming-revealed','gaming-parked','asleep'].includes(next))return;if(next===state)return;state=next;emit()}
function arm(j,ms){if(disposed||paused()||j.timer||j.running)return;j.timer=host.setTimeout(async()=>{j.timer=0;if(paused())return;j.running=true;try{await j.fn()}catch(e){host.console?.warn('widget poll',e)}finally{j.running=false;arm(j,delay(j))}},ms)}
function input(){if(authority||disposed)return;set('active');if(alarm)host.clearTimeout(alarm);alarm=host.setTimeout(()=>{alarm=0;set('idle')},60000)}
function perf(e){const value=e.detail?.state??e.detail?.performance?.state;if(!['active','idle','gaming-revealed','gaming-parked','asleep'].includes(value))return;authority=true;if(alarm)host.clearTimeout(alarm);alarm=0;set(value)}
function visibility(){emit()}
function surface(e){if(typeof e.detail?.visible!=='boolean')return;visible=e.detail.visible;emit()}
function message(e){if(typeof e.data!=='string'||!e.data.startsWith('APIDLE1:'))return;try{surface({detail:JSON.parse(e.data.slice(8))})}catch(_){}}
for(const e of ['pointerdown','pointermove','keydown','wheel'])host.addEventListener(e,input,{passive:true});
for(const e of ['aperture:state','aperture:perf-state'])host.addEventListener(e,perf);
host.addEventListener('aperture:surface',surface);host.document.addEventListener('visibilitychange',visibility);host.chrome?.webview?.addEventListener('message',message);
const css=host.document.createElement('style');css.textContent='html[data-ap-idle="asleep"] *,html[data-ap-idle="asleep"] *::before,html[data-ap-idle="asleep"] *::after{animation-play-state:paused!important}html[data-ap-idle="idle"] *,html[data-ap-idle="idle"] *::before,html[data-ap-idle="idle"] *::after{animation-play-state:paused!important}';host.document.head.appendChild(css);input();
return {get state(){return state},paused,acceptState(value){perf({detail:{state:value}})},onState(fn){listeners.push(fn);return()=>{const i=listeners.indexOf(fn);if(i>=0)listeners.splice(i,1)}},poll(fn,ms){if(jobs.has(fn))return jobs.get(fn);const j={fn,ms,timer:0,running:false};jobs.set(fn,j);arm(j,ms);return j},stats(){return {state,paused:paused(),jobs:jobs.size,pending:[...jobs.values()].filter(j=>j.timer).length}},dispose(){disposed=true;if(alarm)host.clearTimeout(alarm);for(const j of jobs.values())if(j.timer)host.clearTimeout(j.timer);jobs.clear();for(const e of ['pointerdown','pointermove','keydown','wheel'])host.removeEventListener(e,input);for(const e of ['aperture:state','aperture:perf-state'])host.removeEventListener(e,perf);host.removeEventListener('aperture:surface',surface);host.document.removeEventListener('visibilitychange',visibility);host.chrome?.webview?.removeEventListener('message',message);listeners.length=0;css.remove()}};
});
