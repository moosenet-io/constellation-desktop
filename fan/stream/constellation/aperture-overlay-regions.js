/* Painted DOM overlays participate in the native region, including outside
   the canvas silhouette. Event-driven measurement, no permanent RAF/poll. */
globalThis.ApertureOverlayRegions=function(scale,publish){
 const regions=new Map(),tracked=new Set(),pending=new Set();let queued=false;
 const same=(a,b)=>JSON.stringify(a)===JSON.stringify(b);
 const animating=el=>el.getAnimations&&el.getAnimations().some(a=>a.playState==='running'||a.playState==='pending');
 function commit(el,rect){const before=regions.get(el);if(rect)regions.set(el,rect);else regions.delete(el);if(!same(before,rect))publish()}
 function hidden(el){if(!el.isConnected||el.hidden||el.style.display==='none')return true;const s=getComputedStyle(el);return s.display==='none'||s.visibility==='hidden'||(+s.opacity===0&&!animating(el))}
 function capture(el,known){if(!el)return;if(hidden(el)){commit(el,undefined);return}const r=known||el.getBoundingClientRect(),k=scale(),p=2/(devicePixelRatio||1),edge={l:p,t:p,r:p,b:p};if(!(r.width>0&&r.height>0&&k>0)){commit(el,undefined);return}
  const shadows=String(getComputedStyle(el).boxShadow||'none').replace(/rgba?\([^)]*\)/g,'').split(',');for(const shadow of shadows){if(shadow.includes('inset'))continue;const n=shadow.match(/-?[\d.]+px/g);if(!n||n.length<2)continue;const[x,y,blur=0,spread=0]=n.map(parseFloat),extent=Math.max(0,blur*1.5+spread);edge.l=Math.max(edge.l,extent-x);edge.r=Math.max(edge.r,extent+x);edge.t=Math.max(edge.t,extent-y);edge.b=Math.max(edge.b,extent+y)}
  const left=Math.max(0,r.left-edge.l)/k,top=Math.max(0,r.top-edge.t)/k,right=Math.min(innerWidth,r.left+r.width+edge.r)/k,bottom=Math.min(innerHeight,r.top+r.height+edge.b)/k;if(right<=left||bottom<=top){commit(el,undefined);return}
  commit(el,[[left,top],[right,top],[right,bottom],[left,bottom]]);
 }
 function schedule(el){pending.add(el);if(queued)return;queued=true;ApertureUI.requestFrame(()=>{queued=false;const batch=[...pending];pending.clear();
  // Browser layout reads are batched here, after overlay style/content changes.
  const measurements=batch.map(el=>[el,hidden(el)?null:el.getBoundingClientRect()]);
  for(const[el,r]of measurements){if(r)capture(el,r);else commit(el,undefined);if(el.isConnected&&animating(el))schedule(el)}
 })}
 const resize=new ResizeObserver(entries=>entries.forEach(e=>schedule(e.target)));
 function track(el){if(tracked.has(el))return;tracked.add(el);resize.observe(el);new MutationObserver(()=>schedule(el)).observe(el,{attributes:true,attributeFilter:['style','class','hidden'],childList:true,characterData:true,subtree:true});
  el.addEventListener('transitionrun',()=>schedule(el));el.addEventListener('animationstart',()=>schedule(el));el.addEventListener('transitionend',()=>schedule(el));el.addEventListener('transitioncancel',()=>schedule(el));el.addEventListener('animationend',()=>schedule(el));schedule(el);
 }
 function scan(){document.querySelectorAll('#tip,#peek,#fly,#aptm,.aptf').forEach(track)}
 new MutationObserver(()=>{for(const el of tracked)if(!el.isConnected){resize.unobserve(el);pending.delete(el);commit(el,undefined);tracked.delete(el)}scan()}).observe(document.body,{childList:true});scan();
 addEventListener('resize',()=>tracked.forEach(schedule));
 return{capture,polygons:()=>[...regions.values()],remove(el){pending.delete(el);commit(el,undefined)}};
};
