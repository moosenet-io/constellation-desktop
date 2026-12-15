/* Widget frame handshake. Event-driven; no idle polling or repeating timers. */
(function(root,factory){if(typeof module==='object'&&module.exports)module.exports=factory;else root.ApertureWidgetHost=factory(root);})(typeof window==='undefined'?globalThis:window,function(env){
'use strict';
const bridge=env.chrome&&env.chrome.webview,token=new URLSearchParams(env.location&&env.location.search||'').get('apw');
let epoch=0,sequence=0,pending=0,timer=null,disposed=false,dom=false,completed=-1;
const enabled=!!bridge&&/^[a-f0-9]{32}$/.test(token||'');
const send=(kind,extra={})=>{if(enabled&&!disposed)bridge.postMessage('APW1:'+JSON.stringify({token,epoch,sequence:++sequence,kind,...extra}))};
function clear(){pending++;if(timer!==null){env.clearTimeout(timer);timer=null}}
function painted(){const serial=++pending;env.requestAnimationFrame(()=>env.requestAnimationFrame(()=>{if(serial===pending&&!disposed)send('paint')}))}
function animations(){try{return env.document.getAnimations().filter(a=>a.playState==='running'||a.playState==='pending')}catch(_){return[]}}
function finishClose(serial){if(serial!==pending||disposed||serial===completed)return;completed=serial;if(timer!==null){env.clearTimeout(timer);timer=null}env.document.removeEventListener('transitionend',ended,true);env.requestAnimationFrame(()=>{if(serial===pending)send('closed')})}
function ended(){if(!animations().length)finishClose(pending)}
function cssDuration(){if(!env.getComputedStyle)return 0;let maximum=0;const ms=s=>String(s||'0s').split(',').map(x=>{x=x.trim();return (parseFloat(x)||0)*(x.endsWith('ms')?1:1000)});
 const nodes=[env.document.documentElement,env.document.body,...Array.from(env.document.querySelectorAll('*')).slice(0,1000)].filter(Boolean);
 for(const node of nodes){const style=env.getComputedStyle(node);if(style.display==='none')continue;const duration=ms(style.transitionDuration),delay=ms(style.transitionDelay);for(let i=0;i<duration.length;i++)maximum=Math.max(maximum,duration[i]+delay[i%delay.length])}return maximum;}
function close(){clear();const serial=pending,active=animations();let duration=cssDuration();for(const a of active){try{const t=a.effect.getComputedTiming();if(Number.isFinite(t.endTime))duration=Math.max(duration,t.endTime-(a.currentTime||0))}catch(_){}}
 duration=Math.max(0,Math.min(9750,duration));send('closing',{duration});env.document.addEventListener('transitionend',ended,true);
 timer=env.setTimeout(()=>finishClose(serial),duration+200);
 if(active.length)Promise.all(active.map(a=>a.finished.catch(()=>{}))).then(()=>finishClose(serial));else if(duration===0)env.requestAnimationFrame(()=>finishClose(serial));
}
function message(e){let m=e.data;if(typeof m!=='string'||!m.startsWith('APW1:'))return;try{m=JSON.parse(m.slice(5))}catch(_){return}if(m.token!==token||!Number.isSafeInteger(m.epoch)||m.epoch<epoch)return;epoch=m.epoch;
 if(m.kind==='close')close();else if(m.kind==='open'||m.kind==='prepare'){clear();env.document.removeEventListener('transitionend',ended,true);painted()}
}
function ready(){if(dom||!enabled)return;dom=true;send('dom');painted()}
function region(polygons){if(!enabled)return false;if(!Array.isArray(polygons)||polygons.length>256)return false;let count=0;
 for(const points of polygons){if(!Array.isArray(points)||points.length<3||points.length>1024)return false;for(const point of points){if(!Array.isArray(point)||point.length!==2||point.some(x=>!Number.isFinite(x)||x< -16384||x>32768))return false;count+=2;if(count>32768)return false}}
 send('region',{polygons});return true;
}
function dispose(){if(disposed)return;clear();disposed=true;if(enabled){bridge.removeEventListener('message',message);env.document.removeEventListener('transitionend',ended,true);env.document.removeEventListener('DOMContentLoaded',ready)}}
if(enabled){bridge.addEventListener('message',message);if(env.document.readyState==='loading')env.document.addEventListener('DOMContentLoaded',ready,{once:true});else ready();env.addEventListener('pagehide',dispose,{once:true})}
return Object.freeze({enabled,region,painted:()=>{if(enabled)painted()},dispose});
});
