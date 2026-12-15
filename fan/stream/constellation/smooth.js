/* smooth.js — MooseNet Constellation widgets.
   Smooth.morph(el, html): update el to match html WITHOUT rebuilding it, so
   nothing snaps between polls:
     - numbers in text count toward their new value ("42%" -> "57%")
     - SVG geometry (sparkline paths, area charts, ring arcs, thermometers)
       morphs point-by-point
     - bar widths/heights glide via CSS transitions (nodes are kept, so they fire)
     - images keep their node, so posters/deck frames don't flash
   Values that are clocks or IDs (contain ':' or zero-padded) are set directly. */
(function(){
const DUR=700, NUM=/-?\d*\.?\d+(?:e[-+]?\d+)?/gi;
const GEO=new Set(['d','points','x','y','x1','x2','y1','y2','cx','cy','r','rx','ry','width','height','stroke-dasharray','stroke-dashoffset','offset']);
const ease=t=>1-Math.pow(1-t,3);
const live=new Map(); let raf=0;
function nums(s){return (s.match(NUM)||[]).map(Number)}
function skel(s){return s.replace(NUM,'\u0000')}
function decs(s){return (s.match(NUM)||[]).map(n=>{const i=n.indexOf('.');return i<0?0:n.length-i-1})}
function fill(sk,vals,dp,commas){let i=0;return sk.replace(/\u0000/g,()=>{const v=vals[i],d=dp[i++]||0;let s=v.toFixed(d);if(commas){const p=s.split('.');p[0]=p[0].replace(/\B(?=(\d{3})+(?!\d))/g,',');s=p.join('.')}return s})}
function tweenable(a,b,text){
  if(a===b||!a||!b)return false;
  if(text&&(/:/.test(b)||/(^|\D)0\d/.test(b)||/(^|\D)0\d/.test(a)))return false;
  const ca=a.replace(/(\d),(\d)/g,'$1$2'),cb=b.replace(/(\d),(\d)/g,'$1$2');
  return skel(ca)===skel(cb)&&nums(cb).length>0&&nums(ca).length===nums(cb).length}
function start(key,from,to,apply,fmt){
  const cur=live.get(key); if(cur)from=cur.now;           // retarget mid-flight
  if(from.length!==to.length){apply(fmt(to));live.delete(key);return}
  live.set(key,{from,to,now:from.slice(),t0:performance.now(),apply,fmt});
  if(!raf)raf=ApertureUI.requestFrame(tick)}
function tick(t){raf=0;
  for(const[k,a]of live){const p=Math.min(1,(t-a.t0)/DUR),e=ease(p);
    a.now=a.from.map((f,i)=>f+(a.to[i]-f)*e);a.apply(a.fmt(p>=1?a.to:a.now));if(p>=1)live.delete(k)}
  if(live.size)raf=ApertureUI.requestFrame(tick)}
function setText(node,b){
  const a=live.has(node)?node.__smT:node.nodeValue; if(a===b)return; node.__smT=b;
  if(!tweenable(a,b,true)||document.hidden){live.delete(node);node.nodeValue=b;return}
  const commas=/\d,\d/.test(b),cb=b.replace(/(\d),(\d)/g,'$1$2'),ca=a.replace(/(\d),(\d)/g,'$1$2'),sk=skel(cb),dp=decs(cb);
  start(node,nums(ca),nums(cb),s=>{node.nodeValue=s},v=>fill(sk,v,dp,commas))}
function setAttr(el,name,b){
  const store=el.__smA||(el.__smA={}),key=el.__smK||(el.__smK={}),k=key[name]||(key[name]={});
  const a=live.has(k)?store[name]:el.getAttribute(name);
  if(a===b)return; store[name]=b;
  if(GEO.has(name)&&el instanceof SVGElement&&!document.hidden&&tweenable(a,b,false)){
    const sk=skel(b),dp=nums(b).map(()=>2);start(k,nums(a),nums(b),s=>el.setAttribute(name,s),v=>fill(sk,v,dp,false));return}
  live.delete(k);el.setAttribute(name,b);
  if(name==='value'&&'value'in el&&document.activeElement!==el&&!el.matches(':active'))el.value=b}
function patch(a,b){
  if(a.nodeType!==b.nodeType||a.nodeName!==b.nodeName){a.replaceWith(b.cloneNode(true));return}
  if(a.nodeType===3){setText(a,b.nodeValue);return}
  if(a.nodeType!==1)return;
  const skip=(b.getAttribute('data-sm-skip')||'').split(/\s+/);
  for(const at of[...a.attributes])if(!b.hasAttribute(at.name)&&!skip.includes(at.name)){a.removeAttribute(at.name);if(a.__smK&&a.__smK[at.name])live.delete(a.__smK[at.name])}
  for(const at of[...b.attributes])if(!skip.includes(at.name))setAttr(a,at.name,at.value);
  if(a.nodeName==='CANVAS')return;
  kids(a,b)}
function kids(a,b){const ac=[...a.childNodes],bc=[...b.childNodes];
  for(let i=0;i<bc.length;i++){if(i<ac.length)patch(ac[i],bc[i]);else a.appendChild(bc[i].cloneNode(true))}
  for(let i=bc.length;i<ac.length;i++)ac[i].remove()}
const unchanged=new WeakMap();
function morph(el,html){
 if(unchanged.get(el)===html)return;unchanged.set(el,html);
  if(!el.firstChild){el.innerHTML=html;return}
  const t=document.createElement(el.namespaceURI==='http://www.w3.org/2000/svg'?'div':el.nodeName);
  if(el instanceof SVGElement){t.innerHTML='<svg>'+html+'</svg>';kids(el,t.firstChild)}else{t.innerHTML=html;kids(el,t)}}
const css=document.createElement('style');
css.textContent=`.sm [style*="width"]{transition:width .7s cubic-bezier(.2,.7,.3,1)}.sm [style*="height"]{transition:height .7s cubic-bezier(.2,.7,.3,1)}.sm [style*="width"][style*="height"]{transition:width .7s cubic-bezier(.2,.7,.3,1),height .7s cubic-bezier(.2,.7,.3,1)}.sm svg *{transition:none!important}.sm .dragging *{transition:none!important}`;
document.head.appendChild(css);
/* Smooth.avg(key, obj, fields, secs): sliding time-window average of numeric fields (numbers or numeric
   arrays) so jittery meters (per-core CPU) read as a 5 s average while still refreshing every poll. */
const wins={};
function avg(key,obj,fields,secs){if(!obj)return obj;secs=secs||5;const now=Date.now(),w=wins[key]||(wins[key]=[]);
  w.push({t:now,o:obj});while(w.length>1&&now-w[0].t>secs*1000)w.shift();
  const out=Object.assign({},obj);
  for(const f of fields){const vs=w.map(x=>x.o[f]).filter(v=>v!=null);if(!vs.length)continue;
    if(Array.isArray(obj[f])){out[f]=obj[f].map((_,i)=>{const c=vs.map(a=>Array.isArray(a)?+a[i]:NaN).filter(x=>!isNaN(x));return c.length?c.reduce((a,b)=>a+b,0)/c.length:obj[f][i]})}
    else{const c=vs.map(Number).filter(x=>!isNaN(x));if(c.length)out[f]=c.reduce((a,b)=>a+b,0)/c.length}}
  return out}
window.Smooth={morph,avg};
})();
