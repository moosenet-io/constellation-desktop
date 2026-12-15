// Workspaces (operator 17:09 PT): "personal AI operating system" surfaces. Integrated apps open in the free space around the
// array: a left column (L), two top bays (TL, TR) and a right column (R). The top-left and top-right array cells can host a
// workspace themselves (CL, CR: the cell "cycles" into a workspace) or merge with the workspace beside them to make a bigger
// work zone. Workspaces stay on the desk until closed; cell-hosted ones and merges follow the array. Real data only.
'use strict';
const WZS={L:{x:16,y:16,w:484,h:1352,adj:'CL'},TL:{x:516,y:16,w:1196,h:298,adj:'CL'},TR:{x:1728,y:16,w:1196,h:298,adj:'CR'},R:{x:2940,y:16,w:484,h:1352,adj:'CR'}};
const WZC={CL:'launch',CR:'workspaces'},WZ_ORDER=['R','L','TR','TL'];
const WTYPES={task:{n:'Task',g:'✓',c:'#2be7df',d:'an Outlook task with its day around it'},web:{n:'Web',g:'◎',c:'#2be7df',d:'a page framed on the desk'},calendar:{n:'Calendar',g:'▦',c:'#f6c75f',d:'48 h timeline + month'},
 mail:{n:'Mail',g:'✉',c:'#934bff',d:'accounts and channels'},constellation:{n:'Constellation',g:'✦',c:'#37e08a',d:'MooseNet apps'},notes:{n:'Notes',g:'✎',c:'#f06acf',d:'scratch notes on this PC'},
 media:{n:'Media',g:'♫',c:'#f06acf',d:'Spotify now playing'},lights:{n:'Lights',g:'☀',c:'#f6c75f',d:'Hue rooms, lights, scenes'},mixer:{n:'Mixer',g:'≋',c:'#2be7df',d:'audio channels and output'}};
let WSP=[],WSN=0,WZ_PIN=false;
const wzStyle=document.createElement('style');wzStyle.textContent=`
.wsp{position:absolute;left:0;top:0;transform-origin:0 0;color:#f5f3ff;font-family:"Segoe UI Variable","Segoe UI",system-ui,sans-serif;pointer-events:none}
.wsp>*{pointer-events:auto}.wsp .wh{position:absolute;display:flex;align-items:center;gap:6px;height:28px}
.wsp .wh i{width:8px;height:8px;border-radius:50%;flex:none}.wsp .wh b{font:700 11px "Segoe UI";letter-spacing:.14em}.wsp .wh span{font:500 11px "Segoe UI";color:#9b96b8;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;min-width:0}
.wsp .wh .sp{flex:1}.wsp .wb{background:rgba(255,255,255,.05);border:1px solid rgba(255,255,255,.08);border-radius:9px;color:#9b96b8;font:600 11px "Segoe UI";padding:3px 8px;cursor:pointer}
.wsp .wb:hover{color:#f5f3ff;border-color:#2be7df}.wsp .wb.on{color:#dffffd;background:rgba(43,231,223,.14);border-color:rgba(43,231,223,.55)}
.wsp .wa{position:absolute;overflow:hidden;display:flex;flex-direction:column;gap:8px;min-height:0}
.wsp h2{margin:0;font:600 22px "Segoe UI";line-height:1.15}.wsp h3{margin:2px 0 0;font:700 9.5px "Segoe UI";letter-spacing:.14em;color:#9b96b8;display:flex;justify-content:space-between;border-bottom:1px solid rgba(255,255,255,.07);padding-bottom:4px}
.wsp h3 small{font:500 10px "Segoe UI";letter-spacing:0;color:#6d6890}.wsp .sub{font:500 12px "Segoe UI";color:#9b96b8}.wsp .calm{font:500 12px "Segoe UI";color:#6d6890}
.wsp .r{display:flex;justify-content:space-between;gap:10px;font:500 12.5px "Segoe UI";line-height:25px;color:#9b96b8;border-bottom:1px solid rgba(255,255,255,.05)}.wsp .r b{color:#f5f3ff;font-weight:500;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.wsp .r.k{cursor:pointer}.wsp .r.k:hover b{color:#2be7df}.wsp .chip{display:inline-flex;align-items:center;gap:6px;margin:0 5px 5px 0;padding:4px 11px;border-radius:12px;background:rgba(255,255,255,.05);border:1px solid rgba(255,255,255,.08);font:600 11px "Segoe UI";color:#9b96b8;cursor:pointer}
.wsp .chip.on{background:rgba(43,231,223,.15);border-color:rgba(43,231,223,.6);color:#dffffd}.wsp .chip i{width:8px;height:8px;border-radius:50%}
.wsp .url{display:flex;gap:6px}.wsp input[type=text]{flex:1;background:#1d1832;border:1px solid #302a49;border-radius:9px;color:#f5f3ff;font:500 13px "Segoe UI";padding:6px 10px;outline:none}
.wsp .btn{background:rgba(43,231,223,.14);border:1px solid rgba(43,231,223,.5);border-radius:9px;color:#dffffd;font:600 12px "Segoe UI";padding:5px 12px;cursor:pointer;white-space:nowrap}
.wsp iframe{flex:1;border:0;border-radius:10px;background:#fff;min-height:0;width:100%}.wsp textarea{flex:1;background:#1d1832;border:1px solid #302a49;border-radius:10px;color:#f5f3ff;font:500 14px/1.45 "Segoe UI";padding:12px;resize:none;outline:none;min-height:0}
.wsp .tiles{display:grid;grid-template-columns:repeat(auto-fill,minmax(118px,1fr));gap:8px}.wsp .tile{display:flex;align-items:center;gap:9px;background:rgba(29,24,50,.85);border-radius:10px;padding:9px;font:600 12px "Segoe UI";cursor:pointer;border:1px solid rgba(255,255,255,.06);min-width:0}
.wsp .tile:hover{border-color:#2be7df}.wsp .tile em{font-style:normal;width:26px;height:26px;border-radius:7px;display:grid;place-items:center;color:#0b0a1a;font:700 13px "Segoe UI";flex:none}.wsp .tile span{overflow:hidden;text-overflow:ellipsis;white-space:nowrap}.wsp .tile small{display:block;font:500 10px "Segoe UI";color:#6d6890}
.wsp .fd{display:grid;grid-template-columns:90px 1fr 46px 26px;gap:8px;align-items:center;font:500 12px "Segoe UI";color:#9b96b8;line-height:26px}.wsp input[type=range]{width:100%;accent-color:#2be7df}
.wsp .tl{position:relative;flex:1;min-height:0;border-radius:10px;background:rgba(29,24,50,.7);overflow:hidden}.wsp .tl .hr{position:absolute;left:0;right:0;border-top:1px solid rgba(255,255,255,.05);font:500 9.5px "Segoe UI";color:#6d6890;padding-left:4px}
.wsp .tl .ev{position:absolute;border-radius:6px;background:rgba(43,231,223,.22);border-left:3px solid #2be7df;font:600 11px "Segoe UI";color:#f5f3ff;padding:3px 6px;overflow:hidden;white-space:nowrap;text-overflow:ellipsis;cursor:pointer}
.wsp .tl .now{position:absolute;left:0;right:0;height:2px;background:#f6c75f}.wsp .tl .col{position:absolute;top:0;bottom:0;border-left:1px solid rgba(255,255,255,.06)}.wsp .tl .cap{position:absolute;top:4px;font:700 9.5px "Segoe UI";letter-spacing:.14em;color:#9b96b8}
.wsp .big{font:300 46px "Segoe UI";line-height:1}.wsp .bar{height:4px;border-radius:2px;background:rgba(255,255,255,.08);overflow:hidden}.wsp .bar i{display:block;height:100%;background:#f06acf}
.wsp.flash{animation:wzf .9s}@keyframes wzf{0%,60%{filter:drop-shadow(0 0 14px #2be7df)}100%{filter:none}}`;document.head.appendChild(wzStyle);
const wzRoot=document.createElement('div');wzRoot.id='wsz';document.body.appendChild(wzRoot);
const wzE=s=>String(s??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
function wzArrayOn(){return typeof arProg==='function'&&TGT&&arProg(performance.now(),2)>0.9}
function wzFree(s){return!WSP.some(q=>!q.closing&&(q.slot===s||(q.merged&&WZS[q.slot]&&WZS[q.slot].adj===s)))}
function wzOpen(type,arg,slot){if(type==='surface')return;let ws=WSP.find(q=>!q.closing&&q.type===type&&(type!=='task'||q.arg===arg));
 if(ws){ws.el.classList.remove('flash');void ws.el.offsetWidth;ws.el.classList.add('flash');return ws}
 if(!slot)slot=WZ_ORDER.find(wzFree);if(!slot){const old=WSP.filter(q=>!q.closing&&WZS[q.slot]).sort((a,b)=>a.t0-b.t0)[0];wzClose(old.id);slot=old.slot}
 ws={id:++WSN,type,arg:arg??(type==='task'?0:null),slot,merged:false,t0:performance.now(),closing:false,keys:{}};ws.el=document.createElement('div');ws.el.className='wsp';ws.el.dataset.id=ws.id;wzRoot.appendChild(ws.el);wzWire(ws);WSP.push(ws);wzPinMsg();DIRTY=ApertureUI.markDirty();return ws}
function wzClose(id){const ws=WSP.find(q=>q.id===id);if(!ws||ws.closing)return;ws.closing=true;ws.tc=performance.now();DIRTY=ApertureUI.markDirty();setTimeout(()=>{ws.el.remove();WSP=WSP.filter(q=>q!==ws);wzPinMsg();DIRTY=ApertureUI.markDirty()},300)}
function wzPinMsg(){const on=WSP.some(q=>!q.closing);if(on!==WZ_PIN){WZ_PIN=on;try{hostMsg(on?'W:1':'W:0')}catch(e){}}}
// the corner cell's ⇄ chip: merge with the workspace beside it if there is one, otherwise host a workspace in the cell
function wzCycle(cell){const C=cell==='launch'?'CL':'CR',inCell=WSP.find(q=>!q.closing&&q.slot===C),merged=WSP.find(q=>!q.closing&&q.merged&&WZS[q.slot]&&WZS[q.slot].adj===C);
 if(inCell||merged)return;const side=WSP.filter(q=>!q.closing&&WZS[q.slot]&&WZS[q.slot].adj===C).sort((a,b)=>b.t0-a.t0)[0];if(side){side.merged=true;DIRTY=ApertureUI.markDirty();return}wzOpen('pick',null,C)}
// ---------- geometry ----------
const rp=(x,y,w,h)=>[[x,y],[x+w,y],[x+w,y+h],[x,y+h]];
function wzGeom(ws,on){const S=WZS[ws.slot];let cr=null;if(!S){cr=arCellRect(WZC[ws.slot],12);if(!cr)return null;return{shape:cr.pts,hd:{x:cr.x,y:cr.y,w:cr.w},A:{x:cr.x,y:cr.y+34,w:cr.w,h:cr.h-34},B:null}}
 const m=ws.merged&&on?arCellRect(WZC[S.adj],12):null,hd={x:S.x+14,y:S.y+10,w:S.w-28};
 if(!m){const t=S.h<400;return{shape:rp(S.x,S.y,S.w,S.h),hd,A:t?{x:S.x+14,y:S.y+44,w:S.w*.62-14,h:S.h-56}:{x:S.x+14,y:S.y+44,w:S.w-28,h:S.h*.6-44},B:t?{x:S.x+S.w*.62+12,y:S.y+44,w:S.w*.38-26,h:S.h-56}:{x:S.x+14,y:S.y+S.h*.6+12,w:S.w-28,h:S.h*.4-26}}}
 let shape=rp(S.x,S.y,S.w,S.h),A,B;const cell=m.pts;
 if(S.h<400){const br=rp(m.x,S.y+S.h-4,m.w,m.y-(S.y+S.h)+8);A={x:Math.max(S.x+14,m.x),y:S.y+44,w:Math.min(S.x+S.w-14,m.x+m.w)-Math.max(S.x+14,m.x),h:m.y+m.h-(S.y+44)};const bx=A.x+A.w+12;B=S.x+S.w-14-bx>180?{x:bx,y:S.y+44,w:S.x+S.w-14-bx,h:S.h-56}:null;shape=wzUnion([shape,br,cell])}
 else{const left=S.x<1720,br=left?rp(S.x+S.w-4,m.y,m.x-(S.x+S.w)+8,m.h):rp(m.x+m.w-4,m.y,S.x-(m.x+m.w)+8,m.h);A=left?{x:S.x+14,y:m.y,w:m.x+m.w-(S.x+14),h:m.h}:{x:m.x,y:m.y,w:S.x+S.w-14-m.x,h:m.h};B={x:S.x+14,y:m.y+m.h+14,w:S.w-28,h:S.y+S.h-14-(m.y+m.h+14)};shape=wzUnion([shape,br,cell])}
 return{shape,hd,A,B}}
function wzUnion(polys){try{const u=polygonClipping.union(...polys.map(p=>[[...p,p[0]]]));let best=u[0];for(const q of u)if(q[0].length>best[0].length)best=q;return best[0].slice(0,-1)}catch(e){return polys[0]}}
// ---------- content ----------
function wzBody(ws,area,w,h){const o=olk(),C=CTL||{},au=C.audio||{},hue=C.hue||{},m=LIVE&&LIVE.music,tasks=(o&&o.tasks)||[],calm=s=>`<div class=calm>${wzE(s)}</div>`;
 switch(ws.type){
 case'pick':return area==='A'?`<div class=tiles>${Object.entries(WTYPES).map(([k,t])=>`<div class=tile data-pick=${k}><em style="background:${t.c}">${t.g}</em><span>${t.n}<small>${wzE(t.d)}</small></span></div>`).join('')}</div>`:'';
 case'task':{const t=tasks[ws.arg];if(area==='A'){if(!t)return calm(o?'that task is no longer open':'tasks loading');const d=t.due?Math.floor((new Date(t.due+'T23:59')-Date.now())/864e5):null,dl=d==null?'no due date':d<0?Math.abs(d)+' days overdue':d===0?'due today':d===1?'due tomorrow':'due in '+d+' days';
   const tod=((o&&o.events)||[]).filter(e=>new Date(e.start).toDateString()===new Date().toDateString());
   return`<div class=sub>OUTLOOK TASK</div><h2>${wzE(t.title)}</h2><div class=sub style="color:${d!=null&&d<0?'#ff5a6a':d!=null&&d<=1?'#f6c75f':'#9b96b8'}">${dl}${t.due?' · '+wzE(t.due):''}</div>
    <div><span class=btn data-open="web">Open a page for it</span> <span class=btn data-open="notes">Notes</span> <span class=btn data-open="calendar">Calendar</span></div>
    <h3>TODAY AROUND IT <small>${tod.length} events</small></h3>${tod.map(e=>`<div class=r><span>${e.all_day?'all day':hm(e.start)}</span><b>${wzE(e.title)}</b></div>`).join('')||calm('nothing else on today')}`}
  return`<h3>OTHER OPEN TASKS <small>${Math.max(0,tasks.length-1)}</small></h3>`+(tasks.map((q,j)=>j===ws.arg?'':`<div class="r k" data-arg=${j}><span>${q.due?wzE(q.due.slice(5)):'—'}</span><b>${wzE(q.title)}</b></div>`).join('')||calm('none'))}
 case'web':{let L=[];try{L=JSON.parse(localStorage.getItem('wsUrls')||'[]')}catch(e){}const u=ws.url||L[0]||'';
  if(area==='A')return`<div class=url><input type=text data-url placeholder="https://… a page to open here" value="${wzE(u)}"><span class=btn data-go=1>Open</span></div>${u?`<iframe src="${wzE(u)}" sandbox="allow-scripts allow-same-origin allow-forms allow-popups" referrerpolicy=no-referrer></iframe>`:calm('Type an address to frame a page here.')}`;
  return`<h3>RECENT PAGES <small>${L.length}</small></h3>${L.map(x=>`<div class="r k" data-url-go="${wzE(x)}"><b>${wzE(x.replace(/^https?:\/\//,''))}</b></div>`).join('')||calm('none yet')}<div class=calm>Some sites refuse to be shown inside another page; a native browser pane is the planned fix.</div>`}
 case'calendar':{const ev=((o&&o.events)||[]);if(area==='A'){if(!o)return calm('calendar loading');const d0=new Date();d0.setHours(0,0,0,0);const H0=7,H1=24,cols=w>520?2:1,hh=(h-24)/(H1-H0);let s=`<div class=tl>`;
   for(let k=H0;k<H1;k+=2)s+=`<div class=hr style="top:${22+(k-H0)*hh}px">${k}:00</div>`;for(let c=0;c<cols;c++){const L=44+c*(w-44)/cols,W=(w-44)/cols-6,day=new Date(d0.getTime()+c*864e5);s+=`<div class=col style="left:${L-3}px"></div><div class=cap style="left:${L}px">${c?day.toLocaleDateString([],{weekday:'long'}).toUpperCase():'TODAY'}</div>`;
    for(const e of ev){if(e.all_day)continue;const a=new Date(e.start),b=new Date(e.end||a.getTime()+18e5);if(a.toDateString()!==day.toDateString())continue;const t0=(a.getHours()+a.getMinutes()/60-H0),t1=(b.getHours()+b.getMinutes()/60-H0)||t0+.5;s+=`<div class=ev style="left:${L}px;width:${W}px;top:${22+Math.max(0,t0)*hh}px;height:${Math.max(18,(t1-t0)*hh-2)}px" title="${wzE(e.title)}">${hm(e.start)} ${wzE(e.title)}</div>`}
    if(!c){const n=new Date(),t=n.getHours()+n.getMinutes()/60-H0;if(t>0)s+=`<div class=now style="top:${22+t*hh}px;left:${L}px;width:${W}px"></div>`}}return s+`</div>`}
  const all=ev.filter(e=>e.all_day);return`<h3>ALL DAY <small>${all.length}</small></h3>${all.map(e=>`<div class=r><span>${new Date(e.start).toLocaleDateString([],{weekday:'short'})}</span><b>${wzE(e.title)}</b></div>`).join('')||calm('none')}<h3>UPCOMING <small>48 h</small></h3>${(upcoming()||[]).map(e=>`<div class=r><span>${new Date(e.start).toLocaleDateString([],{weekday:'short'})} ${e.all_day?'':hm(e.start)}</span><b>${wzE(e.title)}</b></div>`).join('')||calm('clear')}`}
 case'mail':{if(!o)return calm('mail loading');const ch=(DAY&&DAY.comms&&DAY.comms.channels)||{};if(area==='A')return`<div class=big style="color:#934bff">${o.unread||0}</div><div class=sub>unread across Outlook</div><h3>ACCOUNTS</h3>${(o.mail||[]).filter(q=>q.acct&&!/^(Archives|Internet)/i.test(q.acct)).map(q=>`<div class=r><span>${wzE(q.acct)}</span><b>${q.unread?q.unread+' unread':'clear'}</b></div>`).join('')}<div class=calm>Message lists need a mail source on the desk; today the desk reads unread counts only.</div>`;
  return`<h3>CHANNELS</h3>${[['discord','Discord'],['whatsapp','WhatsApp'],['email','Email'],['phonelink','Phone'],['linkedin','LinkedIn']].map(([k,l])=>{const q=ch[k]||{};return`<div class=r><span>${l}</span><b>${q.unread?q.unread+' new'+(q.from?' · '+wzE(q.from):'')+(q.last?' · '+wzE(q.last):''):'—'}</b></div>`}).join('')}`}
 case'constellation':{if(area!=='A')return'';const it=ringItems('constellation');return`<div class=tiles>${it.map((q,i)=>`<div class=tile data-ci=${i}><em style="background:${q.c||(q.sub==='down'?'#ff5a6a':'#37e08a')}">${wzE(q.glyph||q.name[0])}</em><span>${wzE(q.name)}<small>${wzE(q.sub||'')}</small></span></div>`).join('')}</div>`}
 case'notes':{if(area==='A'){let n='';try{n=localStorage.getItem('wsNotes')||''}catch(e){}return`<textarea data-notes placeholder="Scratch notes (kept on this PC only)">${wzE(n)}</textarea>`}return`<h3>OPEN TASKS</h3>${tasks.map(q=>`<div class=r><span>${q.due?wzE(q.due.slice(5)):'—'}</span><b>${wzE(q.title)}</b></div>`).join('')||calm('none')}`}
 case'media':{if(area==='A'){if(!m||!m.track)return calm('nothing playing');const f=ms=>Math.floor(ms/6e4)+':'+String(Math.floor(ms/1e3)%60).padStart(2,'0');return`<div class=sub>${m.playing?'PLAYING':'PAUSED'} · SPOTIFY</div><h2>${wzE(m.track)}</h2><div class=sub>${wzE(m.artist||'')} · ${wzE(m.album||'')}</div>
   <div class=bar><i style="width:${m.duration_ms?Math.min(100,100*(m.progress_ms||0)/m.duration_ms):0}%"></i></div><div class=sub>${f(m.progress_ms||0)} / ${f(m.duration_ms||0)}</div><div>${[['⏮','prev'],[m.playing?'⏸':'▶','play'],['⏭','next'],['♥','like']].map(([g,op])=>`<span class=btn data-sp=${op}>${g}</span>`).join(' ')}</div>`}
  return`<h3>OUTPUT</h3><div>${[['Headset','out headset',au.out==='headset'],['Speakers','out speakers',au.out==='speakers']].map(([t,c,on])=>`<span class="chip${on?' on':''}" data-audio="${c}">${t}</span>`).join('')}</div>`}
 case'lights':{if(!hue.paired)return area==='A'?calm('Hue bridge not paired'):'';if(area==='A')return`<h3>ROOMS</h3>${(hue.groups||[]).map(g=>`<div class=fd><span>${wzE(g.name)}</span><input type=range min=0 max=254 value=${g.bri||0} data-bri="${wzE(g.id)}"><b style="text-align:right">${g.on?Math.round((g.bri||0)/2.54)+'%':'off'}</b><span class="chip${g.on?' on':''}" data-hue="${wzE(g.id)}">⏻</span></div>`).join('')}
   <h3>LIGHTS <small>${(hue.lights||[]).filter(l=>l.on).length} on</small></h3><div>${(hue.lights||[]).map(l=>`<span class="chip${l.on?' on':''}" data-hue="${wzE(l.id)}"><i style="background:${l.on?l.col:'#333'}"></i>${wzE(l.name)}</span>`).join('')}</div>`;
  return`<h3>HUE SCENES</h3><div>${(hue.scenes||[]).slice(0,24).map(s=>`<span class=chip data-huescene="${wzE(s.id)}">${wzE(s.name)}</span>`).join('')}</div>`}
 case'mixer':{if(area!=='A')return`<h3>OUTPUT</h3><div>${[['Headset','out headset',au.out==='headset'],['Speakers','out speakers',au.out==='speakers'],['Mic '+(au.micmute==='1'?'muted':'live'),'micmute',au.micmute!=='1']].map(([t,c,on])=>`<span class="chip${on?' on':''}" data-audio="${c}">${t}</span>`).join('')}</div>`;
  const chs=[{name:'Master',vol:String(au.master||'').split('|')[0],mute:String(au.master||'').split('|')[1]==='1'}].concat(au.channels||[]);if(au.active!=='1'&&!chs.length)return calm('audio controller not running');
  return`<h3>CHANNELS</h3>${chs.map(q=>`<div class=fd><span>${wzE(q.name)}</span><input type=range min=0 max=100 value=${Math.round((parseFloat(q.vol)||0)*100)} data-vol="${wzE(q.name==='Master'?'master':q.name)}"><b style="text-align:right">${q.mute?'muted':Math.round((parseFloat(q.vol)||0)*100)+'%'}</b><span class="chip${q.mute?'':' on'}" data-mute="${wzE(q.name==='Master'?'master':q.name)}">♪</span></div>`).join('')}`}}
 return''}
const WZ_STATIC={web:'A',notes:'A'};   // areas that hold a live frame or typing: rendered once, not refreshed
function wzRender(ws,g){const t=WTYPES[ws.type]||{n:'Workspace',c:'#934bff'},el=ws.el,o=olk();
 const title=ws.type==='task'?((o&&o.tasks||[])[ws.arg]||{}).title:ws.type==='web'?(ws.url||'').replace(/^https?:\/\//,''):'';
 const moves=Object.keys(WZS).filter(s=>s!==ws.slot&&wzFree(s)),adj=WZS[ws.slot]&&WZS[ws.slot].adj,canMerge=adj&&wzArrayOn()&&!WSP.some(q=>!q.closing&&q.slot===adj);
 const hk=JSON.stringify([ws.type,title,ws.slot,ws.merged,moves,canMerge,Math.round(g.hd.w)]);
 if(ws.keys.h!==hk){ws.keys.h=hk;let hd=el.querySelector('.wh');if(!hd){hd=document.createElement('div');hd.className='wh';el.appendChild(hd)}
  hd.innerHTML=`<i style="background:${t.c}"></i><b style="color:${t.c}">${t.n.toUpperCase()}</b><span>${wzE(title||'')}</span><span class=sp></span>${moves.map(s=>`<span class=wb data-move=${s} title="move to ${s}">${{L:'◂',TL:'▴◂',TR:'▴▸',R:'▸'}[s]||'→'}</span>`).join('')}${WZS[ws.slot]?(ws.merged?`<span class="wb on" data-merge=0 title="give the cell back to the array">⤡</span>`:canMerge?`<span class=wb data-merge=1 title="merge with the array cell beside it">⤢</span>`:''):`<span class=wb data-merge=0 title="give the cell back">⇄</span>`}<span class=wb data-close=1 title="close">✕</span>`}
 const hd=el.querySelector('.wh');Object.assign(hd.style,{left:(g.hd.x-g.bb.x0)+'px',top:(g.hd.y-g.bb.y0)+'px',width:g.hd.w+'px'});
 for(const k of['A','B']){let a=el.querySelector('.wa.'+k);const R=g[k];if(!R){if(a)a.remove();continue}if(!a){a=document.createElement('div');a.className='wa '+k;el.appendChild(a)}
  Object.assign(a.style,{left:(R.x-g.bb.x0)+'px',top:(R.y-g.bb.y0)+'px',width:R.w+'px',height:R.h+'px'});
  const key=WZ_STATIC[ws.type]===k?JSON.stringify([ws.type,ws.url,Math.round(R.w/40),Math.round(R.h/40)]):null,html=key&&ws.keys[k]===key?null:wzBody(ws,k,R.w,R.h);
  if(key){if(html!=null){ws.keys[k]=key;a.innerHTML=html}}else if(html!==ws.keys[k]){ws.keys[k]=html;a.innerHTML=html}}}
// ---------- per frame ----------
let WZ_REG=[];
let WZ_PLAN_CACHE=null;
function wzPlan(now){if(WZ_PLAN_CACHE&&WZ_PLAN_CACHE.now===now)return WZ_PLAN_CACHE.rows;const on=wzArrayOn();AR_HIDE=new Set();for(const ws of WSP){if(ws.closing)continue;if(!WZS[ws.slot]&&on)AR_HIDE.add(WZC[ws.slot]);if(ws.merged&&on)AR_HIDE.add(WZC[WZS[ws.slot].adj])}
 const rows=[];for(const ws of WSP){const vis=!HIDE&&(WZS[ws.slot]||on),g=vis?wzGeom(ws,on):null;let k=ws.closing?1-E_X(cl((now-ws.tc)/260)):E_C(cl((now-ws.t0)/380));if(!g)k=0;if(g&&k>.01)g.bb=arBBox(g.shape);rows.push({ws,g,k});}WZ_PLAN_CACHE={now,rows};return rows;}
function wzPlace(now){WZ_REG=[];for(const {ws,g,k} of wzPlan(now)){if(k>0&&k<1)DIRTY=ApertureUI.markDirty();
  ws.el.style.display=k>0.01?'block':'none';if(!g||k<=0.01)continue;if(!g.bb)g.bb=arBBox(g.shape);ws.g=g;
  // material (canvas, under the DOM): the array's glass, the workspace's colour on the top edge
  const P=arPath(g.shape,14),t=WTYPES[ws.type]||{c:'#934bff'};X.save();X.globalAlpha=k;const gr=X.createRadialGradient(g.bb.x0+(g.bb.x1-g.bb.x0)*.3,g.bb.y0,0,g.bb.x0+(g.bb.x1-g.bb.x0)*.3,g.bb.y0,Math.max(g.bb.x1-g.bb.x0,g.bb.y1-g.bb.y0)*.9);
  gr.addColorStop(0,'rgba(42,28,85,.96)');gr.addColorStop(.62,'rgba(22,19,48,.95)');gr.addColorStop(1,'rgba(14,12,32,.95)');X.fillStyle=gr;X.fill(P);X.strokeStyle='rgba(255,255,255,.08)';X.lineWidth=1;X.stroke(P);
  X.save();X.clip(P);X.fillStyle=t.c;X.globalAlpha=k*.8;X.fillRect(g.bb.x0,g.bb.y0,g.bb.x1-g.bb.x0,2);X.restore();X.restore();
  Object.assign(ws.el.style,{left:g.bb.x0*SC+'px',top:g.bb.y0*SC+'px',width:(g.bb.x1-g.bb.x0)+'px',height:(g.bb.y1-g.bb.y0)+'px',transform:`scale(${SC}) translateY(${((1-k)*14).toFixed(1)}px)`,opacity:k.toFixed(3)});
  wzRender(ws,g);WZ_REG.push(g.shape.map(q=>q.map(Math.round)))}
 wzPinMsg()}
function wzRegion(){return WZ_REG}
// ---------- interaction ----------
const wzPost=(u,b)=>fetch(u,{method:'POST',headers:{'X-MooseNet':'desk','Content-Type':'application/json'},body:b?JSON.stringify(b):''}).then(r=>r.json()).catch(e=>({ok:false}));
function wzWire(ws){const el=ws.el;
 el.addEventListener('click',async e=>{e.stopPropagation();lastActivity=Date.now();const d=(e.target.closest('[data-move],[data-merge],[data-close],[data-pick],[data-open],[data-arg],[data-go],[data-url-go],[data-ci],[data-sp],[data-audio],[data-hue],[data-huescene],[data-mute]')||{}).dataset;if(!d)return;
  if(d.close){wzClose(ws.id);return}if(d.move){ws.slot=d.move;ws.merged=false;ws.keys={};el.innerHTML='';DIRTY=ApertureUI.markDirty();return}
  if(d.merge!=null){if(WZS[ws.slot])ws.merged=d.merge==='1';else wzClose(ws.id);ws.keys={};DIRTY=ApertureUI.markDirty();return}
  if(d.pick){ws.type=d.pick;ws.arg=d.pick==='task'?0:null;ws.keys={};el.innerHTML='';DIRTY=ApertureUI.markDirty();return}
  if(d.open){wzOpen(d.open);return}if(d.arg!=null){ws.arg=+d.arg;ws.keys={};DIRTY=ApertureUI.markDirty();return}
  if(d.go||d.urlGo){let u=d.urlGo||(el.querySelector('[data-url]')||{}).value||'';u=u.trim();if(u&&!/^https?:\/\//i.test(u))u='https://'+u;if(!/^https?:\/\/[^\s]+$/i.test(u))return;ws.url=u;
   try{const L=JSON.parse(localStorage.getItem('wsUrls')||'[]').filter(x=>x!==u);L.unshift(u);localStorage.setItem('wsUrls',JSON.stringify(L.slice(0,12)))}catch(x){}ws.keys={};DIRTY=ApertureUI.markDirty();return}
  if(d.ci!=null){const q=ringItems('constellation')[+d.ci];if(q&&q.act)barAct(q.act);return}
  if(d.sp){await wzPost('/constellation/act',{uuid:'net.moosenet.spotify',settings:{op:d.sp}});return}
  if(d.audio){await wzPost('/constellation/audio?cmd='+encodeURIComponent(d.audio));return}if(d.mute){await wzPost('/constellation/audio?cmd='+encodeURIComponent('mute '+d.mute));return}
  if(d.hue){await wzPost('/constellation/act',{uuid:'net.moosenet.hue',settings:{op:'toggle',target:d.hue}});return}if(d.huescene){await wzPost('/constellation/act',{uuid:'net.moosenet.hue',settings:{op:'scene',value:d.huescene}});return}});
 el.addEventListener('change',async e=>{const i=e.target;if(i.dataset.vol)await wzPost('/constellation/audio?cmd='+encodeURIComponent('vol '+i.dataset.vol+' '+(i.value/100).toFixed(2)));if(i.dataset.bri)await wzPost('/constellation/act',{uuid:'net.moosenet.hue',settings:{op:'briset',target:i.dataset.bri,value:i.value}})});
 el.addEventListener('input',e=>{if(e.target.dataset.notes!=null)try{localStorage.setItem('wsNotes',e.target.value)}catch(x){}});
 el.addEventListener('keydown',e=>{e.stopPropagation();lastActivity=Date.now();if(e.key==='Enter'&&e.target.dataset.url!=null)el.querySelector('[data-go]').click()});
 el.addEventListener('focusin',()=>hostMsg('K:1'));el.addEventListener('focusout',()=>hostMsg('K:0'));el.addEventListener('mousemove',e=>{e.stopPropagation();lastActivity=Date.now()})}
