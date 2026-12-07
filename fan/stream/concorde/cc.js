// MooseNet Concorde show - shared runtime for the stand-in pages (Codex art pages replace these).
const Q=new URLSearchParams(location.search);const SAMPLE=Q.get('sample')==='1';
const S={flight:{phase:'preshow',connected:false},plan:{ok:false},board:null,hist:{flights:[],totals:{}},live:{}};
async function j(u){try{const r=await fetch(SAMPLE?('data/sample-'+u.replace(/[?].*/,'').replace('/','')):u,{cache:'no-store'});return await r.json()}catch(e){return null}}
async function poll(fast){const f=await j('/flight.json');if(f)S.flight=f;const l=await j('/live.json');if(l)S.live=l;
 if(!fast){const p=await j('/simbrief.json');if(p)S.plan=p;const h=await j('/history.json');if(h)S.hist=h;const b=await j('/board.json'+(Q.get('apt')?'?apt='+Q.get('apt'):''));if(b)S.board=b}}
const $=s=>document.querySelector(s);const fmt=(n,d=0)=>n==null||isNaN(n)?'—':Number(n).toLocaleString('en-US',{maximumFractionDigits:d,minimumFractionDigits:d});
const hm=s=>{if(!s)return'—';s=Math.round(s);return Math.floor(s/3600)+'h '+String(Math.floor(s%3600/60)).padStart(2,'0')+'m'};
const utc=iso=>iso?new Date(iso).toISOString().substr(11,5)+'Z':'—';
const P=()=>S.plan&&S.plan.ok?S.plan:null;
const route=()=>{const p=P();return p?p.orig.icao+' → '+p.dest.icao:'Awaiting flight plan'};
// equirectangular projection fitted to a bbox
function proj(pts,w,h,pad=60){let la=pts.map(p=>p[0]),lo=pts.map(p=>p[1]);let a0=Math.min(...la),a1=Math.max(...la),o0=Math.min(...lo),o1=Math.max(...lo);
 if(!pts.length){a0=-60;a1=75;o0=-180;o1=180}const ca=Math.max(a1-a0,8),co=Math.max(o1-o0,12);const s=Math.min((w-2*pad)/co,(h-2*pad)/ca);const cx=(o0+o1)/2,cy=(a0+a1)/2;
 return p=>[w/2+(p[1]-cx)*s,h/2-(p[0]-cy)*s]}
function gc(a,b,n=64){const r=Math.PI/180,[la1,lo1]=[a[0]*r,a[1]*r],[la2,lo2]=[b[0]*r,b[1]*r];const d=2*Math.asin(Math.sqrt(Math.sin((la2-la1)/2)**2+Math.cos(la1)*Math.cos(la2)*Math.sin((lo2-lo1)/2)**2));if(!d)return[a,b];
 const o=[];for(let i=0;i<=n;i++){const f=i/n,A=Math.sin((1-f)*d)/Math.sin(d),B=Math.sin(f*d)/Math.sin(d);const x=A*Math.cos(la1)*Math.cos(lo1)+B*Math.cos(la2)*Math.cos(lo2),y=A*Math.cos(la1)*Math.sin(lo1)+B*Math.cos(la2)*Math.sin(lo2),z=A*Math.sin(la1)+B*Math.sin(la2);o.push([Math.atan2(z,Math.hypot(x,y))/r,Math.atan2(y,x)/r])}return o}
function graticule(pr,w,h){let s='';for(let lo=-180;lo<=180;lo+=15){const a=pr([-80,lo]),b=pr([80,lo]);s+=`<line x1="${a[0]}" y1="${a[1]}" x2="${b[0]}" y2="${b[1]}"/>`}for(let la=-75;la<=75;la+=15){const a=pr([la,-180]),b=pr([la,180]);s+=`<line x1="${a[0]}" y1="${a[1]}" x2="${b[0]}" y2="${b[1]}"/>`}
 return `<g stroke="rgba(43,231,223,.10)" stroke-width="1">${s}</g>`}

// ---- split-flap board (persistent DOM, only changed cells flip through the drum) ----
const DRUM=' ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789:-./'.split('');
const COLS=[['time',5],['callsign',8],['place',4],['type',4],['status',9]];
function mkCell(){const c=document.createElement('div');c.className='cell';c.innerHTML='<div class="h t"><span> </span></div><div class="h b"><span> </span></div>';c.ch=' ';return c}
function flipTo(c,target,delay){target=DRUM.includes(target)?target:' ';if(c.ch===target||c.busy)return;c.busy=true;
 let i=DRUM.indexOf(c.ch);const step=()=>{i=(i+1)%DRUM.length;const nx=DRUM[i];const f=document.createElement('div');f.className='f';f.innerHTML='<span>'+(c.ch===' '?'&nbsp;':c.ch)+'</span>';
  c.querySelector('.t span').innerHTML=nx===' '?'&nbsp;':nx;c.appendChild(f);requestAnimationFrame(()=>f.classList.add('go'));
  setTimeout(()=>{c.querySelector('.b span').innerHTML=nx===' '?'&nbsp;':nx;f.remove();c.ch=nx;if(nx!==target)step();else c.busy=false},62)};
 setTimeout(step,delay)}
const B={rows:[],which:'departures',el:null};
function boardInit(){document.body.innerHTML='<div class="sf"><div class="hd"><div class="ttl" id="bt"></div><div class="clk" id="bc"></div></div><div class="cols"><span style="width:182px">TIME</span><span style="width:290px">FLIGHT</span><span style="width:145px">TO</span><span style="width:145px">TYPE</span><span>STATUS</span></div><div id="br"></div><div class="src">LIVE TRAFFIC · VATSIM NETWORK</div></div>';
 const br=document.getElementById('br');for(let r=0;r<12;r++){const row=document.createElement('div');row.className='row';const cells=[];COLS.forEach(([k,n])=>{const g=document.createElement('div');g.className='grp';for(let i=0;i<n;i++){const c=mkCell();g.appendChild(c);cells.push(c)}row.appendChild(g)});br.appendChild(row);B.rows.push({row,cells})}
 const t=document.getElementById('bt');t.cells=[];for(let i=0;i<10;i++){const c=mkCell();c.style.width='52px';c.style.height='78px';c.style.fontSize='56px';t.appendChild(c);t.cells.push(c)}t.style.display='flex';t.style.gap='4px'}
function boardDraw(){const b=S.board;const which=Math.floor(Date.now()/30000)%2?'arrivals':'departures';const title=which==='departures'?'DEPARTURES':'ARRIVALS';
 const t=document.getElementById('bt');title.padEnd(10).split('').forEach((ch,i)=>flipTo(t.cells[i],ch,i*40));
 document.getElementById('bc').textContent=(b?b.apt+' · ':'')+new Date().toISOString().substr(11,5)+'Z';
 document.querySelector('.cols span:nth-child(3)').textContent=which==='departures'?'TO':'FROM';
 const rows=b?(b[which]||[]).slice(0,12):[];
 B.rows.forEach((R,ri)=>{const r=rows[ri];const txt=r?[r.time,r.callsign,which==='departures'?r.dest:r.orig,r.type,r.status]:['','','','',''];let k=0;
  COLS.forEach(([key,n],ci)=>{const v=String(txt[ci]||'').toUpperCase().padEnd(n).substr(0,n);for(let i=0;i<n;i++){flipTo(R.cells[k],v[i],ri*90+k*22);k++}});
  R.row.className='row'+(r&&r.mine?' mine':'');const sg=R.row.lastChild;sg.className='grp'+(r?' st-'+r.status:'')})}

const V={};
V.briefing=()=>{const p=P();if(!p)return `<div class="full"></div><div style="position:absolute;left:120px;top:380px" class="fade"><h2>Flight briefing</h2><h1>Awaiting flight plan</h1><div class="mut" style="font-size:24px;margin-top:12px">Generate an OFP on SimBrief and it appears here automatically.</div></div>`;
 const pts=p.fixes.length?p.fixes.map(f=>[f.lat,f.lon]):[[p.orig.lat,p.orig.lon],[p.dest.lat,p.dest.lon]];const pr=proj(pts.concat([[p.orig.lat,p.orig.lon],[p.dest.lat,p.dest.lon]]),1240,900,80);
 const path=gc([p.orig.lat,p.orig.lon],[p.dest.lat,p.dest.lon]).map(pr).map((q,i)=>(i?'L':'M')+q[0].toFixed(1)+','+q[1].toFixed(1)).join('');
 const fx=p.fixes.filter((f,i)=>i%Math.ceil(p.fixes.length/14||1)===0).map(f=>{const q=pr([f.lat,f.lon]);return `<circle cx="${q[0]}" cy="${q[1]}" r="3" fill="#2BE7DF"/><text x="${q[0]+6}" y="${q[1]-6}" fill="#8C9BC4" font-size="13">${f.ident}</text>`}).join('');
 const o=pr([p.orig.lat,p.orig.lon]),d=pr([p.dest.lat,p.dest.lon]);
 return `<div class="full"></div><svg width="1240" height="900" style="position:absolute;left:40px;top:90px">${graticule(pr)}<path d="${path}" fill="none" stroke="#FFB347" stroke-width="3" stroke-dasharray="2400" stroke-dashoffset="2400"><animate attributeName="stroke-dashoffset" to="0" dur="4s" fill="freeze"/></path>${fx}
 <circle cx="${o[0]}" cy="${o[1]}" r="8" fill="#934BFF"/><text x="${o[0]+12}" y="${o[1]+28}" fill="#EAF2FF" font-size="26">${p.orig.icao}</text><circle cx="${d[0]}" cy="${d[1]}" r="8" fill="#2BE7DF"/><text x="${d[0]+12}" y="${d[1]+28}" fill="#EAF2FF" font-size="26">${p.dest.icao}</text></svg>
 <div style="position:absolute;right:60px;top:90px;width:520px" class="grid fade"><div class="card"><h2>${p.callsign||'Flight'}</h2><div class="v" style="font-size:44px">${p.orig.icao} → ${p.dest.icao}</div><div class="mut">${p.orig.name} → ${p.dest.name}</div></div>
 <div class="card grid" style="grid-template-columns:1fr 1fr"><div><div class="k">Out</div><div class="v num">${utc(p.sched_out)}</div></div><div><div class="k">In</div><div class="v num">${utc(p.sched_in)}</div></div><div><div class="k">Block</div><div class="v">${hm(p.block_s)}</div></div><div><div class="k">Air</div><div class="v">${hm(p.air_s)}</div></div><div><div class="k">Distance</div><div class="v">${fmt(p.dist_nm)} nm</div></div><div><div class="k">Cruise</div><div class="v">FL${p.cruise_fl}</div></div></div>
 <div class="card grid" style="grid-template-columns:1fr 1fr"><div><div class="k">Ramp fuel</div><div class="v">${fmt(p.fuel.ramp)} ${p.fuel.units}</div></div><div><div class="k">TOW</div><div class="v">${fmt(p.weights.tow)}</div></div><div><div class="k">Pax</div><div class="v">${fmt(p.weights.pax)}</div></div><div><div class="k">Payload</div><div class="v">${fmt(p.weights.payload)}</div></div></div>
 <div class="card mut num" style="font-size:15px;line-height:1.5;max-height:150px;overflow:hidden">${p.route}</div></div>`};
V.board=()=>{const b=S.board;const which=Math.floor(Date.now()/30000)%2?'arrivals':'departures';const rows=b?(b[which]||[]).slice(0,12):[];
 const flap=(t,n)=>String(t||'').toUpperCase().padEnd(n).substr(0,n).split('').map(c=>`<span class="flap flip">${c===' '?'&nbsp;':c}</span>`).join('');
 return `<div class="full" style="background:#0b0b0d"></div><div style="position:absolute;left:80px;top:60px;right:80px" class="fade"><div class="row" style="justify-content:space-between;align-items:baseline"><h1 style="color:#f6e7b0">${which==='departures'?'DEPARTURES':'ARRIVALS'}</h1><div style="font-size:40px" class="num">${b?b.apt:''} · ${new Date().toISOString().substr(11,5)}Z</div></div>
 <div style="margin-top:30px;font-size:30px;line-height:1.75">${rows.length?rows.map(r=>`<div style="${r.mine?'background:rgba(255,179,71,.18);border-radius:8px':''}">${flap(r.time,5)} &nbsp; ${flap(r.callsign,8)} &nbsp; ${flap(which==='departures'?r.dest:r.orig,4)} &nbsp; ${flap(r.type,4)} &nbsp; ${flap(r.status,9)}</div>`).join(''):'<div class="mut">Loading VATSIM traffic…</div>'}</div>
 <div class="mut" style="margin-top:20px;font-size:18px">Live traffic: VATSIM network</div></div>`};
V.history=()=>{const h=S.hist,t=h.totals||{};const pr=proj([],1920,1080,40);
 const arcs=(h.flights||[]).map((f,i)=>{const d=gc(f.orig_ll,f.dest_ll).map(pr).map((q,k)=>(k?'L':'M')+q[0].toFixed(1)+','+q[1].toFixed(1)).join('');return `<path d="${d}" fill="none" stroke="#FFB347" stroke-width="2" opacity=".85" stroke-dasharray="3000" stroke-dashoffset="3000"><animate attributeName="stroke-dashoffset" to="0" dur="1.2s" begin="${(i*0.35).toFixed(2)}s" fill="freeze"/></path>`}).join('');
 return `<div class="full"></div><svg width="1920" height="1080" style="position:absolute;inset:0">${graticule(pr)}${arcs}</svg><div style="position:absolute;left:80px;bottom:70px" class="row fade">
 ${[['Flights',t.flights],['Hours',t.hours],['Nautical miles',t.nm],['Top Mach',t.max_mach],['Airports',t.airports]].map(x=>`<div class="card" style="min-width:230px"><div class="k">${x[0]}</div><div class="v" style="font-size:48px">${fmt(x[1],x[0]==='Top Mach'?2:0)}</div></div>`).join('')}</div>
 <div style="position:absolute;left:80px;top:70px" class="fade"><h2>Captain Moose · flight log</h2>${(h.flights||[]).length?'':'<div class="mut" style="font-size:22px;margin-top:10px">Logged automatically from the next flight on.</div>'}</div>`};
V.aircraft=()=>{const p=P();return `<div class="full"></div><div style="position:absolute;left:120px;top:110px" class="fade"><h2>The aircraft</h2><h1>Supersonic delta</h1></div>
 <div class="row fade" style="position:absolute;left:120px;top:330px">${[['Cruise','Mach 2.04'],['Ceiling','≈ 60,000 ft'],['Engines','4 × turbojet, reheat'],['Seats','≈ 100'],['Range','≈ 3,900 nm']].map(x=>`<div class="card" style="min-width:300px"><div class="k">${x[0]}</div><div class="v">${x[1]}</div></div>`).join('')}</div>
 <div class="row fade" style="position:absolute;left:120px;top:520px">${p?[['Registration',p.aircraft.reg],['Take-off weight',fmt(p.weights.tow)+' '+p.weights.units],['Fuel',fmt(p.fuel.ramp)+' '+p.fuel.units],['Passengers',fmt(p.weights.pax)]].map(x=>`<div class="card" style="min-width:300px"><div class="k">${x[0]}</div><div class="v am">${x[1]}</div></div>`).join(''):''}</div>`};
V.gate=()=>{const p=P(),f=S.flight;let cd='';if(p&&p.sched_out){const s=(new Date(p.sched_out)-Date.now())/1000;cd=s>0?Math.floor(s/60)+':'+String(Math.floor(s%60)).padStart(2,'0'):'Now'}
 return `<div class="full" style="background:linear-gradient(180deg,#0b1636,#2a2a4a 60%,#4a3a3a)"></div><div style="position:absolute;right:100px;top:200px;width:700px" class="card fade"><div class="k">Gate M2</div><h1 style="font-size:72px">${p?p.dest.name||p.dest.icao:'—'}</h1><div class="v am" style="margin-top:12px">${p?p.callsign:''} · ${route()}</div><div class="row" style="margin-top:26px"><div><div class="k">Boarding</div><div class="v num">${cd||'—'}</div></div><div><div class="k">Status</div><div class="v cy">${(f.phase||'').toUpperCase()}</div></div></div></div>`};
V.preshow=()=>'';
V.prep=()=>{const p=P(),f=S.flight;const steps=['prep','taxi','takeoff'];const lab=['Cockpit prep & boarding','Pushback & taxi','Take-off'];const k=Math.max(0,steps.indexOf(f.phase));
 return `<div class="card fade" style="position:absolute;left:40px;top:120px;width:460px"><h2>Prep & boarding</h2><div class="v" style="margin:8px 0 14px">${route()}</div>${lab.map((l,i)=>`<div style="font-size:22px;margin:8px 0;color:${i<k?'#2BE7DF':i===k?'#FFB347':'#8C9BC4'}">${i<k?'✓':i===k?'▶':'○'} ${l}</div>`).join('')}
 ${p?`<div class="grid" style="grid-template-columns:1fr 1fr;margin-top:16px"><div><div class="k">Pax</div><div class="v">${fmt(p.weights.pax)}</div></div><div><div class="k">Fuel</div><div class="v">${fmt(p.fuel.ramp)}</div></div><div><div class="k">ZFW</div><div class="v">${fmt(p.weights.zfw)}</div></div><div><div class="k">TOW</div><div class="v">${fmt(p.weights.tow)}</div></div></div>`:''}</div>`};
V.lowerthird=()=>{const p=P(),f=S.flight;return `<div class="card fade" style="position:absolute;left:40px;bottom:40px;display:flex;gap:28px;align-items:center;padding:16px 26px"><span class="am" style="font-size:30px">${p?p.callsign:'MOOSE'}</span><span style="font-size:30px">${route()}</span><span class="cy" style="font-size:22px;letter-spacing:.15em">${(f.phase||'').toUpperCase()}</span><span class="num mut" style="font-size:22px">${f.connected?fmt(f.ias_kt)+' kt · '+fmt(f.alt_ft)+' ft':''}</span></div>`};
V.cruise=()=>{const f=S.flight,p=P();const tot=p?p.dist_nm:0,dg=f.dist_to_go_nm;const pc=tot&&dg!=null?Math.max(0,Math.min(1,1-dg/tot)):0;
 return `<div class="card bar fade"><div class="cell"><div class="k">Mach</div><div class="v num am" style="font-size:52px">${fmt(f.mach,2)}</div></div><div class="cell"><div class="k">Flight level</div><div class="v num">FL${String(Math.round((f.alt_ft||0)/100)).padStart(3,'0')}</div></div><div class="cell"><div class="k">Ground speed</div><div class="v num">${fmt(f.gs_kt)} kt</div></div><div class="cell"><div class="k">Outside air</div><div class="v num">${fmt(f.oat_c)} °C</div></div><div class="cell"><div class="k">To go</div><div class="v num">${fmt(dg)} nm</div></div><div class="cell"><div class="k">ETA</div><div class="v num">${utc(f.eta_utc)}</div></div>
 <div style="position:absolute;left:22px;right:22px;bottom:8px;height:3px;background:rgba(255,255,255,.1)"><div style="width:${pc*100}%;height:3px;background:var(--cy)"></div></div></div>`};
V.cabin=()=>{const f=S.flight,p=P();const mpm=f.gs_kt?(f.gs_kt*1.15078/60).toFixed(1):'—';
 return `<div class="full" style="background:radial-gradient(ellipse at 50% 30%,#1b1430,#05030c 70%)"></div><div style="position:absolute;left:0;right:0;top:220px;text-align:center" class="fade"><div class="k" style="font-size:20px">Machmeter</div>
 <div class="num" style="font-size:220px;color:#ff5a3c;text-shadow:0 0 40px rgba(255,90,60,.5);letter-spacing:.04em">${fmt(f.mach,2)}</div>
 <div class="row" style="justify-content:center;gap:60px;font-size:30px;margin-top:10px"><span>${fmt(f.alt_ft)} ft</span><span>${fmt(f.oat_c)} °C outside</span><span class="am">${mpm} miles per minute</span></div>
 <div class="mut" style="font-size:24px;margin-top:30px">${p?fmt(f.dist_to_go_nm)+' nm to '+p.dest.name:''}</div></div>`};
V.descent=()=>{const f=S.flight,p=P();const tr=(f.track||[]);const mx=Math.max(1,...tr.map(t=>t[2]));const pts=tr.map((t,i)=>`${(i/(Math.max(1,tr.length-1))*360).toFixed(1)},${(90-t[2]/mx*80).toFixed(1)}`).join(' ');
 return `<div class="card fade" style="position:absolute;right:40px;top:120px;width:460px"><h2>Arrival</h2><div class="v" style="font-size:40px;margin:6px 0">${p?p.dest.icao:'—'}</div><div class="mut">${p?p.dest.name:''}</div>
 <div class="grid" style="grid-template-columns:1fr 1fr;margin:16px 0"><div><div class="k">To go</div><div class="v num">${fmt(f.dist_to_go_nm)} nm</div></div><div><div class="k">ETA</div><div class="v num">${utc(f.eta_utc)}</div></div><div><div class="k">Runway</div><div class="v">${p&&p.dest.runway||'—'}</div></div><div><div class="k">Altitude</div><div class="v num">${fmt(f.alt_ft)}</div></div></div>
 <div class="mut num" style="font-size:14px;line-height:1.4">${p?p.dest.metar:''}</div><svg width="360" height="100" style="margin-top:12px"><polyline points="${pts}" fill="none" stroke="#2BE7DF" stroke-width="2"/></svg></div>`};
V.archive=()=>'';
V.signoff=()=>{const f=S.flight,p=P();const l=f.landing_fpm;const rate=l==null?'—':Math.abs(l)<150?'Butter':Math.abs(l)<350?'Firm':'Ouch';
 return `<div class="full"></div><div style="position:absolute;left:120px;top:140px" class="fade"><h2>That's a wrap</h2><h1 style="font-size:88px">${route()}</h1></div>
 <div class="row fade" style="position:absolute;left:120px;top:420px;flex-wrap:wrap;width:1680px">${[['Block time',hm(f.block_s)],['Air time',hm(f.air_s)],['Distance',fmt(f.dist_flown_nm)+' nm'],['Top Mach',fmt((f.max||{}).mach,2)],['Max altitude',fmt((f.max||{}).alt_ft)+' ft'],['Landing',(l==null?'—':fmt(l)+' fpm')+' · '+rate]].map(x=>`<div class="card" style="min-width:380px"><div class="k">${x[0]}</div><div class="v" style="font-size:44px">${x[1]}</div></div>`).join('')}</div>
 <div class="fade mut" style="position:absolute;left:120px;bottom:90px;font-size:28px">Thanks for flying with Captain Moose${Q.get('handle')?' · '+Q.get('handle'):''}</div>`};
function preshowInit(){const order=(Q.get('order')||'briefing,aircraft,board,gate,history,archive').split(','),t=+(Q.get('t')||40);
 document.body.innerHTML='<iframe class="xf" id="fa"></iframe><iframe class="xf" id="fb" style="opacity:0"></iframe><div id="strip" style="position:absolute;left:0;right:0;bottom:0;height:64px;background:rgba(3,6,26,.85);border-top:1px solid var(--line);display:flex;align-items:center;padding:0 40px;font-size:24px;gap:30px"></div>';
 let i=0,front='fa';const qs=SAMPLE?'?sample=1':'';const show=()=>{const back=front==='fa'?'fb':'fa';const f=document.getElementById(back);f.src=order[i%order.length]+'.html'+qs;i++;
  f.onload=()=>{f.style.opacity=1;document.getElementById(front).style.opacity=0;front=back}};show();setInterval(show,t*1000);
 setInterval(()=>{const p=P();let cd='';if(p&&p.sched_out){const s=(new Date(p.sched_out)-Date.now())/1000;if(s>0)cd=' · doors close in '+Math.floor(s/60)+':'+String(Math.floor(s%60)).padStart(2,'0')}
  const m=S.live.music||{};document.getElementById('strip').innerHTML=`<span class="am">PRE-FLIGHT</span><span>${route()}${cd}</span><span class="mut" style="margin-left:auto">${m.playing?'♪ '+m.track+' — '+m.artist:''}</span>`},1000)}
async function archiveInit(){let cr=[];try{cr=await (await fetch('footage/credits.json',{cache:'no-store'})).json()}catch(e){}if(!Array.isArray(cr))cr=[cr];
 document.body.innerHTML='<div class="full" style="background:#000"></div><video id="v" muted playsinline style="position:absolute;left:160px;top:90px;width:1600px;height:900px;object-fit:contain;border-radius:18px;filter:sepia(.25) contrast(1.05)"></video><div id="cr" class="mut" style="position:absolute;left:160px;bottom:40px;font-size:22px"></div><div style="position:absolute;left:160px;top:40px" class="am">FROM THE ARCHIVE</div>';
 const v=document.getElementById('v');if(Q.get('audio')==='1')v.muted=false;let i=0;const next=()=>{if(!cr.length){document.getElementById('cr').textContent='Archive footage loading…';return}const c=cr[i++%cr.length];v.src='footage/'+c.file;v.play().catch(()=>{});
  document.getElementById('cr').textContent=c.title+' — '+c.author+' — '+c.license};v.onended=next;next()}
async function run(){const view=window.VIEW;await poll(false);
 if(view==='board'){boardInit();boardDraw();setInterval(boardDraw,3000);setInterval(()=>poll(false),20000);return}
 if(view==='preshow'){preshowInit();setInterval(()=>poll(false),30000);return}
 if(view==='archive'){archiveInit();return}
 let last='';const draw=()=>{let h='';try{h=V[view]()}catch(e){h='<div class="full"></div>'}if(h!==last){document.body.innerHTML=h;last=h;setTimeout(()=>document.documentElement.classList.add('ready'),1200)}};draw();
 setInterval(async()=>{await poll(true);draw()},1000);setInterval(()=>poll(false),30000)}
run();
