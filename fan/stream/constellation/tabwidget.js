// Tabbed stack widget engine (operator 18:00 PT): a Home page plus one tab per tool. The widget follows activity on its own:
// it shows the active tab, rotates when several are active, and rests on Home when nothing is happening. Clicking a tab pins
// it for 3 minutes. Pages are grids of rectangular cells drawn with the same gadget kit as the main array (array.js).
// Real data only: missing sources say so in one calm line; maps draw only the links the feed reports.
'use strict';
const T={bg:'#100D20',glass:'rgba(16,13,32,.94)',inner:'#1B1422',ink:'#F5F3FF',mute:'#CDC5DE',dim:'#CDC5DE',teal:'#2be7df',vio:'#B49DEF',pink:'#f06acf',amber:'#f6c75f',red:'#ff5a6a',green:'#A5D46A',edge:'#78637E'};
const Q=new URLSearchParams(location.search),$=id=>document.getElementById(id);
const cv=$('cv'),X=cv.getContext('2d');
function txt(s,x,y,c,f,al='left',max){X.font=f;X.fillStyle=c;X.textAlign=al;X.textBaseline='alphabetic';s=String(s);if(max&&X.measureText(s).width>max){while(s.length>1&&X.measureText(s+'…').width>max)s=s.slice(0,-1);s+='…'}X.fillText(s,x,y);return X.measureText(s).width}
function spaced(s,x,y,c,f,sp){X.font=f;X.fillStyle=c;X.textAlign='left';let xx=x;for(const ch of s){X.fillText(ch,xx,y);xx+=X.measureText(ch).width+sp}return xx-x}
const HUE=n=>{let h=0;for(const c of n||'')h=(h*31+c.charCodeAt(0))%360;return`hsl(${h} 70% 62%)`},ini=n=>(n||'?').replace(/[^A-Za-z0-9 ]/g,'').split(' ').filter(Boolean).slice(0,2).map(x=>x[0]).join('').toUpperCase()||'?';
const num=(v,d=0)=>v==null||!isFinite(v)?null:Number(v).toFixed(d),hm=s=>new Date(s).toLocaleTimeString([],{hour:'numeric',minute:'2-digit'});
const ICO={};function iconImg(id){if(!id)return null;let im=ICO[id];if(!im){im=new Image();im.onload=()=>TW.dirty=ApertureUI.markDirty();im.src=id;ICO[id]=im}return im.complete&&im.naturalWidth?im:null}
const ageS=s=>s==null?null:s<90?Math.round(s)+' s':s<5400?Math.round(s/60)+' min':s<172800?Math.round(s/3600)+' h':Math.round(s/86400)+' d';
const since=t=>t?ageS((Date.now()-new Date(t))/1e3)+' ago':null;
// ---------- engine ----------
const TW={tabs:[],cur:'home',pinned:null,pinUntil:0,rotAt:0,dirty:true,F:null,W:712,H:434,cells:[],tabHit:[],fade:1,fadeAt:0};
function twDefine(tabs){TW.tabs=tabs}
let twDataKey='';async function twPoll(){try{const s=Q.get('sample');if(s){const parts=await Promise.all(s.split(',').map(n=>fetch('sample/'+n.replace(/[^a-z0-9-]/gi,'')+'.json',{cache:'no-store'}).then(r=>r.json()).catch(()=>null)));
  const m={sections:{}};for(const p of parts)if(p&&p.sections)Object.assign(m.sections,p.sections);TW.F=m}else TW.F=await(await fetch('/constellation.json',{cache:'no-store'})).json()}catch(e){}const key=JSON.stringify(TW.F);if(key!==twDataKey){twDataKey=key;TW.dirty=ApertureUI.markDirty()}twAuto();globalThis.AxisPanels?.refresh?.()}
function S(name){return(TW.F&&TW.F.sections&&TW.F.sections[name])||null}
// auto: active tabs rotate (12 s each); quiet = Home; a click pins a tab for 3 min
function twAuto(){const now=Date.now();if(TW.pinned&&now<TW.pinUntil){twGo(TW.pinned);return}TW.pinned=null;
 const act=TW.tabs.filter(t=>t.id!=='home'&&t.active&&t.active());if(!act.length){twGo('home');return}
 if(!act.some(t=>t.id===TW.cur)||now-TW.rotAt>12000){const i=act.findIndex(t=>t.id===TW.cur);twGo(act[(i+1)%act.length].id);TW.rotAt=now}}
function twGo(id){if(id===TW.cur)return;TW.cur=id;TW.fadeAt=performance.now();TW.dirty=ApertureUI.markDirty();try{localStorage.setItem('twLast:'+location.pathname,id)}catch(e){}}
// grid: 12 columns; rows in px of the logical page (below the tab strip)
function cellRect(x,y,w,h){const g=8,top=40,cw=(TW.W-16-g*11)/12;const X0=8+x*(cw+g),Y0=top+y,W0=w*cw+(w-1)*g,H0=h;return{pts:[[X0,Y0],[X0+W0,Y0],[X0+W0,Y0+H0],[X0,Y0+H0]],bb:{x0:X0,y0:Y0,x1:X0+W0,y1:Y0+H0},x:X0,y:Y0,w:W0,h:H0}}
function twCard(c,card){const P=new Path2D();P.roundRect(c.x,c.y,c.w,c.h,12);if(globalThis.AxisPanels)AxisPanels.paint(X,{x:c.x,y:c.y,w:c.w,h:c.h},P);else{X.fillStyle=T.glass;X.fill(P);X.strokeStyle=T.edge;X.lineWidth=1;X.stroke(P)}X.save();X.clip(P);X.fillStyle=card.c||T.teal;X.globalAlpha=.6;X.fillRect(c.x+14,c.y,c.w-28,2);X.globalAlpha=1;
 c.path=P;let y=arHead(c,card,c.y+10);if(y!=null)try{card.f(c,y+4)}catch(e){console.error(card.label,e);arCalm(c,y+10,'could not draw this card')}X.restore()}
// a small map: nodes at fractions of the cell; edges glow and flow when live
function twMap(c,y,nodes,edges,h){const x0=c.x+12,w=c.w-24,H=h||c.y+c.h-y-10,P={};for(const n of nodes)P[n.id]=[x0+n.x*w,y+n.y*H];const t=performance.now()/1000;
 for(const e of edges){const a=P[e.a],b=P[e.b];if(!a||!b)continue;X.beginPath();X.moveTo(a[0],a[1]);const mx=(a[0]+b[0])/2;X.bezierCurveTo(mx,a[1],mx,b[1],b[0],b[1]);X.strokeStyle=e.on?(e.c||T.teal):'rgba(255,255,255,.12)';X.lineWidth=ApertureUI.strokeWidth(X,e.on?1.8:1);
  if(e.on){X.setLineDash([6,6]);X.lineDashOffset=ApertureUI.quality==='low'?0:-t*30;if(ApertureUI.quality!=='low')TW.anim=true}X.stroke();X.setLineDash([]);if(e.label){txt(e.label,mx,(a[1]+b[1])/2-4,e.on?T.ink:T.dim,F_(600,8.5),'center')}}
 for(const n of nodes){const[x,yy]=P[n.id];const ww=Math.max(60,Math.min(150,X.measureText?(X.font=F_(600,10),X.measureText(n.t).width+22):90));X.beginPath();X.roundRect(x-ww/2,yy-13,ww,26,13);X.fillStyle=n.on?'rgba(43,231,223,.14)':'rgba(29,24,50,.92)';X.fill();
  X.strokeStyle=n.alert?T.red:n.on?(n.c||T.teal):'rgba(255,255,255,.12)';X.lineWidth=n.on?1.4:1;X.stroke();txt(n.t,x,yy+(n.s?-1:4),n.on?T.ink:T.mute,F_(600,10),'center',ww-10);if(n.s)txt(n.s,x,yy+10,n.alert?T.red:T.dim,F_(500,7.5),'center',ww-8);if(n.tip)arHit(x-ww/2,yy-13,ww,26,null,n.tip)}
 return y+H+8}
function twDraw(now,regions){if(regions?.includes('all'))TW.dirty=true;if(document.hidden||(!TW.dirty&&!TW.anim&&now-TW.fadeAt>400)||!ApertureUI.due(now))return;const start=performance.now();twPaint();ApertureUI.painted(now);ApertureUI.sample(performance.now()-start,NaN,true);return TW.anim&&ApertureUI.bus.state==='active'}
function twPaint(){TW.dirty=false;TW.anim=false;
 const dpr=devicePixelRatio||1,s=innerWidth/TW.W;TW.H=innerHeight/s;const w=Math.round(innerWidth*dpr),h=Math.round(innerHeight*dpr);if(cv.width!==w||cv.height!==h){cv.width=w;cv.height=h}
 X.setTransform(1,0,0,1,0,0);X.clearRect(0,0,w,h);if(Q.get('sample')){X.fillStyle=T.bg;X.fillRect(0,0,w,h)}X.setTransform(s*dpr,0,0,s*dpr,0,0);AHIT=[];TW.tabHit=[];
 // r5 tab strip (Codex AD r5): separate pills at y7 h24, 9px bold; active = inner fill + teal ring; a dot when a tool is active; amber ring when held
 X.font=R5FONT(700,9);let x=8;TW.tabs.forEach(t=>{const on=t.id===TW.cur,act=t.id!=='home'&&t.active&&t.active();const w=X.measureText(t.label).width+16+(act?7:0);
  X.beginPath();X.roundRect(x,7,w,24,10);X.fillStyle=on?T.inner:T.glass;X.fill();X.strokeStyle=on?(TW.pinned===t.id?T.amber:T.teal):T.edge;X.lineWidth=1;X.stroke();
  if(act){X.beginPath();X.arc(x+9,19,2.5,0,7);X.fillStyle=t.c||T.green;X.fill()}txt(t.label,x+8+(act?7:0),23,on?T.teal:T.mute,R5FONT(700,9));TW.tabHit.push({x,y:7,w,h:24,id:t.id});x+=w+3});
 txt(TW.pinned?'HELD · '+Math.ceil((TW.pinUntil-Date.now())/60000)+' MIN':'AUTO',(globalThis.ApertureWidgetFrame&&(!globalThis.ApertureWidgetFrame.podLit||globalThis.ApertureWidgetFrame.podLit())?TW.W-116:TW.W-10),23,TW.pinned?T.amber:T.dim,R5FONT(600,9),'right');
 const tab=TW.tabs.find(t=>t.id===TW.cur)||TW.tabs[0];if(!TW.F){arCalm({pts:[[0,0],[TW.W,0],[TW.W,200],[0,200]],bb:{x0:0,y0:0,x1:TW.W,y1:200}},80,'feed loading');return}
 const k=Math.min(1,(performance.now()-TW.fadeAt)/300);X.globalAlpha=k;const fr=[];
 if(tab.r5){const nm=typeof tab.r5==='function'?tab.r5():tab.r5;try{r5Draw(nm,tab.bind?tab.bind():{},tab.skip&&tab.skip());if(tab.after)tab.after(fr)}catch(e){console.error(tab.id,e)}X.globalAlpha=1;if(globalThis.ApertureWidgetFrame)ApertureWidgetFrame.paintCanvas(X,{x:1,y:1,width:TW.W-2,height:TW.H-2},TW.signalPlan);twFrames(fr,s);if(k<1)TW.anim=true;return}
 for(const cdef of tab.cells(TW.H-48)){const c=cellRect(...cdef.at);if(cdef.frame){fr.push([cdef.frame,c]);continue}twCard(c,cdef)}X.globalAlpha=1;if(globalThis.ApertureWidgetFrame)ApertureWidgetFrame.paintCanvas(X,{x:1,y:1,width:TW.W-2,height:TW.H-2},TW.signalPlan);twFrames(fr,s);if(k<1)TW.anim=true}
addEventListener('click',e=>{const s=innerWidth/TW.W,x=e.clientX/s,y=e.clientY/s;const t=TW.tabHit.find(q=>x>=q.x&&x<=q.x+q.w&&y>=q.y&&y<=q.y+q.h);
 if(t){if(TW.pinned===t.id){TW.pinned=null;twAuto();globalThis.AxisPanels?.refresh?.()}else{TW.pinned=t.id;TW.pinUntil=Date.now()+180000;twGo(t.id)}TW.dirty=ApertureUI.markDirty();return}const h=arPick(x,y);if(h&&h.act&&h.act.tab){TW.pinned=h.act.tab;TW.pinUntil=Date.now()+180000;twGo(h.act.tab)}});
const TIPEL=document.createElement('div');TIPEL.style.cssText='position:fixed;pointer-events:none;z-index:9;display:none;max-width:320px;padding:8px 10px;border-radius:8px;background:#28213f;box-shadow:inset 0 0 0 1px #66597e;font:600 11px "Segoe UI";color:#f5f3ff';document.body.appendChild(TIPEL);
addEventListener('mousemove',e=>{const s=innerWidth/TW.W,h=arPick(e.clientX/s,e.clientY/s);if(h&&h.tip&&h.tip[0]&&!h.card){TIPEL.innerHTML=h.tip.filter(Boolean).map(t=>`<div>${String(t).replace(/[<&>]/g,'')}</div>`).join('');TIPEL.style.display='block';TIPEL.style.left=Math.min(innerWidth-330,e.clientX+12)+'px';TIPEL.style.top=(e.clientY+14)+'px'}else TIPEL.style.display='none';document.body.style.cursor=h&&h.act?'pointer':''});
function twStart(){twPoll();ApertureIdle.poll(twPoll,5000);setInterval(twAuto,1000);ApertureUI.onFrame(twDraw)}

// operator 19:13 PT: a cell can host an approved full page (the Codex Harmony maps in lanes.html) instead of a drawn card.
const TWF={};function twFrames(list,s){const want=new Set(list.map(q=>q[0]));for(const[u,el]of Object.entries(TWF))if(!want.has(u))el.style.display='none';
 for(const[u,c]of list){let el=TWF[u];if(!el){el=document.createElement('iframe');el.src=u+(Q.get('sample')?(u.includes('?')?'&':'?')+'sample='+(/^(lanes|priority)/.test(u)?(Q.get('sample').split(',').find(x=>/lanes/.test(x))||'lanesactive'):Q.get('sample').split(',').pop()):'');el.setAttribute('scrolling','no');el.addEventListener('load',()=>twQualityFrame(el));
   el.style.cssText='position:absolute;border:0;border-radius:12px;overflow:hidden;background:#0b0a1a;box-shadow:inset 0 0 0 1px rgba(255,255,255,.07);z-index:2';document.body.appendChild(el);TWF[u]=el}
  el.style.display='block';el.style.left=(c.x*s)+'px';el.style.top=(c.y*s)+'px';el.style.width=(c.w*s)+'px';el.style.height=(c.h*s)+'px'}}

addEventListener('aperture:quality-changed',()=>{TW.dirty=ApertureUI.markDirty()});

function twQualityFrame(el){try{const w=el.contentWindow;if(w.location.origin===location.origin)w.dispatchEvent(new w.CustomEvent('aperture:quality',{detail:{quality:ApertureUI.quality}}))}catch(e){/* untrusted/cross-origin frames have no host bridge */}}
addEventListener('aperture:quality-changed',()=>{for(const el of Object.values(TWF))twQualityFrame(el)});

addEventListener('aperture:widget-material',()=>{TW.dirty=ApertureUI.markDirty()});
