// Game zone (operator 17:44 PT): the right monitor's primary becomes a wedge fanned out of the bottom-left corner (the B system's
// shapes and gadget kit, same scale as the main array), the bottom bridge, the right spine and the top arm all carry complications,
// and the game gadgets sit recessed in the spine showing a slice of the real game icon. Live sources: the host's game scan (GB),
// local Steam files (/constellation/steam.json), PC sensors, desk comms, music. Friends/presence sources say plainly when missing.
'use strict';
const T={bg:'#0e0b1a',glass:'#1b1422',inner:'#221b29',ink:'#fcf9ff',mute:'#cdc5de',dim:'#9d94b0',teal:'#2be7df',vio:'#934bff',pink:'#f06acf',amber:'#f6c75f',red:'#ff5a6a',green:'#37e08a',edge:'#2e2635'};
const gcv=document.getElementById('gcv'),X=gcv.getContext('2d');let GZ_DPR=1;
function txt(s,x,y,c,f,al='left',max){X.font=f;X.fillStyle=c;X.textAlign=al;X.textBaseline='alphabetic';s=String(s);if(max&&X.measureText(s).width>max){while(s.length>1&&X.measureText(s+'…').width>max)s=s.slice(0,-1);s+='…'}X.fillText(s,x,y);return X.measureText(s).width}
function spaced(s,x,y,c,f,sp){X.font=f;X.fillStyle=c;X.textAlign='left';let xx=x;for(const ch of s){X.fillText(ch,xx,y);xx+=X.measureText(ch).width+sp}return xx-x}
const HUE=n=>{let h=0;for(const c of n||'')h=(h*31+c.charCodeAt(0))%360;return`hsl(${h} 70% 62%)`},ini=n=>(n||'?').replace(/[^A-Za-z0-9 ]/g,'').split(' ').filter(Boolean).slice(0,2).map(x=>x[0]).join('').toUpperCase()||'?';
const num=(v,d=0)=>v==null||!isFinite(v)?null:Number(v).toFixed(d),hm=s=>new Date(s).toLocaleTimeString([],{hour:'numeric',minute:'2-digit'});
const GIC={};function iconImg(id){if(!id)return null;let im=GIC[id];if(!im){im=new Image();im.onload=()=>gzDirty();im.onerror=()=>{};im.src=id.startsWith('steam:')?'/constellation/steam/icon?appid='+id.slice(6):'/constellation/app/icon?id='+encodeURIComponent(id);GIC[id]=im}return im.complete&&im.naturalWidth?im:null}
// ---------- live sources ----------
let gzDataKey='';let STEAM=null,PCX=null,DAYX=null,MUS=null,LIVE=null;
async function gj(u){try{return await(await fetch(u,{cache:'no-store'})).json()}catch(e){return null}}
async function gzPoll(){const smp=Q.get('sample');if(smp){const d=await gj('sample/centralday.json');if(d){PCX=d.pc;DAYX=d.day;MUS=d.live&&d.live.music;LIVE=GZ_SAMPLE_LIVE}STEAM=STEAM||await gj('sample/steam.json')}
 else{const[s,p,d,l]=await Promise.all([gj('/constellation/steam.json'),gj('/constellation/pc.json'),gj('/constellation/day.json'),gj('/live.json')]);STEAM=s;PCX=p;DAYX=d;MUS=l&&l.music;LIVE=l&&l.session||null}const key=JSON.stringify([STEAM,PCX,DAYX,MUS,LIVE]);if(key!==gzDataKey){gzDataKey=key;gzDirty()}}
const GZ_SAMPLE_LIVE={connected:true,live:true,recording:false,uptime_s:3732,rec_s:0,replay:true,studio:false,director:true,collection:'MooseNet Live',scene:'Factorio',scenes:['Starting','Factorio','Factorio no cam','RimWorld','MSFS','BRB','Ending'],muted:{'Mic/Aux':false,'Desktop Audio':false,'Spotify':true},perf:{cpu:6.2,drop_pct:0.1,drop_n:4,kbps:6012,fps:60},twitch:{linked:true,viewers:14,title:'Civic Rail build night',game:'Factorio'}};
gzPoll();ApertureIdle.poll(gzPoll,3000);
const steamFor=G=>{if(!STEAM||!STEAM.library)return null;const n=G.name.toLowerCase().replace(/[^a-z0-9]/g,'');return STEAM.library.find(a=>{const m=a.name.toLowerCase().replace(/[^a-z0-9]/g,'');return m===n||m.startsWith(n)||n.startsWith(m)&&m.length>4})||null};
const gameToday=()=>GAMES.reduce((a,G)=>a+((g(G.id)||{}).today_s||0),0);
const ago=t=>{if(!t)return null;const s=Date.now()/1e3-t;return s<3600?Math.round(s/60)+' min ago':s<86400?Math.round(s/3600)+' h ago':Math.round(s/86400)+' d ago'};
function gzChip(x,y,w,label,val,col,tip){X.beginPath();X.roundRect(x,y,w,26,13);X.fillStyle='rgba(255,255,255,.045)';X.fill();X.strokeStyle='rgba(255,255,255,.07)';X.lineWidth=1;X.stroke();
 spaced(label,x+10,y+11,T.dim,F_(700,7),0.8);txt(val==null?'—':val,x+10,y+22,val==null?T.dim:(col||T.ink),F_(600,10),'left',w-16);if(tip)arHit(x,y,w,26,null,tip);return x+w+6}
// ---------- geometry (operator 18:00 PT) ----------
// The wedge's top sits at the GAMES nub's height (PY) so the main dock's bridge lands flush on its square top-left corner.
const GZO={x:0,y:1440},GZG=6,GZR=Math.max(220,1440-PY),GZH=Math.round(GZR*.39);
function gzSector(a0,a1,r0,r1){const rad=a=>a*Math.PI/180,P=(a,r)=>[GZO.x+r*Math.cos(a),GZO.y+r*Math.sin(a)],h=GZG/2,R1=r1-(a0===-90?0:h),R0=r0>0?r0+h:0,pts=[];
 const st=Math.max(12,Math.round((a1-a0)/2.5)),o1=a0===-90?0:h/R1,b0=rad(a0)+o1,b1=rad(a1)-h/R1;if(a0===-90)pts.push([0,GZO.y-R1]);for(let i=0;i<=st;i++)pts.push(P(b0+(b1-b0)*i/st,R1));   // no gap on the screen-edge side: flush with the nub
 if(R0>0){const c0=rad(a0)+(a0===-90?0:h/R0),c1=rad(a1)-h/R0;for(let i=st;i>=0;i--)pts.push(P(c0+(c1-c0)*i/st,R0))}else pts.push([0,GZO.y]);
 return pts.map(([x,y])=>[Math.max(0,Math.min(2560,x)),Math.min(1440,y)])}
const GZ_CELLS=[{id:'hub',a0:-90,a1:0,r0:0,r1:GZH,k:0},{id:'shelf',a0:-90,a1:-44,r0:GZH,r1:GZR,k:1},{id:'week',a0:-44,a1:0,r0:GZH,r1:GZR,k:1}].map(c=>{const pts=gzSector(c.a0,c.a1,c.r0,c.r1);return Object.assign(c,{pts,path:arPath(pts,10),bb:arBBox(pts)})});
// frame: bar along the bottom from the wedge to the corner; spine up the right edge; arm along the top. At rest (awake) the spine and
// arm are thin edges with a corner of each game disc showing; hover pushes them out (FX 0→1) and the discs slide fully into view.
// operator 18:52 PT: at rest the spine and arm show about what the hidden clock's cap shows (~16 px), and each disc shows a bit over half (42 of 76 px) so the game art is recognizable
const BAR_Y=1384,SP_W0=18,SP_W1=104,ARM_H0=16,ARM_H1=60,ARM_X0=1500,DISC_PEEK=42;
// operator 18:57 PT: version B. A 24-hour timeline rail rides on top of the bottom bar; the top arm runs the full width while Streamlabs is
// connected, its left part holding the stream controls (the monitor is split between the arm and the bottom bar).
const RAIL_H=46,RAIL_Y=BAR_Y-RAIL_H,SL_X0=24;
// operator 19:13 PT: the Streamlabs bar is a bridge. It slides out of the arm's left end only while a game runs, a deck show sequence
// runs, or the stream/recording is on, ending in a STREAM nub that drops the stream panel (chat, viewers, title, quick actions).
// operator 19:20 PT: every part of the game zone collapses on demand (games vary): primary wedge, bottom bar, game side, top bar,
// stream bridge, or HIDE ALL. Toggles live on the lower-right corner ring; the choice is remembered on this PC.
const CT=(()=>{const d={w:0,b:0,s:0,a:0,k:0,st:'auto',mode:'deploy'};try{return Object.assign(d,JSON.parse(localStorage.getItem('gzCollapse')||'{}'))}catch(e){return d}})(),CV={w:CT.w,b:CT.b,s:CT.s,a:CT.a,k:CT.k||0};let CVT=0,MENU=false,MENUAT=0;
function cSave(){CT.mode=gzModeOf();try{localStorage.setItem('gzCollapse',JSON.stringify(CT))}catch(e){}}
function cStep(now){const d=Math.min(1,(now-(CVT||now))/200);CVT=now;let mv=lowerStep(now);for(const k of['w','b','s','a','k']){if((LOWERAN||(LOWERDRAG&&LOWERDRAG.moved))&&(k==='w'||k==='b'))continue;const held=(k==='a'||k==='s')&&gzConnectedHold(),t=held?CV[k]:CT[k]?1:0,n=CV[k]+(t-CV[k])*Math.min(1,d*2.5);CV[k]=Math.abs(n-t)<0.003?t:n;if(CV[k]!==t)mv=true}return mv}
const allHidden=()=>!!(CT.w&&CT.b&&CT.s&&CT.a);
// ce 2026-12-15 operator 13:36 PT: three game-bar modes, each showing less. DEPLOYED = everything; COMPACT = bottom bar + island and the
// fan folded to the hub, with the bar sliding left to meet it (game side, top bar and stream bridge tucked away); HIDDEN = thin edges and the mode grip only.
const GZ_MODES=['deploy','compact','hide'],GZ_MODE_SET={deploy:{w:0,b:0,s:0,a:0,k:0},compact:{w:1,b:0,s:1,a:1,k:1},hide:{w:1,b:1,s:1,a:1,k:1}},GZ_MODE_NAME={deploy:'DEPLOYED',compact:'COMPACT',hide:'HIDDEN',custom:'CUSTOM'};
const gzModeOf=()=>!CT.w&&!CT.b&&!CT.s&&!CT.a&&!CT.k?'deploy':CT.w&&!CT.b&&CT.s&&CT.a?'compact':CT.w&&CT.b&&CT.s&&CT.a?'hide':'custom';
function gzSetMode(m){if(!GZ_MODE_SET[m])return;Object.assign(CT,GZ_MODE_SET[m]);CT.st=m==='deploy'?'auto':'in';delete CT.prev;LOWERAN=null;if(CT.a||CT.s){PANEL=false;LPANEL=false;if(OPEN)closeAll()}MENUAT=performance.now();cSave();gzDirty()}
function gzModeStep(dir){const i=GZ_MODES.indexOf(CT.mode==='custom'?'deploy':CT.mode),j=dir===0?(i+1)%3:Math.max(0,Math.min(2,i+dir));gzSetMode(GZ_MODES[j])}
function cToggle(k){if(typeof k==='string'&&k.startsWith('m:')){gzSetMode(k.slice(2));return}if(k==='all'){if(!allHidden()){CT.prev=JSON.stringify({w:CT.w,b:CT.b,s:CT.s,a:CT.a,st:CT.st});Object.assign(CT,{w:1,b:1,s:1,a:1,st:'in'});PANEL=false}else{let p={};try{p=JSON.parse(CT.prev||'{}')}catch(e){}delete CT.prev;Object.assign(CT,{w:0,b:0,s:0,a:0,st:'auto'},p);if(allHidden())Object.assign(CT,{w:0,b:0,s:0,a:0,st:'auto'})}}
 else if(k==='st'){CT.st=CT.st==='in'?'auto':'in';if(CT.st==='in')PANEL=false}else CT[k]=CT[k]?0:1;if(CT.a||CT.s){PANEL=false;LPANEL=false;if(OPEN)closeAll();}MENUAT=performance.now();cSave();gzDirty()}

// Lower-assembly grab: timeline + lower bridge + primary outer slices; top/spine stay independent.
let LOWERDRAG=null,LOWERAN=null;
const lowerGrip=document.createElement('button');lowerGrip.type='button';lowerGrip.id='gz-lower-grab';
lowerGrip.style.cssText='position:fixed;z-index:40;display:none;touch-action:none;cursor:pointer;border:1px solid rgba(155,130,159,.42);border-radius:9px;background:#221b29;box-shadow:inset 0 1px 0 rgba(255,255,255,.08),0 0 0 2px #1b1422;color:#9b96b8;padding:0;outline-offset:3px';
const lowerRidge=document.createElement('span');lowerRidge.style.cssText='display:block;width:66%;height:3px;margin:auto;border-radius:2px;background:currentColor;box-shadow:0 3px 0 rgba(155,150,184,.25)';lowerGrip.append(lowerRidge);document.body.append(lowerGrip);
const lowerEase=t=>1-Math.pow(1-Math.max(0,Math.min(1,t)),3);
function lowerStep(now){if(!LOWERAN)return false;const a=LOWERAN,t=now-a.at;for(const key of ['b','w']){const delay=a.target?(key==='w'?60:0):(key==='b'?60:0),duration=key==='w'?360:320;CV[key]=a.from[key]+(a.target-a.from[key])*lowerEase((t-delay)/duration)}if(t>=420){CV.b=CV.w=a.target;LOWERAN=null}return true}
function lowerSet(compact){CT.b=CT.w=compact?1:0;LOWERAN={at:performance.now(),from:{b:CV.b,w:CV.w},target:compact?1:0};if(matchMedia('(prefers-reduced-motion: reduce)').matches){CV.b=CV.w=compact?1:0;LOWERAN=null}cSave();gzDirty()}
function lowerRestore(d){CT.b=d.ct.b;CT.w=d.ct.w;LOWERAN=null;cSave();gzDirty()}
// ce 2026-12-15 operator 13:36 PT: the grip moved to the bar's left end (it sat under the island, so reaching for it opened the island).
// Click or Enter cycles DEPLOYED > COMPACT > HIDDEN; drag down steps toward HIDDEN, drag up toward DEPLOYED; arrow keys step.
lowerGrip.addEventListener('pointerdown',e=>{if(e.button!==0)return;e.stopPropagation();e.preventDefault();LOWERDRAG={pointer:e.pointerId,y:e.clientY/SC,moved:false};lowerGrip.setPointerCapture(e.pointerId);gzDirty()});
lowerGrip.addEventListener('pointermove',e=>{if(!LOWERDRAG||e.pointerId!==LOWERDRAG.pointer)return;e.stopPropagation();if(Math.abs(e.clientY/SC-LOWERDRAG.y)>6)LOWERDRAG.moved=true});
function lowerRelease(e,cancel=false){const d=LOWERDRAG;if(!d||e.pointerId!==d.pointer)return;e.stopPropagation();LOWERDRAG=null;try{lowerGrip.releasePointerCapture(e.pointerId)}catch(_){}if(cancel){gzDirty();return}const dy=e.clientY/SC-d.y;if(d.moved&&Math.abs(dy)>=18)gzModeStep(dy>0?1:-1);else if(!d.moved)gzModeStep(0);else gzDirty()}
lowerGrip.addEventListener('pointerup',e=>lowerRelease(e));lowerGrip.addEventListener('pointercancel',e=>lowerRelease(e,true));lowerGrip.addEventListener('lostpointercapture',e=>{if(LOWERDRAG&&e.pointerId===LOWERDRAG.pointer){LOWERDRAG=null;gzDirty()}});
lowerGrip.addEventListener('click',e=>e.stopPropagation());lowerGrip.addEventListener('keydown',e=>{if(['Enter',' ','ArrowUp','ArrowDown'].includes(e.key)){e.preventDefault();e.stopPropagation();gzModeStep(e.key==='ArrowDown'?1:e.key==='ArrowUp'?-1:0)}});
function gzLowerGrip(fr,k){if(k.bar<.98)return;const w=84,h=18,x=fr.bx+36,y=Math.min(1440-h-4,fr.railY+2),m=CT.mode||'deploy',mi=GZ_MODES.indexOf(m);
 lowerGrip.style.display='block';lowerGrip.style.left=(x*SC)+'px';lowerGrip.style.top=(y*SC)+'px';lowerGrip.style.width=(w*SC)+'px';lowerGrip.style.height=(h*SC)+'px';lowerRidge.style.display='none';
 lowerGrip.setAttribute('aria-label','Game bar mode: '+GZ_MODE_NAME[m]+'. Enter cycles, arrows step');lowerGrip.title='Game bar · '+GZ_MODE_NAME[m]+' · click cycles · drag down hides more, up shows more';
 if(lowerGrip.dataset.mi!==String(mi)){lowerGrip.dataset.mi=String(mi);lowerGrip.style.boxShadow='inset 0 1px 0 rgba(255,255,255,.06)';lowerGrip.innerHTML='';for(let i=0;i<3;i++){const d=document.createElement('span');d.style.cssText=`position:absolute;top:50%;left:${50+(i-1)*19}%;width:${i===mi?7:5}px;height:${i===mi?7:5}px;margin:${i===mi?-3.5:-2.5}px 0 0 ${i===mi?-3.5:-2.5}px;border-radius:50%;background:${i===mi?'#2be7df':'rgba(155,150,184,.45)'};transition:all .18s`;lowerGrip.append(d)}}
 GZREG.push([[x,y],[x+w,y],[x+w,y+h],[x,y+h]])}

let BRK=0,BRT=0,PANEL=false,GRB=null;const brWant=()=>!!LIVE&&CT.st!=='in'&&CV.a<0.5&&(CT.st==='out'||GAMES.some(G=>(g(G.id)||{}).running)||!!(STEAM&&STEAM.running_appid)||!!LIVE.show||!!LIVE.live||!!LIVE.recording||PANEL||gzPaneValue('stream')>.001);
function brStep(now){if(GRB&&GRB.moved){BRT=now;return}const t=brWant()||gzPaneValue('stream')>.001?1:0,d=Math.min(1,(now-(BRT||now))/480);BRT=now;const n=BRK+(t-BRK)*Math.min(1,d*3.2);BRK=Math.abs(n-t)<0.003?t:n;if(BRK!==t)GZD=true;if(!BRK)PANEL=false}
const slOn=()=>BRK>0.001,armX0=()=>ARM_X0-(ARM_X0-SL_X0)*GE(BRK);
// Twitch chat, read only: anonymous IRC over WebSocket (no token, nothing sent but the join). Channel comes from live.json.
var CHAT=[],CHWS=null,CHAN='',VH=[],KH=[];
function chatJoin(ch){if(Q.get('sample'))return;if(ch===CHAN&&CHWS)return;CHAN=ch;try{if(CHWS)CHWS.close()}catch(e){}CHWS=null;CHAT=[];if(!ch||Q.get('sample'))return;
 const ws=new WebSocket('wss://irc-ws.chat.twitch.tv:443');CHWS=ws;ws.onopen=()=>{ws.send('CAP REQ :twitch.tv/tags');ws.send('PASS SCHMOOPIIE');ws.send('NICK justinfan'+(10000+Math.floor(Math.random()*80000)));ws.send('JOIN #'+ch)};
 ws.onmessage=e=>{for(const ln of String(e.data).split('\r\n')){if(!ln)continue;if(ln.startsWith('PING')){ws.send('PONG :tmi.twitch.tv');continue}const m=ln.match(/^@(\S+) :[^!]+!\S+ PRIVMSG #\S+ :(.*)$/);if(!m)continue;
  const tg={};for(const kv of m[1].split(';')){const i=kv.indexOf('=');tg[kv.slice(0,i)]=kv.slice(i+1)}CHAT.push({n:tg['display-name']||'viewer',c:tg.color||T.teal,t:m[2],at:Date.now(),mod:tg.mod==='1',sub:tg.subscriber==='1'});if(CHAT.length>60)CHAT.shift();gzDirty()}};
 ws.onclose=()=>{if(CHWS===ws){CHWS=null;setTimeout(()=>{if(!CHWS&&CHAN){const c=CHAN;CHAN='';chatJoin(c)}},15000)}}}
ApertureIdle.poll(()=>{const L=LIVE;if(!L)return;chatJoin((L.twitch&&L.twitch.channel)||'');if(L.live){const tw=L.twitch||{},pf=L.perf||{};if(tw.viewers>=0)VH.push(tw.viewers);if(pf.kbps>=0)KH.push(pf.kbps);if(VH.length>240)VH.shift();if(KH.length>240)KH.shift()}else{VH=[];KH=[]}},5000);
if(Q.get('sample')){GZ_SAMPLE_LIVE.twitch.channel='samplechannel';GZ_SAMPLE_LIVE.twitch.linked=true;CHAT=[['Viewer One','#2be7df','is that the civic rail station?'],['Viewer Two','#f06acf','those trains are clean'],['ModPerson','#37e08a','!uptime'],['Viewer Three','#f6c75f','how many SPM now?'],['Viewer Four','#934bff','first time here, love the overlay'],['Viewer One','#2be7df','gg on the rail merge']].map((q,i)=>({n:q[0],c:q[1],t:q[2],at:Date.now()-(6-i)*40000,mod:i===2}));VH=Array.from({length:60},(_,i)=>8+Math.round(6*Math.sin(i/9)+i/10));KH=Array.from({length:60},(_,i)=>5800+Math.round(300*Math.sin(i/4)))}
let FX=0,FXT=0,FXON=false,fxLeave=0;const fxE=()=>GE(FX);
// ---------- timeline ----------
const GE=t=>1-Math.pow(1-Math.max(0,Math.min(1,t)),3);
const GZ_ASSEMBLY=new ApertureRightAssembly.Motion(RMO),GZ_PANES={stream:new ApertureRightAssembly.Pane(RMO),launchers:new ApertureRightAssembly.Pane(RMO)};
let GZ_REQUESTED=false,GZ_PENDING_FLY=null;
function gzWake(target){const now=performance.now();GZ_REQUESTED=!!target;if(!target){GZ_PENDING_FLY=null;PANEL=false;LPANEL=false;MENU=false;}if(target||!gzConnectedHold())if(GZ_ASSEMBLY.retarget(target,now)){WAKEF=!!target;WT=now;gzDirty();}}
function gzEnsureParent(id,target){if(GZ_ASSEMBLY.sample(performance.now()).sp>.999)return true;GZ_PENDING_FLY={id,target};gzWake(true);return false;}
function gzK(){const a=GZ_ASSEMBLY.sample(performance.now());return{c:[a.c0,a.c1],bar:a.bar,sp:a.sp,arm:a.arm};}
function gzPaneValue(key){return GZ_PANES[key].sample(performance.now());}
function gzPaneStep(now){let moving=false;for(const key of ['stream','launchers']){const want=key==='stream'?!!(PANEL&&LIVE&&BRK>=.99&&CV.a<.5):!!(LPANEL&&CV.a<.5);const a=GZ_PANES[key];if(a.retarget(want,now))GZD=true;if(a.moving(now))moving=true;}return moving;}
function gzConnectedHold(){return !!((typeof GSH!=='undefined'&&(GSH.pick||GSH.menu))||GZ_PENDING_FLY||FLYSHOWN||FLYCLOSING||FLYMOVING||PANEL||LPANEL||gzPaneValue('stream')>.001||gzPaneValue('launchers')>.001);}
function gzLinks(k,scale){const p={c0:k.c[0],c1:k.c[1],bar:k.bar,sp:k.sp,arm:k.arm},railY=BAR_Y-RAIL_H+(1440-12-(BAR_Y-RAIL_H))*GE(CV.b),lines=ApertureRightAssembly.links(GZ_CELLS,p,scale,PY,GZR-30,railY,RMO);X.save();for(const pts of lines){X.beginPath();pts.forEach((a,i)=>i?X.lineTo(...a):X.moveTo(...a));X.lineWidth=16;X.strokeStyle=T.glass;X.lineCap='round';X.lineJoin='round';X.stroke();X.lineWidth=1;X.strokeStyle='rgba(255,255,255,.13)';X.stroke();for(let i=1;i<pts.length;i++){const a=pts[i-1],b=pts[i];GZREG.push([[Math.min(a[0],b[0])-8,Math.min(a[1],b[1])-8],[Math.max(a[0],b[0])+8,Math.min(a[1],b[1])-8],[Math.max(a[0],b[0])+8,Math.max(a[1],b[1])+8],[Math.min(a[0],b[0])-8,Math.max(a[1],b[1])+8]].map(([x,y])=>[Math.max(0,Math.min(2560,x)),Math.max(0,Math.min(1440,y))]));}}X.restore();}
function gzPanePaint(key,fr,body){const p=gzPaneValue(key);if(p<=.001)return;const stream=key==='stream',anchor=gzStreamAnchor(fr),x=stream?anchor.x:2560-fr.sw-532,y=stream?anchor.y:fr.ah+10,w=stream?900:520,h=stream?600:74+Math.ceil(LCH.length/2)*58+(LMSG?20:0),hh=h*(RMO?1:p),ah=AHIT.length,rg=GZREG.length;
 // A structural neck is drawn before its attached frame; it remains until the last painted row disappears.
 X.save();X.fillStyle=T.glass;X.fillRect(x+26,Math.min(fr.ah-2,y),48,Math.abs(y-fr.ah)+14);X.strokeStyle='rgba(255,255,255,.13)';X.lineWidth=1;X.strokeRect(x+26,Math.min(fr.ah-2,y),48,Math.abs(y-fr.ah)+14);X.beginPath();X.rect(x-1,y-1,w+2,hh+2);X.clip();X.globalAlpha=p;X.beginPath();X.roundRect(x,y,w,h,18);X.fillStyle=T.glass;X.fill();X.stroke();if(stream&&!LIVE)txt('stream source not connected',x+22,y+30,T.dim,F_(500,11));else body(fr);X.restore();
 GZREG.splice(rg);GZREG.push([[x,y],[x+w,y],[x+w,y+hh],[x,y+hh]],[[x+26,Math.min(fr.ah-2,y)],[x+74,Math.min(fr.ah-2,y)],[x+74,y+12],[x+26,y+12]]);if(p<.99)AHIT.splice(ah);
}
function gzPanel(fr){gzPanePaint('stream',fr,gzPanelBody)}
function gzLaunchers(fr){gzPanePaint('launchers',fr,gzLaunchersBody)}

// ---------- zone app (Steam window in the open area) + fullscreen back-off ----------
let ZONE=null;async function gzZone(){ZONE=Q.get('sample')?{in_zone:false,fullscreen:false}:await gj('/constellation/zone.json');gzDirty()}gzZone();ApertureIdle.poll(gzZone,2000);
const gzPost=u=>fetch(u,{method:'POST',headers:{'X-MooseNet':'desk'}}).then(r=>r.json()).catch(()=>({ok:false}));
let ZMSG='';async function gzDock(){const r=await gzPost('/constellation/zone/dock?app=steam');ZMSG=r.ok?'':r.error||'could not move Steam';setTimeout(()=>{ZMSG='';gzDirty()},6000);gzZone()}
// ---------- dynamic island: one live event at a time, the full list on hover ----------
let NEWS=[],newsAt=0,ISL=0,islAt=0,ISLHOV=false,ISLOPEN=false,ISLK=0,ISLKT=0,ISLN=0,ISLTMR=0;
function islHover(h){if(h===ISLHOV)return;ISLHOV=h;clearTimeout(ISLTMR);ISLTMR=setTimeout(()=>{ISLOPEN=ISLHOV;gzDirty()},h?420:260);gzDirty()}
function islStep(now){const t=ISLOPEN&&ISLN>1?1:0,d=Math.min(1,(now-(ISLKT||now))/300);ISLKT=now;if(matchMedia('(prefers-reduced-motion: reduce)').matches)ISLK=t;else ISLK=t>ISLK?Math.min(t,ISLK+d):Math.max(t,ISLK-d*1.4);return ISLK!==t}
async function gzNews(){const ids=((STEAM&&STEAM.recent)||[]).slice(0,6).map(a=>a.appid).join(',');if(!ids||Date.now()-newsAt<600000)return;newsAt=Date.now();const r=Q.get('sample')?null:await gj('/constellation/steam/news?appids='+ids);NEWS=(r&&r.items)||[];gzDirty()}
ApertureIdle.poll(gzNews,15000);setTimeout(gzNews,2500);
function gzEvents(){const ev=[],s=STEAM,m=MUS,ch=(DAYX&&DAYX.comms&&DAYX.comms.channels)||{},nm=id=>((s&&s.library)||[]).find(a=>a.appid==id);
 for(const G of GAMES){const st=g(G.id);if(st&&st.running){const sa=steamFor(G);ev.push({k:'play',icon:sa?'steam:'+sa.appid:null,g:G.name,t:G.name,d:'running · session '+(st.since?dur(Date.now()/1e3-st.since):'—'),c:T.green,pri:0})}}
 if(s&&s.running_appid&&!ev.length)ev.push({k:'play',icon:'steam:'+s.running_appid,t:s.running_name||'Steam game',d:'running on Steam',c:T.green,pri:0});
 for(const a of ((s&&s.downloads)||[]).filter(a=>a.dl_pct!=null).slice(0,3))ev.push({k:'dl',icon:'steam:'+a.appid,t:a.name,d:'updating · '+a.dl_pct+'% of '+a.dl_gb+' GB',c:T.amber,pri:1});
 const wk=Date.now()/1e3-14*86400;for(const n of NEWS.filter(n=>n.date>wk).slice(0,6)){const a=nm(n.appid);ev.push({k:'news',icon:'steam:'+n.appid,t:(a?a.name+' · ':'')+n.title,d:(n.feed||'news')+' · '+ago(n.date),c:T.teal,pri:2})}
 if(m&&m.track)ev.push({k:'music',t:m.track,d:(m.artist||'')+(m.playing?' · playing':' · paused'),c:T.pink,g:'♫',pri:3});
 const dc=ch.discord;if(dc&&dc.unread)ev.push({k:'chat',t:'Discord · '+dc.unread+' unread',d:dc.last?'latest '+dc.last:'',c:T.vio,g:'◆',pri:3});
 const soc=gzSoc();for(const f of ((soc&&soc.playing)||[]).slice(0,6))ev.push({k:'friend',t:f.name+' is playing '+f.game,d:f.source||'',c:T.green,g:'●',pri:1});   // arrives once the friends feed exists
 if(!PANEL&&CHAT.length&&Date.now()-CHAT[CHAT.length-1].at<120000){const m=CHAT[CHAT.length-1];ev.push({k:'chat',t:m.n+': '+m.t,d:'Twitch chat · '+ago(m.at/1e3),c:T.vio,g:'◆',pri:1})}
 const sl=((s&&s.downloads)||[]).filter(a=>a.dl_pct==null).length;if(sl)ev.push({k:'upd',t:sl+' Steam updates queued',d:'they install when Steam schedules them',c:T.mute,g:'↻',pri:4});
 return ev.sort((a,b)=>a.pri-b.pri)}

// ---------- version B (operator 18:57 PT): timeline rail, party + stream monitor row, Streamlabs controls on the arm ----------
const gcol=id=>{const G=GAMES.find(q=>q.id===id);return G?G.c:T.mute},gname=id=>{const G=GAMES.find(q=>q.id===id);return G?G.name:id};
const hms=s=>{s=Math.max(0,Math.round(s));const h=Math.floor(s/3600),m=Math.floor(s%3600/60),ss=s%60;return(h?h+':'+String(m).padStart(2,'0'):m)+':'+String(ss).padStart(2,'0')};
function gzRail(fr){const x0=fr.bx+104,x1=2560-fr.sw-24,w=x1-x0,y=RAIL_Y+6,d0=new Date();d0.setHours(0,0,0,0);const t0=d0.getTime()/1e3,hx=t=>x0+w*Math.max(0,Math.min(1,(t-t0)/86400)),nowS=Date.now()/1e3;
 spaced('TODAY',fr.bx+46,y+29,T.dim,F_(700,7.5),1);
 for(let h=0;h<=24;h+=3){const x=hx(t0+h*3600);X.fillStyle='rgba(255,255,255,.08)';X.fillRect(x,y+16,1,18);if(h<24)txt((h%12||12)+(h<12?'a':'p'),x+3,y+29,T.dim,F_(500,8))}
 X.fillStyle='rgba(255,255,255,.035)';X.beginPath();X.roundRect(x0,y+18,w,14,5);X.fill();
 // game sessions (host log: today's finished + running), coloured by game
 const ses=((GB&&GB.sessions)||[]).map(q=>({id:q[0],a:Math.max(q[1],t0),b:q[2]||nowS})).filter(q=>q.b>t0&&q.b>q.a);
 for(const q of ses){const a=hx(q.a),b=Math.max(a+3,hx(q.b));X.globalAlpha=.8;X.fillStyle=gcol(q.id);X.beginPath();X.roundRect(a,y+18,b-a,14,4);X.fill();X.globalAlpha=1;if(b-a>44)txt(gname(q.id),a+4,y+29,T.bg,F_(700,8),'left',b-a-6);arHit(a,y+16,b-a,18,null,[gname(q.id),hm(q.a*1e3)+' – '+(q.b===nowS?'now':hm(q.b*1e3)),dur(q.b-q.a)])}
 if(!ses.length)txt('no play sessions yet today',x0+w*.0625,y+29,T.dim,F_(500,8.5),'center');
 // stream on the air (Streamlabs): a thin pink lane under the sessions
 if(LIVE&&LIVE.live&&LIVE.uptime_s>0){const a=hx(nowS-LIVE.uptime_s),b=hx(nowS);X.fillStyle=T.pink;X.fillRect(a,y+34,Math.max(3,b-a),3);txt('LIVE',a,y+44,T.pink,F_(700,7))}
 if(LIVE&&LIVE.recording&&LIVE.rec_s>0){const a=hx(nowS-LIVE.rec_s),b=hx(nowS);X.fillStyle=T.red;X.fillRect(a,y+38,Math.max(3,b-a),2)}
 // calendar: today's timed events still ahead
 const ev=((DAYX&&DAYX.outlook&&DAYX.outlook.events)||[]).filter(e=>!e.all_day).map(e=>({t:e.title,a:Date.parse(e.start)/1e3})).filter(e=>e.a>nowS&&e.a<t0+86400).slice(0,4);let lastX=-1e9;
 for(const e of ev){const x=hx(e.a);X.beginPath();X.arc(x,y+25,4,0,7);X.strokeStyle=T.vio;X.lineWidth=1.5;X.stroke();if(x-lastX>150){txt(e.t,x+7,y+11,T.vio,F_(600,8.5),'left',140);lastX=x}arHit(x-6,y+16,12,18,null,[e.t,hm(e.a*1e3)])}
 const nx=hx(nowS);X.fillStyle=T.red;X.fillRect(nx-1,y+12,2,26)}
function gzParty(x,y,xMax){const soc=gzSoc();spaced('PARTY',x,y+20,T.vio,F_(700,8),1.2);x+=58;
 const ppl=soc?[...(soc.playing||[]).map(f=>Object.assign({st:'play'},f)),...(soc.online||soc.friends||[]).map(f=>Object.assign({st:f.status||'online'},f))]:[];
 if(!soc){const F=GB&&GB.friends;txt(F&&F.ok===false?'Steam friends: '+String(F.error||'unavailable').slice(0,40):'friends feed not connected yet',x,y+24,T.dim,F_(500,10),'left',240);return x+250}
 if(!ppl.length){txt('no friends online',x,y+24,T.dim,F_(500,10));return x+120}
 let n=0,play=0;for(const f of ppl){if(x+40>xMax-130)break;const cx=x+15,cy=y+20,col=f.st==='play'?T.green:f.st==='voice'?T.vio:f.st==='away'?T.dim:T.teal;if(f.st==='play')play++;
  X.beginPath();X.arc(cx,cy,15,0,7);X.fillStyle=HUE(f.name);X.fill();txt(ini(f.name),cx,cy+4,T.bg,F_(800,9),'center');X.beginPath();X.arc(cx+11,cy+11,4.5,0,7);X.fillStyle=col;X.fill();X.strokeStyle=T.bg;X.lineWidth=2;X.stroke();
  arHit(cx-15,cy-15,30,30,null,[f.name,f.game?'playing '+f.game:f.st]);x+=38;n++}
 txt(play+' playing · '+ppl.length+' online',x+4,y+24,T.mute,F_(600,10));return x+130}
function gzStreamRow(x,y,xMax){const L=LIVE;spaced('STREAM',x,y+20,T.pink,F_(700,8),1.2);x+=62;
 if(!L||!L.connected){txt(L?'Streamlabs not running':'stream source not connected',x,y+24,T.dim,F_(500,10));return x+180}
 const pf=L.perf||{},tw=L.twitch||{},on=L.live;
 x=gzChip(x,y+7,118,on?'ON AIR':'OFFLINE',on?hms(L.uptime_s):(L.recording?'recording':'ready'),on?T.pink:L.recording?T.red:T.mute,[on?'Live for '+hms(L.uptime_s):'Not streaming',L.scene?'scene · '+L.scene:'']);
 if(on){x=gzChip(x,y+7,84,'VIEWERS',tw.viewers>=0?String(tw.viewers):(tw.linked?'…':'link Twitch'),T.ink,[tw.title||'',tw.game||'']);x=gzChip(x,y+7,92,'BITRATE',pf.kbps>=0?Math.round(pf.kbps)+' kb/s':null,T.teal)}
 if(x+90<=xMax)x=gzChip(x,y+7,86,'DROPPED',pf.drop_pct>=0?num(pf.drop_pct,1)+'%':null,pf.drop_pct>1?T.amber:T.green,[pf.drop_n>=0?pf.drop_n+' frames dropped':'']);
 if(x+86<=xMax)x=gzChip(x,y+7,80,'FPS · CPU',pf.fps>=0?Math.round(pf.fps)+' · '+num(pf.cpu,0)+'%':null);return x}
function gzRow(fr){const y=BAR_Y+2,isl=ISLR,il=isl?isl.x-14:1100;let x=fr.bx+46;x=gzParty(x,y,il-540);gzStreamRow(Math.max(x+16,il-530),y,il);
 // right of the island: headlines for your games
 if(!isl)return;let rx=isl.x+isl.w+14;const rmax=2560-fr.sw-96,s=STEAM,wk=Date.now()/1e3-14*86400;
 for(const n of NEWS.filter(n=>n.date>wk)){if(rx+220>rmax)break;const a=((s&&s.library)||[]).find(q=>q.appid==n.appid),w=Math.min(330,rmax-rx);X.beginPath();X.roundRect(rx,y+7,w,26,13);X.fillStyle='rgba(255,255,255,.045)';X.fill();
  gzIco('steam:'+n.appid,null,rx+5,y+10,20);spaced((a?a.name:'Steam').toUpperCase().slice(0,30),rx+31,y+16,T.dim,F_(700,7),.6);txt(n.title,rx+31,y+29,T.teal,F_(600,10),'left',w-40);arHit(rx,y+7,w,26,null,[(a?a.name+' · ':'')+n.title,ago(n.date)]);rx+=w+6}
 if(rx===isl.x+isl.w+14)txt(NEWS.length?'no news this fortnight':'news loads from Steam',rx,y+24,T.dim,F_(500,10))}
// Streamlabs controls on the arm's left (operator 18:57 PT). Go live / end stream need a 1.2 s hold; everything else is a click.
let HOLD=null;const SLP=(op,ex)=>fetch('/constellation/act',{method:'POST',headers:{'X-MooseNet':'desk','Content-Type':'application/json'},body:JSON.stringify({uuid:'net.moosenet.stream',settings:Object.assign({op},ex||{})})}).then(r=>r.json()).catch(()=>({ok:false})).then(r=>{if(!r.ok){SLMSG=r.error||'stream action failed';setTimeout(()=>{SLMSG='';gzDirty()},5000)}setTimeout(gzPoll,600)});
let SLMSG='';
function slBtn(x,y,w,label,sub,col,on,act,tip){X.beginPath();X.roundRect(x,y,w,32,16);X.fillStyle=on?col+'2e':'rgba(255,255,255,.05)';X.fill();X.strokeStyle=on?col:'rgba(255,255,255,.1)';X.lineWidth=1.2;X.stroke();
 if(HOLD&&act&&HOLD.k===act.k){const f=Math.min(1,(performance.now()-HOLD.t)/1200);X.fillStyle=col+'55';X.beginPath();X.roundRect(x,y,w*f,32,16);X.fill();gzDirty()}
 txt(label,x+w/2,y+(sub?14:20),on?'#fff':T.ink,F_(700,10),'center',w-12);if(sub)txt(sub,x+w/2,y+26,on?col:T.dim,F_(600,8.5),'center',w-12);if(act)arHit(x,y,w,32,act,tip);return x+w+6}
function gzStreamArm(fr){const L=LIVE;if(!L||BRK<=0.001)return;const fx=fxE(),bx=armX0(),xEnd=ARM_X0-16,a=Math.min(1,Math.max(0,(BRK-0.7)/0.3));if(a<=0)return;X.save();X.globalAlpha=a;
 // the STREAM nub at the bridge's end: opens the panel
 const nb={x:bx+8,y:fx<0.6?2:12,w:fx<0.6?150:118,h:fx<0.6?fr.ah-4:36},col=L.live?T.pink:L.recording?T.red:T.teal;X.beginPath();X.roundRect(nb.x,nb.y,nb.w,nb.h,nb.h/2);X.fillStyle=PANEL?col+'33':'rgba(8,7,20,.85)';X.fill();X.strokeStyle=col;X.lineWidth=1.2;X.stroke();
 if(fx<0.6){X.beginPath();X.arc(nb.x+12,nb.y+nb.h/2,3.5,0,7);X.fillStyle=col;X.fill();txt(L.live?'LIVE '+hms(L.uptime_s)+((L.twitch||{}).viewers>=0?' · '+L.twitch.viewers+' 👁':''):L.recording?'REC '+hms(L.rec_s):L.connected?'STREAM ▾':'STREAM · off',nb.x+22,nb.y+nb.h/2+4,col,F_(700,9),'left',nb.w-26)}
 else{spaced('STREAM',nb.x+16,nb.y+16,col,F_(700,10),2);txt(L.live?'● '+hms(L.uptime_s):L.recording?'● REC':L.connected?'ready':'not running',nb.x+16,nb.y+30,L.live||L.recording?col:T.dim,F_(600,9));txt(PANEL?'▴':'▾',nb.x+nb.w-16,nb.y+24,col,F_(700,12),'center')}
 arHit(nb.x,nb.y,nb.w,nb.h,{k:'panel'},[PANEL?'Close the stream panel':'Open the stream panel','chat · viewers · title · quick actions']);
 if(fx<0.6||!L.connected){if(fx>=0.6&&!L.connected){txt('Streamlabs Desktop is not running',nb.x+nb.w+16,35,T.dim,F_(500,11));slBtn(nb.x+nb.w+260,14,150,'OPEN STREAMLABS','',T.teal,false,{k:'sl',op:'launch'},['Starts Streamlabs Desktop'])}X.restore();return}
 let x=nb.x+nb.w+10;const y=14;
 x=slBtn(x,y,112,L.live?'● END':'GO LIVE',L.live?'hold':'hold to start',L.live?T.pink:T.green,L.live,{k:'slive'},[L.live?'Hold 1.2 s to end the stream':'Hold 1.2 s to go live'+(L.collection?' · '+L.collection:'')]);
 x=slBtn(x,y,80,L.recording?'● REC':'RECORD',L.recording?hms(L.rec_s):'',T.red,L.recording,{k:'sl',op:'record'},['Start / stop recording']);
 x=slBtn(x,y,80,'REPLAY',L.replay?'save clip':'buffer off',T.amber,L.replay,{k:'sl',op:'replay'},[L.replay?'Save the last replay':'Start the replay buffer']);x+=6;
 const mutes=Object.keys(L.muted||{}),mW=mutes.length*96,sc=(L.scenes||[]),scEnd=xEnd-mW-10;let shown=0;
 for(const n of sc){X.font=F_(600,10);const w=Math.min(150,Math.max(60,X.measureText(n).width+24));if(x+w>scEnd)break;const on=n===L.scene;X.beginPath();X.roundRect(x,y+3,w,26,13);X.fillStyle=on?'rgba(43,231,223,.18)':'rgba(255,255,255,.045)';X.fill();X.strokeStyle=on?T.teal:'rgba(255,255,255,.08)';X.stroke();
  txt(n,x+w/2,y+20,on?'#dffffd':T.mute,F_(600,10),'center',w-12);arHit(x,y+3,w,26,{k:'sl',op:'scene',ex:{scene:n}},[on?'On air: '+n:'Switch to '+n]);x+=w+5;shown++}
 if(shown<sc.length)txt('+'+(sc.length-shown),x+2,y+20,T.dim,F_(600,10));
 let mx=xEnd-mW;for(const m of mutes){const mu=L.muted[m];X.beginPath();X.roundRect(mx,y+3,90,26,13);X.fillStyle=mu?'rgba(255,90,106,.16)':'rgba(255,255,255,.045)';X.fill();X.strokeStyle=mu?T.red:'rgba(255,255,255,.08)';X.stroke();
  txt((mu?'✕ ':'♪ ')+m,mx+45,y+20,mu?T.red:T.ink,F_(600,9.5),'center',80);arHit(mx,y+3,90,26,{k:'sl',op:'mute',ex:{source:m}},[m+(mu?' is muted':' is live'),'click to '+(mu?'unmute':'mute')]);mx+=96}
 X.restore()}

// collapse menu: pills stacked above the corner ring
function gzMenu(fr){if(MENU&&performance.now()-MENUAT>8000)MENU=false;if(!MENU)return;const items=[['m:deploy','DEPLOYED'],['m:compact','COMPACT'],['m:hide','HIDDEN'],['w','PRIMARY'],['k','WEEK CARD'],['b','BOTTOM BAR'],['s','GAME SIDE'],['a','TOP BAR'],['st','STREAM BRIDGE']],w=170,x=2560-fr.sw-w-12;let y=1440-96-items.length*34;
 X.beginPath();X.roundRect(x-8,y-30,w+16,items.length*34+36,14);X.fillStyle='rgba(8,7,20,.95)';X.fill();X.strokeStyle='rgba(255,255,255,.1)';X.stroke();GZREG.push([[x-8,y-30],[x+w+8,y-30],[x+w+8,y+items.length*34+6],[x-8,y+items.length*34+6]]);spaced('GAME ZONE',x+4,y-12,T.teal,F_(700,8),1.4);txt('✕',x+w-6,y-10,T.mute,F_(600,12),'right');arHit(x+w-26,y-28,30,24,{k:'cmenu'},['Close']);
 for(const[k,l]of items){const md=k.startsWith('m:'),open=md?CT.mode===k.slice(2):k==='st'?CT.st!=='in':!CT[k],col=md?(open?T.amber:T.dim):open?T.teal:T.dim;X.beginPath();X.roundRect(x,y,w,28,14);X.fillStyle=open?(md?'rgba(246,199,95,.14)':'rgba(43,231,223,.12)'):'rgba(255,255,255,.04)';X.fill();X.strokeStyle=col+'99';X.lineWidth=1.2;X.stroke();
  txt(l,x+14,y+18,T.ink,F_(700,9.5));txt(md?(open?'●':''):open?'shown':'hidden',x+w-14,y+18,col,F_(600,9),'right');arHit(x,y,w,28,{k:'ct',key:k},[l,md?{deploy:'everything out',compact:'hub, bottom bar and island',hide:'thin edges and the mode grip'}[k.slice(2)]:open?'click to collapse':'click to show']);y+=md&&k==='m:hide'?42:34}}
// operator 19:29 PT: a grab pad on top of the game interface. It hangs under the arm at the bridge's leading end:
// drag sideways to pull the stream bridge out (or push it back in), drag down to drop the stream panel, click to toggle the bridge.
let GPAD=null;
function gzStreamAnchor(fr){const p=gzPaneValue('stream');return{x:fr.ax+(SL_X0+8-fr.ax)*p,y:(fr.ah+10)*p}}
function gzStreamStub(fr){if(!LIVE||CV.a>0.5)return;const a=gzStreamAnchor(fr),w=22,p=gzPaneValue('stream'),h=Math.max(1,p>.001?Math.min(fr.ah,580*p):fr.ah),x=a.x-w+2,y=a.y+20*gzPaneValue('stream'),act=GRB||GPADHOV,corner=Math.min(10,h/2),ridge=Math.min(20,h*.48),mount=Math.min(24,h);GPAD={x,y,w,h};   // operator 19:32 PT: on the panel's LEFT edge; pull toward the central display
 X.beginPath();X.moveTo(x+w+mount,y);X.lineTo(x+corner,y);X.arcTo(x,y,x,y+corner,corner);X.lineTo(x,y+h-corner);X.arcTo(x,y+h,x+corner,y+h,corner);X.lineTo(x+w+mount,y+h);X.closePath();
 const g0=ApertureUI.material(()=>{const g0=X.createLinearGradient(x,0,x+w,0);g0.addColorStop(0,act?'rgba(54,40,74,.98)':'rgba(29,22,36,.98)');g0.addColorStop(1,'rgba(31,23,39,.98)');return g0},T.glass);X.fillStyle=g0;X.fill();X.beginPath();X.moveTo(x+w+mount-2,y);X.lineTo(x+corner,y);X.arcTo(x,y,x,y+corner,corner);X.lineTo(x,y+h-corner);X.arcTo(x,y+h,x+corner,y+h,corner);X.lineTo(x+w+mount-2,y+h);X.strokeStyle=act?T.teal:'rgba(255,255,255,.14)';X.lineWidth=1;X.stroke();
 for(let i=0;i<3;i++){const rx=x+6+i*5;X.fillStyle=act?'rgba(43,231,223,.85)':'rgba(255,255,255,.3)';X.fillRect(rx,y+h/2-ridge/2,1.5,ridge)}   // slide-button ridges across the pull direction
 if(LIVE.live&&h>=24){X.beginPath();X.arc(x+11,y+h-7,2.5,0,7);X.fillStyle=T.pink;X.fill()}
 GZREG.push([[x-8,y],[x+w+mount,y],[x+w+mount,y+h+6],[x-8,y+h+6]]);arHit(x-8,y,w+8,h+6,null,[BRK>0.5?'Stream bridge':'Pull out the stream bridge','drag left toward the main display: bridge out · drag right: in · drag down: stream panel · click: toggle'])}
let GPADHOV=false;const inPad=(x,y)=>!!GPAD&&x>=GPAD.x-8&&x<=GPAD.x+GPAD.w&&y>=GPAD.y&&y<=GPAD.y+GPAD.h+6;
addEventListener('pointerdown',e=>{const x=e.clientX/SC,y=e.clientY/SC;if(!inPad(x,y))return;GRB={x0:x,y0:y,k0:BRK,moved:false};try{document.documentElement.setPointerCapture(e.pointerId)}catch(_){}e.preventDefault();gzDirty()});
addEventListener('pointermove',e=>{const x=e.clientX/SC,y=e.clientY/SC,h=inPad(x,y);if(h!==GPADHOV){GPADHOV=h;gzDirty()}if(!GRB)return;const dx=GRB.x0-x,dy=y-GRB.y0;if(Math.abs(dx)>6||Math.abs(dy)>6)GRB.moved=true;if(!GRB.moved)return;
 FXON=true;fxLeave=0;try{TIP.style.display='none'}catch(_){}BRK=Math.max(0,Math.min(1,GRB.k0+dx/(ARM_X0-SL_X0)));if(dy>50){if(BRK<0.99)BRK=Math.min(1,BRK+0.08);PANEL=true}else if(dy<-20)PANEL=false;gzDirty()});
addEventListener('pointerup',e=>{if(!GRB)return;const g0=GRB;GRB=null;try{document.documentElement.releasePointerCapture(e.pointerId)}catch(_){}
 if(!g0.moved){CT.st=BRK>0.5?'in':'out';if(CT.st==='in')PANEL=false}else{CT.st=(BRK>0.5||PANEL)?'out':'in';if(CT.st==='in')PANEL=false}cSave();gzDirty()});
function spk(x,y,w,h,v,col){if(v.length<2)return;const mx=Math.max(...v),mn=Math.min(...v);X.beginPath();v.forEach((q,i)=>{const xx=x+w*i/(v.length-1),yy=y+h-h*(q-mn)/((mx-mn)||1);i?X.lineTo(xx,yy):X.moveTo(xx,yy)});X.strokeStyle=col;X.lineWidth=1.4;X.stroke();X.lineTo(x+w,y+h);X.lineTo(x,y+h);X.closePath();X.fillStyle=col+'22';X.fill()}
function gzPanelBody(fr){if(!LIVE)return;const L=LIVE,tw=L.twitch||{},pf=L.perf||{},anchor=gzStreamAnchor(fr),x=anchor.x,y=anchor.y,w=900,h=600,P=new Path2D();P.roundRect(x,y,w,h,18);
 const g0=ApertureUI.material(()=>{const g0=X.createLinearGradient(0,y,0,y+h);g0.addColorStop(0,'rgba(31,23,39,.98)');g0.addColorStop(1,'rgba(27,20,34,.98)');return g0},T.glass);X.fillStyle=g0;X.fill(P);X.strokeStyle=(L.live?T.pink:T.teal)+'88';X.lineWidth=1.2;X.stroke(P);GZREG.push([[x,y],[x+w,y],[x+w,y+h],[x,y+h]]);
 // a short neck joining the panel to the nub, like the bridges
 X.fillStyle='rgba(31,23,39,.98)';X.fillRect(fr.ax+30,fr.ah-2,60,14);
 // header: viewers, uptime, title, category
 const vx=x+22,vy=y+24;txt(tw.viewers>=0?String(tw.viewers):'—',vx,vy+34,tw.viewers>=0?T.ink:T.dim,F_(700,40));spaced('VIEWERS',vx,vy+52,T.dim,F_(700,8),1.2);spk(vx+120,vy+6,170,44,VH,T.pink);
 txt(L.live?'LIVE · '+hms(L.uptime_s):L.recording?'RECORDING · '+hms(L.rec_s):'OFFLINE',vx+120,vy+66,L.live?T.pink:L.recording?T.red:T.dim,F_(700,10));
 const tx=vx+320;spaced('TITLE',tx,vy+4,T.dim,F_(700,7.5),1);txt(tw.title||(tw.linked?(L.live?'…':'shown when live'):'link Twitch to see the live title'),tx,vy+22,tw.title?T.ink:T.dim,F_(600,14),'left',w-360);
 spaced('CATEGORY',tx,vy+44,T.dim,F_(700,7.5),1);txt(tw.game||'—',tx,vy+62,tw.game?T.teal:T.dim,F_(600,12),'left',260);spaced('SCENE',tx+290,vy+44,T.dim,F_(700,7.5),1);txt(L.scene||'—',tx+290,vy+62,T.ink,F_(600,12),'left',220);
 const cl={x:x+w-34,y:y+12,w:22,h:22};txt('✕',cl.x+11,cl.y+16,T.mute,F_(600,13),'center');arHit(cl.x,cl.y,cl.w,cl.h,{k:'panel'},['Close']);
 X.fillStyle='rgba(255,255,255,.07)';X.fillRect(x+18,y+108,w-36,1);
 // chat (left)
 const cx=x+22,cy=y+124,cw=520,ch=h-140;spaced('CHAT',cx,cy+10,T.vio,F_(700,9),1.4);txt(tw.channel?'#'+tw.channel+' · read only':'',cx+cw,cy+10,T.dim,F_(500,9),'right');
 X.beginPath();X.roundRect(cx,cy+20,cw,ch-24,12);X.fillStyle='rgba(8,7,20,.6)';X.fill();
 if(!tw.channel)arCalm({pts:[[cx,cy+20],[cx+cw,cy+20],[cx+cw,cy+120],[cx,cy+120]],bb:{x0:cx,y0:cy+20,x1:cx+cw,y1:cy+120}},cy+50,'chat needs your Twitch channel: link Twitch, or put the name in fan\\config\\twitch-channel.txt');
 else if(!CHAT.length)txt(CHWS?'connected · waiting for the first message':'connecting to chat…',cx+16,cy+52,T.dim,F_(500,11));
 else{X.save();X.beginPath();X.rect(cx,cy+20,cw,ch-24);X.clip();let yy=cy+ch-18;X.font=F_(500,12);
  for(let i=CHAT.length-1;i>=0&&yy>cy+30;i--){const m=CHAT[i],nm=m.n+':',nw=(X.font=F_(700,12),X.measureText(nm).width),words=m.t.split(' '),lines=[];let cur='',first=true;X.font=F_(500,12);
   for(const wd of words){const lim=first?cw-32-nw-6:cw-32;const t2=cur?cur+' '+wd:wd;if(X.measureText(t2).width>lim&&cur){lines.push(cur);cur=wd;first=false}else cur=t2}lines.push(cur);
   const hgt=lines.length*17;yy-=hgt;let ly=yy+13;txt(nm,cx+16,ly,m.c||T.teal,F_(700,12));if(m.mod){X.fillStyle=T.green;X.fillRect(cx+8,ly-9,3,10)}
   lines.forEach((l2,k)=>{txt(l2,k?cx+16:cx+16+nw+6,ly,T.ink,F_(500,12));ly+=17});yy-=6}X.restore()}
 // quick actions (right)
 const qx=cx+cw+24,qw=w-(qx-x)-22;let qy=cy;spaced('QUICK ACTIONS',qx,qy+10,T.amber,F_(700,9),1.4);qy+=22;
 const sc=L.scenes||[],fs=re=>sc.find(n=>re.test(n)),run=GAMES.find(G=>(g(G.id)||{}).running),mic=Object.keys(L.muted||{}).find(m=>/mic/i.test(m));
 const Q2=[[L.live?'● END STREAM':'GO LIVE',L.live?'hold 1.2 s':'hold 1.2 s',L.live?T.pink:T.green,L.live,{k:'slive'}],[L.recording?'● STOP REC':'RECORD','',T.red,L.recording,{k:'sl',op:'record'}],
  ['SAVE REPLAY',L.replay?'last 30 s+':'starts buffer',T.amber,false,{k:'sl',op:'replay'}],mic?[(L.muted[mic]?'UNMUTE':'MUTE')+' MIC',mic,T.red,!!L.muted[mic],{k:'sl',op:'mute',ex:{source:mic}}]:null,
  fs(/brb|be right back/i)?['BRB',fs(/brb|be right back/i),T.vio,L.scene===fs(/brb|be right back/i),{k:'sl',op:'scene',ex:{scene:fs(/brb|be right back/i)}}]:null,
  fs(/start/i)?['STARTING',fs(/start/i),T.teal,L.scene===fs(/start/i),{k:'sl',op:'scene',ex:{scene:fs(/start/i)}}]:null,fs(/end/i)?['ENDING',fs(/end/i),T.teal,L.scene===fs(/end/i),{k:'sl',op:'scene',ex:{scene:fs(/end/i)}}]:null,
  run?['SET TITLE',run.name,T.vio,false,{k:'sl',op:'title',ex:{key:run.id}}]:null,['DIRECTOR',L.director?'auto scenes':'manual',T.vio,L.director,{k:'sl',op:'director'}],
  ['STUDIO',L.studio?'on':'off',T.teal,L.studio,{k:'sl',op:'studio'}],L.studio?['TAKE','to preview',T.teal,false,{k:'sl',op:'transition'}]:null,!tw.linked?['LINK TWITCH','viewers · title',T.vio,false,{k:'sl',op:'twitchlink'}]:null].filter(Boolean);
 const bw=(qw-8)/2;Q2.forEach((b,i)=>{const bx=qx+(i%2)*(bw+8),by=qy+Math.floor(i/2)*42;slBtn(bx,by,bw,b[0],b[1],b[2],b[3],b[4],[b[0]+(b[1]?' · '+b[1]:'')])});qy+=Math.ceil(Q2.length/2)*42+10;
 // health
 spaced('HEALTH',qx,qy+10,T.teal,F_(700,9),1.4);txt(pf.kbps>=0?Math.round(pf.kbps)+' kb/s':'—',qx+qw,qy+10,T.ink,F_(600,11),'right');qy+=20;spk(qx,qy,qw,40,KH,T.teal);qy+=50;
 arKV({pts:[[qx,qy],[qx+qw,qy],[qx+qw,qy+90],[qx,qy+90]],bb:{x0:qx,y0:qy,x1:qx+qw,y1:qy+90}},qy+16,[['dropped',pf.drop_pct>=0?num(pf.drop_pct,1)+'% · '+pf.drop_n:'—',pf.drop_pct>1?T.amber:T.green],['fps',pf.fps>=0?String(Math.round(pf.fps)):'—'],['Streamlabs cpu',pf.cpu>=0?num(pf.cpu,1)+'%':'—']],17)}
function gzWeek(c,y){const m=WK_MODES[WKM];y=wkTop(c,y);if(!GB||!GB.week)return arCalm(c,y+6,'week history builds as you play');
 return m==='top'?wkTopGames(c,y):m==='when'?wkWhen(c,y):m==='streak'?wkStreak(c,y):wkBars(c,y)}
// ---------- drawing ----------
function gzMat2(P,x,y,w,h){const g0=ApertureUI.material(()=>{const g0=X.createLinearGradient(0,y,0,y+Math.min(h,140));g0.addColorStop(0,'rgba(31,23,39,.97)');g0.addColorStop(1,'rgba(27,20,34,.97)');return g0},T.glass);X.fillStyle=g0;X.fill(P);X.strokeStyle='rgba(255,255,255,.08)';X.lineWidth=1;X.stroke(P)}
function gzIco(id,glyph,x,y,sz,c){const im=id?iconImg(id):null;X.save();X.beginPath();X.roundRect(x,y,sz,sz,sz*.26);X.fillStyle='rgba(255,255,255,.06)';X.fill();X.clip();if(im)X.drawImage(im,x,y,sz,sz);else txt(glyph?String(glyph).slice(0,2):'•',x+sz/2,y+sz*.66,c||T.mute,F_(700,Math.round(sz*.42)),'center');X.restore()}
// one frame path: bar (bottom) + spine (right) + arm (top), rounded at every joint like the rest of the desk
function gzFrame(k){const fx=fxE(),RAIL_Y=BAR_Y-RAIL_H+(1440-12-(BAR_Y-RAIL_H))*GE(CV.b),sw=SP_W0*(1-.45*CV.s)+(SP_W1-SP_W0)*fx*(1-CV.s),ah=ARM_H0*(1-.45*CV.a)+(ARM_H1-ARM_H0)*fx*(1-CV.a),ax=2560-(2560-armX0())*k.arm,spTop=ah+(RAIL_Y-ah)*(1-k.sp),bx=GZR-30-(GZR-GZH)*GE(CV.w),bx1=bx+(2560-bx)*k.bar,bxs=bx-34*(1-GE(CV.w))-(GZH+2)*GE(CV.w),pts=[];
 if(k.bar<=0.001)return null;if(k.sp>0.001&&k.bar>0.999){if(k.arm>0.001)pts.push([ax,0],[2600,0]);else pts.push([2560-sw,spTop],[2600,spTop]);pts.push([2600,1480],[bxs,1480],[bxs,RAIL_Y],[2560-sw,RAIL_Y]);if(k.arm>0.001)pts.push([2560-sw,ah],[ax,ah]);}
 else pts.push([bxs,RAIL_Y],[bx1,RAIL_Y],[bx1,1480],[bxs,1480]);const P=arPath(pts,Math.min(22,(1440-RAIL_Y)/2,sw/2+2));gzMat2(P,bxs,0,2560-bxs,1440);return{sw,ah,ax,spTop,bx,bx1,pts,railY:RAIL_Y}}
// ce 2026-12-15 operator 13:36 PT: the island waits for a deliberate hover (420 ms) before opening, grows over 300 ms, fades its list in
// only once it has room, and opens smaller (680 wide, at most 5 rows). Leaving closes it after 260 ms.
function gzIsland(fr){const ev=gzEvents(),now=performance.now();ISLN=ev.length;if(ev.length&&now-islAt>6000&&ISLK<0.02){ISL=(ISL+1)%ev.length;islAt=now}const e=ev[ISL%Math.max(1,ev.length)],q=ISLK<.5?4*ISLK*ISLK*ISLK:1-Math.pow(-2*ISLK+2,3)/2;
 const n=Math.min(ev.length,5),cx=(fr.bx+2560-fr.sw)/2+40,w=560+120*q,h=40+(44+n*30-40)*q,x=cx-w/2,y=BAR_Y+8+40-h;
 X.beginPath();X.roundRect(x,y,w,h,20);X.fillStyle='rgba(8,7,20,.96)';X.fill();X.strokeStyle=e?e.c+'99':'rgba(255,255,255,.1)';X.lineWidth=1.2;X.stroke();GZREG.push([[x,y],[x+w,y],[x+w,y+h],[x,y+h]]);ISLR={x,y,w,h};
 if(!e){txt('quiet · no game activity',cx,y+25,T.dim,F_(500,11),'center');return}
 X.save();X.beginPath();X.roundRect(x,y,w,h,20);X.clip();
 const row=(q2,yy,big)=>{gzIco(q2.icon,q2.g||ini(q2.t),x+12,yy,big?26:20,q2.c);txt(q2.t,x+(big?48:40),yy+(big?11:9),T.ink,F_(600,big?12:10.5),'left',w-(big?190:120));txt(q2.d,x+(big?48:40),yy+(big?24:19),q2.c,F_(500,big?9.5:9),'left',w-(big?190:120))};
 const a0=Math.max(0,1-q*2.4);if(a0>0){X.globalAlpha*=a0;row(e,y+h-33,true);txt((ISL%ev.length+1)+' / '+ev.length,x+w-14,y+h-15,T.dim,F_(600,9),'right');for(let i=0;i<Math.min(ev.length,8);i++){X.beginPath();X.arc(x+w-70+i*7,y+h-7,2,0,7);X.fillStyle=i===ISL%ev.length?e.c:'rgba(255,255,255,.15)';X.fill()}X.globalAlpha/=a0}
 const a1=Math.max(0,(q-.62)/.38);if(a1>0){X.globalAlpha*=a1;spaced('LIVE',x+14,y+20,T.teal,F_(700,8.5),1.4);txt(ev.length>n?n+' of '+ev.length:'games · news · friends · chat',x+w-14,y+20,T.dim,F_(500,9),'right');ev.slice(0,n).forEach((q2,i)=>row(q2,y+32+i*30,false));X.globalAlpha/=a1}
 X.restore()}
function gzCorner(fr){const s=STEAM,run=GAMES.find(G=>(g(G.id)||{}).running),st=run?g(run.id):null,cx=2560-fr.sw/2-Math.max(0,40-fr.sw/2),cy=1440-42,r=34;   // lower-right corner complication: session ring + local time
 X.beginPath();X.arc(cx,cy,r+6,0,7);X.fillStyle='rgba(27,20,34,.98)';X.fill();X.strokeStyle='rgba(255,255,255,.08)';X.stroke();X.beginPath();X.arc(cx,cy,r,0,7);X.strokeStyle='rgba(255,255,255,.07)';X.lineWidth=4;X.stroke();
 const ses=st&&st.since?Date.now()/1e3-st.since:0;if(ses){X.beginPath();X.arc(cx,cy,r,-Math.PI/2,-Math.PI/2+2*Math.PI*Math.min(1,ses/7200));X.strokeStyle=T.green;X.lineCap='round';X.stroke();X.lineCap='butt'}
 txt(new Date().toLocaleTimeString([],{hour:'numeric',minute:'2-digit'}).replace(/\s?[AP]M/i,''),cx,cy+3,T.ink,F_(600,13),'center');txt(ses?dur(ses):'session',cx,cy+16,ses?T.green:T.dim,F_(600,7.5),'center');
 GZREG.push(Array.from({length:24},(_,i)=>[cx+(r+6)*Math.cos(i/24*2*Math.PI),cy+(r+6)*Math.sin(i/24*2*Math.PI)]));arHit(cx-r,cy-r,2*r,2*r,{k:'cmenu'},['Session',ses?dur(ses)+' on '+run.name:'no game running','click: show / hide parts of the game zone']);return cx}
function gzArmContent(fr){const fx=fxE();if(fx<0.6)return;const s=STEAM,run=GAMES.filter(G=>(g(G.id)||{}).running),sr=s&&s.running_appid?s.running_name:null,p=PCX;X.save();X.globalAlpha=Math.min(1,(fx-0.6)/0.4);let x=Math.max(fr.ax,ARM_X0)+22;if(fr.ax<ARM_X0-10){X.fillStyle='rgba(255,255,255,.08)';X.fillRect(ARM_X0+4,12,1,36)}
 spaced('GAMES',x,36,T.teal,F_(700,12),3);x+=96;x=gzChip(x,17,170,'NOW PLAYING',sr||(run[0]&&run[0].name)||'nothing',sr||run.length?T.amber:T.dim);x=gzChip(x,17,100,'TODAY',dur(gameToday())||'0 min');
 const dl=((s&&s.downloads)||[]),dla=dl.filter(a=>a.dl_pct!=null);x=gzChip(x,17,170,'DOWNLOADS',dla.length?dla[0].name+' '+dla[0].dl_pct+'%'+(dl.length>1?' · +'+(dl.length-1):''):dl.length?dl.length+' queued':'none',dla.length?T.amber:T.dim);
 const xLim=2560-fr.sw-150-132;if(x+130<xLim)x=gzChip(x,17,124,'LIBRARY',s&&s.library?s.library.length+' games':null);if(x+118<xLim)x=gzChip(x,17,112,'GPU',p?num(p.gpu_pct)+'% · '+num(p.gpu_c)+'°':null,T.teal);if(x+110<xLim)x=gzChip(x,17,104,'CPU',p?num(p.cpu_c)+'° · '+num(p.cpu_w)+' W':null,T.vio);
 {const lb={x:2560-fr.sw-138-132,y:16,w:124,h:28};X.beginPath();X.roundRect(lb.x,lb.y,lb.w,lb.h,14);X.fillStyle=LPANEL?'rgba(246,199,95,.16)':'rgba(255,255,255,.05)';X.fill();X.strokeStyle=LPANEL?T.amber:'rgba(255,255,255,.1)';X.lineWidth=1;X.stroke();txt('▦ Launchers'+(LCH.filter(l=>l.running).length?' · '+LCH.filter(l=>l.running).length:''),lb.x+lb.w/2,lb.y+18,LPANEL?'#fff3d6':T.mute,F_(600,10),'center');arHit(lb.x,lb.y,lb.w,lb.h,{k:'lpanel'},['Game launchers','Steam, Battle.net, EA, EVE, Wargaming, Xbox ...'])}
 const zb={x:2560-fr.sw-138,y:16,w:124,h:28};X.beginPath();X.roundRect(zb.x,zb.y,zb.w,zb.h,14);X.fillStyle=ZONE&&ZONE.in_zone?'rgba(43,231,223,.16)':'rgba(255,255,255,.05)';X.fill();X.strokeStyle=ZONE&&ZONE.in_zone?T.teal:'rgba(255,255,255,.1)';X.stroke();
 txt(ZMSG?'Steam: retry':ZONE&&ZONE.in_zone?'⧉ Steam docked':'⧉ Steam here',zb.x+zb.w/2,zb.y+18,ZONE&&ZONE.in_zone?'#dffffd':T.mute,F_(600,10),'center');arHit(zb.x,zb.y,zb.w,zb.h,{k:'dock'},['Steam in the game zone',ZMSG||'moves the Steam window into the open area of this monitor']);X.restore()}
function gzSpineContent(fr){const fx=fxE();if(fx<0.7)return;X.save();X.globalAlpha=Math.min(1,(fx-0.7)/0.3);
 for(const G of GAMES){const st=g(G.id)||{},y=gzGy(G)+46;txt(st.today_s?dur(st.today_s):'—',2560-fr.sw/2,y,st.running?T.green:st.today_s?T.ink:T.dim,F_(600,9.5),'center')}
 const tot=gameToday(),goal=(GB&&GB.goal_s)||7200,y0=gzGy({id:'add'})+70,x0=2560-fr.sw+12,w0=fr.sw-24;spaced('TODAY',x0,y0,T.dim,F_(700,7),1);txt(dur(tot)||'0 min',x0,y0+15,T.ink,F_(600,10.5),'left',w0);X.fillStyle='rgba(255,255,255,.08)';X.fillRect(x0,y0+22,w0,4);X.fillStyle=T.amber;X.fillRect(x0,y0+22,w0*Math.min(1,tot/goal),4);
 const p=PCX;if(p){spaced('DESK',x0,y0+48,T.dim,F_(700,7),1);txt(num(p.load_w)+' W',x0,y0+63,T.ink,F_(600,10.5));txt(num(p.water_est_c,1)+'° loop',x0,y0+77,T.mute,F_(500,9))}X.restore()}
// ---------- game discs: a corner peeks past the edge at rest; hover pushes them out with the spine ----------
const gzGy=G=>({factorio:150,rimworld:270,starwright:390,msfs:510,racer:630,add:750})[G.id]||G.y;
function gzGadgets(fr){const fx=fxE()*(1-CV.s),cx0=2560+38-DISC_PEEK*(1-CV.s)+CV.s*14,cx=cx0-(cx0-(2560-SP_W1/2+2))*fx;gzSockets(fr,cx);for(const G of GAMES.concat([{id:'add',name:'Add game',c:'#9b96b8'}])){const n=$('n-'+G.id);if(!n)continue;n.style.left=cx+'px';n.style.top=gzGy(G)+'px';G.y=gzGy(G);
  n.style.clipPath='none';if(G.id==='add')continue;const sa=steamFor(G),img=n.querySelector('img.gi');if(sa&&img&&img.dataset.a!==sa.appid){img.dataset.a=sa.appid;img.src='/constellation/steam/icon?appid='+sa.appid;img.onload=()=>{img.style.display='block';const gl=n.querySelector('svg .glyph');if(gl)gl.style.display='none'}}}
 for(const G of GAMES.concat([{id:'add'}]))GZREG.push(Array.from({length:16},(_,i)=>[cx+40*Math.cos(i/16*2*Math.PI),gzGy(G)+40*Math.sin(i/16*2*Math.PI)]))}
// ---------- cards in the wedge ----------
function gzCards(){const s=STEAM,run=GAMES.filter(G=>(g(G.id)||{}).running),sr=s&&s.running_appid?s.running_name:null;
 return{
 shelf:{label:'SHELF',c:T.vio,sub:'PINNED',f:(c,y)=>{if(!s)return arCalm(c,y+6,'Steam source not connected');return gzShelfBloom(c,y+2,s)}},   // ce 2026-12-15 operator 13:17 PT: pinned favourites as a bloom, + to pin
 week:{label:WK_LAB[WK_MODES[WKM]][0],c:T.teal,sub:WK_LAB[WK_MODES[WKM]][1],f:(c,y)=>gzWeek(c,y)},   // ce 2026-12-15 operator 13:36 PT: idle-cycling stat modes
 nowOld:{label:'NOW',c:T.amber,sub:sr||run.length?'PLAYING':'',f:(c,y)=>{const G0=run[0],st=G0?g(G0.id):null,nm=sr||(G0&&G0.name),sp=arSpan(c.pts,y,y+40,10);if(!sp)return y;
   if(nm){txt(nm,sp[0],y+13,T.ink,F_(600,13),'left',sp[1]-sp[0]);txt(st&&st.since?'session '+dur(Date.now()/1e3-st.since):'running',sp[0],y+28,T.amber,F_(600,10));y+=40}else{const last=s&&s.recent&&s.recent[0];y=arKV(c,y+10,[['nothing running',null],last?['last played',last.name]:['',''],last?['when',ago(last.last)]:['','']].filter(r=>r[0]),16)}
   return arKV(c,y+4,[['today',dur(gameToday())||'0 min']],16)}},
 recent:{label:'RECENT',c:T.vio,sub:'STEAM',f:(c,y)=>{if(!s)return arCalm(c,y+6,'Steam source not connected');return arTiles(c,y+2,(s.recent||[]).slice(0,9).map(a=>({n:a.name,icon:'steam:'+a.appid,on:a.appid==s.running_appid,tip:(ago(a.last)||'')+(a.minutes?' · '+arDur(a.minutes*60)+' total':'')})),26,54,2)}}}}
// ce 2026-12-15 operator 13:36 PT: the corner hub stops repeating playtime (the rail, week card and session ring already show it).
// Centre: continue the last game (press and hold, ring timer); while a game runs it shows that game and its session. Around it:
// system headroom (GPU inner arc, CPU outer arc). Upper-left: PARTY UP (hold: launch the last game and open Steam friends to invite;
// turns green with a count when friends are in the same game). Lower-right: DIRECTOR quick start (hold: run the show sequence for
// that game, e.g. the Concorde flight; hold again while it runs to stop it).
function gzHub(c){const s=STEAM,p=PCX,now=performance.now(),H=hubState(),cx=44,cy=1440-44,r=30;
 const arc=(rr,f,col,lw)=>{X.beginPath();X.arc(cx,cy,rr,0,7);X.strokeStyle='rgba(255,255,255,.05)';X.lineWidth=lw;X.stroke();if(f>0){X.beginPath();X.arc(cx,cy,rr,-Math.PI/2,-Math.PI/2+2*Math.PI*Math.min(1,f));X.strokeStyle=col;X.lineCap='round';X.stroke();X.lineCap='butt'}};
 const lc=f=>f>=.95?T.red:f>=.85?T.amber:null,gp=p&&p.gpu_pct>=0?p.gpu_pct/100:0,cp=p&&p.cpu_pct>=0?p.cpu_pct/100:0;
 X.save();X.globalAlpha*=.8;arc(r+5,gp,lc(gp)||T.teal,2);arc(r+9,cp,lc(cp)||'#9b7bff',2);X.restore();
 if(H.party.length){X.beginPath();X.arc(cx,cy,r+14,0,7);X.strokeStyle='rgba(87,226,139,.35)';X.lineWidth=1;X.stroke()}
 X.save();X.beginPath();X.arc(cx,cy,r,0,7);X.fillStyle='#221b29';X.fill();X.clip();const hold=hubHoldFrac('cont'),im=H.ap?iconImg('steam:'+H.ap):null;
 if(im){X.globalAlpha*=hold>0?1-.45*hold:H.running?1:.82;X.drawImage(im,cx-r,cy-r,2*r,2*r)}else txt(H.name?ini(H.name):'—',cx,cy+5,H.name?HUE(H.name):T.dim,F_(700,13),'center');X.restore();
 X.beginPath();X.arc(cx,cy,r,0,7);X.strokeStyle=H.running?T.green:'rgba(252,249,255,.28)';X.lineWidth=H.running?2:1.2;X.stroke();
 if(H.running&&H.ses){X.beginPath();X.arc(cx,cy,r+1,-Math.PI/2,-Math.PI/2+2*Math.PI*Math.min(1,H.ses/7200));X.strokeStyle=T.green;X.lineWidth=2.5;X.lineCap='round';X.stroke();X.lineCap='butt'}
 if(hold>0)hubRing(cx,cy,r+1,hold);else if(!H.running&&H.ap){X.beginPath();X.moveTo(cx-5,cy-7);X.lineTo(cx+8,cy);X.lineTo(cx-5,cy+7);X.closePath();X.fillStyle='rgba(252,249,255,.75)';X.fill()}
 if(hubFired('cont'))txt('starting',cx,cy-r-16,T.teal,F_(700,8),'center');
 const hr=p?['GPU '+num(p.gpu_pct)+'% · '+num(p.gpu_c)+'°  ·  CPU '+num(p.cpu_pct)+'% · '+num(p.cpu_c)+'°',(gp>=.95||cp>=.95)?'no headroom for a heavy game':(gp>=.85||cp>=.85)?'busy':'headroom for a heavy game']:['PC sensors not connected',''];
 arHit(cx-r,cy-r,2*r,2*r,H.running?null:H.ap?{k:'hubh',w:'cont',x:cx,y:cy,r}:null,H.running?[H.name+' · playing','session '+(dur(H.ses)||'just started'),...hr]:H.ap?['Continue '+H.name,'press and hold to play',...hr]:['Nothing played yet','pin or play a game to fill this',...hr]);
 // party up
 {const bx=14,by=1440-99,br=13,f=hubHoldFrac('party'),n=H.party.length;X.beginPath();X.arc(bx,by,br,0,7);X.fillStyle=n?'rgba(87,226,139,.18)':'#221b29';X.fill();X.strokeStyle=n?T.green:'rgba(155,130,159,.55)';X.lineWidth=1.2;X.stroke();
  X.fillStyle=n?T.green:'#cdc5de';for(const[dx,sz]of[[-3.5,1],[3.5,.85]]){X.beginPath();X.arc(bx+dx,by-3,2.6*sz,0,7);X.fill();X.beginPath();X.ellipse(bx+dx,by+4.5,4.4*sz,3*sz,0,Math.PI,0);X.fill()}
  if(n){X.beginPath();X.arc(bx+br*.7,by-br*.7,6,0,7);X.fillStyle=T.green;X.fill();txt(String(n),bx+br*.7,by-br*.7+3,'#0d1a12',F_(800,8),'center')}
  if(f>0)hubRing(bx,by,br+2,f);if(hubFired('party'))txt('party up',bx+br+6,by+4,T.teal,F_(700,8),'left');
  arHit(bx-br,by-br,2*br,2*br,{k:'hubh',w:'party',x:bx,y:by,r:br},['Party up',(H.running||!H.ap?'press and hold: open Steam friends to invite':'press and hold: launch '+H.name+' and open Steam friends to invite'),...(n?['in '+(H.name||'your game')+': '+H.party.map(f=>f.name).slice(0,4).join(', ')]:[gzSoc()?'no friends in your game right now':'friends: Steam source not connected'])])}
 // director quick start
 {const bx=99,by=1440-14,br=13,f=hubHoldFrac('dir'),sh=hubShow(H),run=GZSH&&GZSH.show_running;X.beginPath();X.arc(bx,by,br,0,7);X.fillStyle=run?'rgba(246,199,95,.18)':'#221b29';X.fill();X.strokeStyle=run?T.amber:'rgba(155,130,159,.55)';X.lineWidth=1.2;X.stroke();
  if(run){X.fillStyle=T.amber;X.fillRect(bx-4,by-4,8,8)}else{X.beginPath();X.moveTo(bx-3.5,by-5.5);X.lineTo(bx+6,by);X.lineTo(bx-3.5,by+5.5);X.closePath();X.fillStyle='#cdc5de';X.fill();X.fillRect(bx-7,by-5.5,1.6,11)}
  if(f>0)hubRing(bx,by,br+2,f);if(hubFired('dir'))txt(run?'stopping':'starting',bx,by-br-6,T.teal,F_(700,8),'center');
  arHit(bx-br,by-br,2*br,2*br,sh||run?{k:'hubh',w:'dir',x:bx,y:by,r:br,id:run||sh.id}:null,run?['Director · running '+run,'press and hold to stop the sequence']:sh?['Director · '+sh.title,'press and hold to run the full sequence']:['Director','no show sequences found'])}}
// ---------- frame loop ----------
var GZD=true;function gzDirty(){GZD=ApertureUI.markDirty()}
var GZREG=[],ISLR=null;
function gzDraw(){const now=performance.now();if((FXON||gzConnectedHold())!==(FX>0.5)||(FX>0&&FX<1))GZD=true;const tf=FXON||gzConnectedHold()?1:0;FX+=(tf-FX)*Math.min(1,(now-(FXT||now))/170);FXT=now;if(Math.abs(FX-tf)<0.002)FX=tf;
 brStep(now);const pm=gzPaneStep(now);flyTrack();if(GZ_PENDING_FLY&&GZ_ASSEMBLY.sample(now).sp>.999){const p=GZ_PENDING_FLY;GZ_PENDING_FLY=null;openCompact(p.id,p.target);}if(!GZ_REQUESTED&&!gzConnectedHold()&&GZ_ASSEMBLY.retarget(false,now)){WAKEF=false;WT=now;GZD=true;}const cm=cStep(now);const k=gzK(),moving=pm||FLYMOVING||FLYCLOSING||cm||GZ_ASSEMBLY.moving(now)||islStep(now)||(BRK>0&&BRK<1)||(PANEL&&LIVE&&LIVE.live);if(!GZD&&!moving)return;GZD=false;
 const full=ZONE&&ZONE.fullscreen,zk=ZONE&&ZONE.in_zone?0.62:1;   // fullscreen game here: back off entirely; Steam docked in the zone: the wedge shrinks
 const dpr=devicePixelRatio||1,w=Math.round(innerWidth*dpr),h=Math.round(innerHeight*dpr);if(gcv.width!==w||gcv.height!==h){gcv.width=w;gcv.height=h}
 X.setTransform(1,0,0,1,0,0);X.clearRect(0,0,w,h);if(Q.get('sample')&&Q.get('bg')!=='0'){X.fillStyle=T.bg;X.fillRect(0,0,w,h)}const s0=SC*dpr;X.setTransform(s0,0,0,s0,0,0);AHIT=[];GZREG=[];ISLR=null;GPAD=null;lowerGrip.style.display='none';
 const gd=$('gads');if(full){gd.style.opacity=0;gd.style.pointerEvents='none';sendRegion();return}gd.style.opacity=k.sp>.999?'1':'0';gd.style.pointerEvents=k.sp>.999?'auto':'none';gd.inert=k.sp<=.999;
 /* operator 2026-12-11 17:07 PT: no structural link bars over the game wedge */const fr=gzFrame(k);if(fr){GZREG.push(fr.pts.map(q=>[Math.min(2560,q[0]),Math.min(1440,q[1])]));if(k.bar>0.98){if(CV.b<0.35){X.save();X.globalAlpha=1-CV.b/0.35;gzRail(fr);gzIsland(fr);gzRow(fr);X.restore()}}if(k.arm>0.9){if(CV.a<0.35){gzArmContent(fr);gzStreamArm(fr)}gzPanel(fr);gzLaunchers(fr);gzStreamStub(fr)}if(k.sp>.999){if(CV.s<0.35)gzSpineContent(fr);gzGadgets(fr)}if(k.bar>0.98){gzCorner(fr);gzMenu(fr);gzLowerGrip(fr,k)}}
 const M=gzCards();gzBridges(k,zk);for(const c of GZ_CELLS){const kk=gzCellK(c,k);if(kk<=0.001)continue;X.save();X.globalAlpha=kk;const sc=(RMO?1:0.9+0.1*kk)*zk;X.translate(GZO.x*(1-sc),GZO.y*(1-sc));X.scale(sc,sc);
  const bb=c.bb,gr=ApertureUI.material(()=>{const gr=X.createRadialGradient(bb.x0,bb.y1,0,bb.x0,bb.y1,Math.max(bb.x1-bb.x0,bb.y1-bb.y0)*1.1);gr.addColorStop(0,'rgba(31,23,39,.97)');gr.addColorStop(.6,'rgba(27,20,34,.96)');gr.addColorStop(1,'rgba(27,20,34,.96)');return gr},T.glass);
  const card=M[c.id]||{label:'',c:T.amber};X.fillStyle=gr;X.fill(c.path);X.globalAlpha=kk;X.strokeStyle='rgba(155,130,159,.36)';X.lineWidth=1.25;X.stroke(c.path);/* ce 2026-12-15 operator 09:45: services-cluster hairline; accent stays on the title */
  if(kk>0.85){X.save();X.clip(c.path);if(c.id==='hub')gzHub(c);else{let y=arHead(c,card,bb.y0+10);for(let dy=14;y==null&&dy<200;dy+=14)y=arHead(c,card,bb.y0+10+dy);try{if(y!=null)card.f(c,y+4)}catch(e){if(!window.__gzErr){window.__gzErr=1;console.error(c.id,e)}}}X.restore()}
  X.restore();GZREG.push(c.pts.map(q=>[Math.round(q[0]*sc),Math.round(GZO.y-(GZO.y-q[1])*sc)]))}
 if(fr)gzDockFillet(fr,k,zk);flyTrack();gzPublishHold();sendRegion();return !!(moving||FX>0&&FX<1)}
// hover: the spine/arm/discs open together; the island opens on its own
addEventListener('mousemove',e=>{const x=e.clientX/SC,y=e.clientY/SC,fr={sw:SP_W0+(SP_W1-SP_W0)*fxE(),ah:ARM_H0+(ARM_H1-ARM_H0)*fxE()};
 const onSide=CV.s<0.5&&x>=2560-fr.sw-8-(fxE()<0.5?40:0)&&y<BAR_Y||CV.a<0.5&&y<=fr.ah+6&&x>=armX0()||!!(e.target.closest&&e.target.closest('.gad'))||gzConnectedHold();if(onSide){FXON=true;fxLeave=0}else if(FXON&&!fxLeave){fxLeave=performance.now();setTimeout(()=>{if(fxLeave&&performance.now()-fxLeave>=600){FXON=false;fxLeave=0;gzDirty()}},620)}
 const ih=ISLR&&x>=ISLR.x&&x<=ISLR.x+ISLR.w&&y>=ISLR.y&&y<=ISLR.y+ISLR.h;islHover(!!ih);gzWeekHover(x,y)
 const ah=arPick(x,y);if(ah&&ah.tip&&ah.tip[0]){TIP.innerHTML=ah.tip.filter(Boolean).map(t=>`<div>${esc(t)}</div>`).join('');TIP.style.display='block';placeTip(e)}
 document.body.style.cursor=ah&&ah.act?'pointer':''});
addEventListener('click',e=>{const ah=arPick(e.clientX/SC,e.clientY/SC);if(!ah||!ah.act)return;if(ah.act.k==='dock')gzDock();else if(ah.act.k==='sl')SLP(ah.act.op,ah.act.ex);else if(ah.act.k==='panel'){PANEL=!PANEL;gzDirty()}else if(ah.act.k==='cmenu'){MENU=!MENU;MENUAT=performance.now();gzDirty()}else if(ah.act.k==='ct')cToggle(ah.act.key)});
addEventListener('mousedown',e=>{const ah=arPick(e.clientX/SC,e.clientY/SC);if(ah&&ah.act&&ah.act.k==='slive'){HOLD={k:'slive',t:performance.now()};const h=HOLD;setTimeout(()=>{if(HOLD===h){HOLD=null;SLP('live')}},1200);gzDirty()}});
addEventListener('mouseup',()=>{if(HOLD){HOLD=null;gzDirty()}});
try{$('L').style.display='none'}catch(e){}ApertureUI.onFrame(gzDraw);
// operator 19:31 PT: tell the host when something on this screen is open (flyout, stream panel, zone menu, a drag, the island list) so the game dock stays deployed
let PINSENT='',PINAT=0,ZONESENT='';function gzPublishHold(){const z=(GZ_ASSEMBLY.moving(performance.now())||gzConnectedHold()||LOWERAN||LOWERDRAG)?'Z:1':'Z:0';if(z!==ZONESENT){ZONESENT=z;try{window.chrome.webview.postMessage(z)}catch(e){}};const p=(gzConnectedHold()||MENU||GRB||LOWERDRAG||ISLHOV)?'P:1':'P:0',n=Date.now();if(p!==PINSENT||n-PINAT>5000){PINSENT=p;PINAT=n;try{window.chrome.webview.postMessage(p)}catch(e){}}}setInterval(gzPublishHold,1000);

// operator 19:37 PT: game launchers panel (drops from the top bar's Launchers button): click opens a launcher, a second click (in front)
// closes it; GRID tiles the open launchers across the game monitor's open area. Games on the bar toggle the same way.
let LCH=[],LPANEL=false,LMSG='';async function lPoll(){const r=Q.get('sample')?{launchers:[{id:'steam',name:'Steam',running:true,front:false,icon:''},{id:'battlenet',name:'Battle.net',running:true,front:true,icon:''},{id:'ea',name:'EA app',running:false,icon:''},{id:'eve',name:'EVE Online',running:false,icon:''},{id:'wargaming',name:'Wargaming Game Center',running:false,icon:''},{id:'xbox',name:'Xbox',running:false,icon:''},{id:'rockstar',name:'Rockstar Games',running:false,icon:''},{id:'paradox',name:'Paradox Launcher',running:false,icon:''},{id:'moonlight',name:'Moonlight',running:false,icon:''},{id:'eveo',name:'EVE-O Preview',running:false,icon:''}]}:await gj('/constellation/launchers.json');if(r&&r.launchers){LCH=r.launchers;gzDirty()}}
lPoll();let launcherPollAt=0;async function pollLaunchers(){if(LPANEL||Date.now()-launcherPollAt>=30000){launcherPollAt=Date.now();await lPoll()}}ApertureIdle.poll(pollLaunchers,3000);
const lPost=async u=>{const r=await gzPost(u);LMSG=r.ok?'':(r.error||'failed');if(LMSG)setTimeout(()=>{LMSG='';gzDirty()},5000);setTimeout(lPoll,700);setTimeout(lPoll,2500);return r};
function gameToggle(G){const sa=steamFor(G);gzPost('/constellation/game/toggle?id='+encodeURIComponent(G.id)+(sa?'&appid='+sa.appid:'')).then(r=>{if(r&&!r.ok&&r.error){LMSG=r.error;setTimeout(()=>{LMSG='';gzDirty()},5000);gzDirty()}})}
function gzLaunchersBody(fr){const cols=2,rowH=58,w=520,x=2560-fr.sw-w-12,y=fr.ah+10,n=LCH.length,h=74+Math.ceil(n/cols)*rowH+(LMSG?20:0);
 const P=new Path2D();P.roundRect(x,y,w,h,18);const g0=ApertureUI.material(()=>{const g0=X.createLinearGradient(0,y,0,y+h);g0.addColorStop(0,'rgba(31,23,39,.98)');g0.addColorStop(1,'rgba(27,20,34,.98)');return g0},T.glass);X.fillStyle=g0;X.fill(P);X.strokeStyle=T.amber+'88';X.lineWidth=1.2;X.stroke(P);GZREG.push([[x,y],[x+w,y],[x+w,y+h],[x,y+h]]);
 spaced('LAUNCHERS',x+20,y+30,T.amber,F_(700,11),2);txt(LCH.filter(l=>l.running).length+' open',x+150,y+30,T.mute,F_(500,10));
 const gb={x:x+w-150,y:y+12,w:96,h:28};X.beginPath();X.roundRect(gb.x,gb.y,gb.w,gb.h,14);X.fillStyle='rgba(43,231,223,.12)';X.fill();X.strokeStyle=T.teal;X.stroke();txt('▦ GRID',gb.x+gb.w/2,gb.y+18,'#dffffd',F_(700,10),'center');arHit(gb.x,gb.y,gb.w,gb.h,{k:'lgrid'},['Tile the open launchers','across the game monitor\'s open area']);
 txt('✕',x+w-26,y+30,T.mute,F_(600,13),'center');arHit(x+w-38,y+12,26,26,{k:'lpanel'},['Close']);
 LCH.forEach((l,i)=>{const cx=x+16+(i%cols)*((w-32)/cols),cy=y+54+Math.floor(i/cols)*rowH,cw=(w-32)/cols-10,on=l.running,fr2=l.front;X.beginPath();X.roundRect(cx,cy,cw,rowH-8,12);X.fillStyle=fr2?'rgba(246,199,95,.16)':on?'rgba(55,224,138,.08)':'rgba(255,255,255,.04)';X.fill();X.strokeStyle=fr2?T.amber:on?T.green+'99':'rgba(255,255,255,.08)';X.stroke();
  gzIco(l.icon||null,ini(l.name),cx+10,cy+9,32,T.amber);txt(l.name,cx+52,cy+22,T.ink,F_(600,12),'left',cw-64);txt(fr2?'in front · click to close':on?'open · click to bring forward':'click to open',cx+52,cy+38,fr2?T.amber:on?T.green:T.dim,F_(500,9.5),'left',cw-64);
  if(on){X.beginPath();X.arc(cx+cw-14,cy+14,4,0,7);X.fillStyle=T.green;X.fill()}arHit(cx,cy,cw,rowH-8,{k:'ltog',id:l.id},[l.name,fr2?'click to close':on?'click to bring forward':'click to open'])});
 if(LMSG)txt(LMSG,x+20,y+h-12,T.amber,F_(600,10),'left',w-40)}
addEventListener('click',e=>{const ah=arPick(e.clientX/SC,e.clientY/SC);if(!ah||!ah.act)return;const a=ah.act;if(a.k==='lpanel'){LPANEL=!LPANEL;if(LPANEL)lPoll();gzDirty()}else if(a.k==='ltog')lPost('/constellation/launcher/toggle?id='+encodeURIComponent(a.id));else if(a.k==='lgrid')lPost('/constellation/launcher/grid')});

// operator 19:45 PT: every large panel can be put away - Esc closes the flyout, stream panel, launchers and the zone menu
addEventListener('keydown',e=>{if(e.key!=='Escape')return;if(typeof gshClose==='function')gshClose();GZ_PENDING_FLY=null;if(OPEN)closeAll();PANEL=false;LPANEL=false;MENU=false;gzDirty()});

// ---------- game shelf bloom (ce 2026-12-15, operator 13:17 PT) ----------
// The SHELF cell shows the games the user pinned (fan\state\pinned-games.txt, kept by the widget host) as a bloom of rounded hex
// cells, the first one largest, plus a + cell that opens a picker of installed Steam games. Click a game to play it; right-click
// for Play / Unpin. Cells are at least 36 px across (click target).
function gzHexPath(cx,cy,r){const c=r*.26,pts=[];for(let k=0;k<6;k++){const a=(-90+60*k)*Math.PI/180;pts.push([cx+r*Math.cos(a),cy+r*Math.sin(a)])}const P=new Path2D();
 for(let k=0;k<6;k++){const v=pts[k],pa=pts[(k+5)%6],pb=pts[(k+1)%6],t=q=>{const L=Math.hypot(q[0]-v[0],q[1]-v[1]);return[v[0]+(q[0]-v[0])*c/L,v[1]+(q[1]-v[1])*c/L]},p1=t(pa),p2=t(pb);if(k)P.lineTo(p1[0],p1[1]);else P.moveTo(p1[0],p1[1]);P.quadraticCurveTo(v[0],v[1],p2[0],p2[1])}P.closePath();return P}
var GSH={pick:false,menu:null,busy:false,leave:null,pins:[],err:'',hold:null,fired:null,mode:'pinned'};
// pins live in the widget host (fan\state\pinned-games.txt); it answers APGP1:{pins,error}
const gshSend=m=>{try{window.chrome.webview.postMessage(m)}catch(_){}};
try{window.chrome.webview.addEventListener('message',e=>{if(typeof e.data!=='string'||!e.data.startsWith('APGP1:'))return;try{const d=JSON.parse(e.data.slice(6));GSH.pins=(d.pins||[]).map(String);GSH.err=d.error||'';GSH.busy=false;if(GSH.pick)gshRefreshPick();gzDirty()}catch(_){}})}catch(_){}
gshSend('GQ');setInterval(()=>gshSend('GQ'),30000);
function gshPinned(s){const lib=new Map(((s&&s.library)||[]).concat((s&&s.recent)||[]).map(a=>[String(a.appid),a.name]));return GSH.pins.filter(id=>lib.has(id)).map(id=>({appid:id,name:lib.get(id)}))}
// operator 13:32 PT: launching is a long press (HOLD_MS) with a visible ring timer, so a stray click never starts a heavy game.
// Two modes: PINNED (the user's shelf) and RECENT (recently played, each with a pin badge to add it to the shelf).
const GSH_HOLD_MS=1000;try{GSH.mode=localStorage.getItem('gzShelfMode')==='recent'?'recent':'pinned'}catch(_){GSH.mode='pinned'}
function gshModeChip(c,y){const sp=arSpan(c.pts,y,y+16,10);if(!sp)return y;const w=118,x=sp[0],h=16;X.beginPath();X.roundRect(x,y,w,h,8);X.fillStyle='rgba(255,255,255,.04)';X.fill();X.strokeStyle='rgba(155,130,159,.45)';X.lineWidth=1;X.stroke();
 for(const[k,lab,i]of[['pinned','PINNED',0],['recent','RECENT',1]]){const on=GSH.mode===k,bx=x+i*w/2;if(on){X.beginPath();X.roundRect(bx+1.5,y+1.5,w/2-3,h-3,6.5);X.fillStyle='rgba(147,75,255,.32)';X.fill()}txt(lab,bx+w/4,y+11.5,on?T.ink:T.mute,F_(700,8),'center');arHit(bx,y,w/2,h,{k:'gmode',m:k},[lab==='PINNED'?'Pinned games':'Recently played',lab==='PINNED'?'your shelf':'tap a pin to add one to the shelf'])}
 return y+h+6}
function gshCell(a,cx,cy,r,s,badge){const P=gzHexPath(cx,cy,r),run=String(s.running_appid)===String(a.appid),mo=GSH.menu&&GSH.menu.appid===a.appid,now=performance.now(),hold=GSH.hold&&GSH.hold.appid===a.appid?Math.min(1,(now-GSH.hold.t0)/GSH_HOLD_MS):0,fired=GSH.fired&&GSH.fired.appid===a.appid&&now-GSH.fired.t<900;
 X.fillStyle='#221b29';X.fill(P);const im=iconImg('steam:'+a.appid);if(im){X.save();X.clip(P);const z=r*1.7;X.globalAlpha*=hold>0?1-.45*hold:1;X.drawImage(im,cx-z/2,cy-z/2,z,z);X.restore()}else txt(ini(a.name),cx,cy+4,HUE(a.name),F_(700,11),'center');
 X.strokeStyle=fired?T.teal:mo?T.amber:run?T.teal:'rgba(252,249,255,.30)';X.lineWidth=fired||mo||run?2:1.2;X.stroke(P);
 if(hold>0){X.beginPath();X.arc(cx,cy,r+4,-Math.PI/2,-Math.PI/2+2*Math.PI*hold);X.strokeStyle=T.amber;X.lineWidth=3;X.lineCap='round';X.stroke();X.lineCap='butt';
  X.beginPath();X.moveTo(cx-4,cy-6);X.lineTo(cx+6,cy);X.lineTo(cx-4,cy+6);X.closePath();X.fillStyle=`rgba(252,249,255,${(.35+.65*hold).toFixed(2)})`;X.fill()}
 if(fired)txt('starting',cx,cy+r+12,T.teal,F_(700,8),'center');
 arHit(cx-r*.85,cy-r*.85,r*1.7,r*1.7,{k:'gpin',appid:a.appid,name:a.name,x:cx,y:cy-r,r},[a.name,(run?'playing now · ':'')+'press and hold to play · right-click for more'])
 if(badge){const pinned=GSH.pins.includes(String(a.appid)),bx=cx+r*.62,by=cy-r*.62;X.beginPath();X.arc(bx,by,8,0,7);X.fillStyle=pinned?T.amber:'#1b1422';X.fill();X.strokeStyle=pinned?T.amber:'rgba(252,249,255,.55)';X.lineWidth=1.2;X.stroke();
  X.save();X.translate(bx,by);X.rotate(.6);X.beginPath();X.moveTo(-2.6,-4);X.lineTo(2.6,-4);X.lineTo(1.6,0);X.lineTo(3.4,1.4);X.lineTo(-3.4,1.4);X.lineTo(-1.6,0);X.closePath();X.fillStyle=pinned?'#1b1422':'#fcf9ff';X.fill();X.fillRect(-.6,1.4,1.2,3.4);X.restore();
  arHit(bx-10,by-10,20,20,{k:'gpinb',appid:a.appid,on:!pinned},[pinned?'Unpin from the shelf':'Pin to the shelf',a.name])}}
function gshLayout(c,y,items,drawOne){const R=21,pitch=48,rowH=42;let i=0,row=0;
 while(i<items.length&&y<c.bb.y1-R*1.6&&row<6){const sp=arSpan(c.pts,y,y+2*R+4,10);if(!sp){y+=rowH;row++;continue}const off=row%2?pitch/2:0,n=Math.max(0,Math.floor((sp[1]-sp[0]-off-6)/pitch));
  for(let k=0;k<n&&i<items.length;k++,i++){const r=i===0&&!items[i].plus?R+4:R;drawOne(items[i],sp[0]+off+pitch/2+k*pitch,y+R+2,r,i)}y+=rowH;row++}return y}
function gzShelfBloom(c,y,s){y=gshModeChip(c,y);
 if(GSH.mode==='recent'){const rec=((s.recent||[]).slice(0,12)).map(a=>({a:{appid:String(a.appid),name:a.name}}));if(!rec.length)return arCalm(c,y+8,'no recently played Steam games');
  return gshLayout(c,y,rec,(it,cx,cy,r)=>gshCell(it.a,cx,cy,r,s,true))}
 const pins=gshPinned(s).slice(0,24),items=pins.map(a=>({a})).concat([{plus:true}]);
 if(!pins.length){const sp=arSpan(c.pts,y-8,y+4,12);if(sp)txt('pin favourites with +, or from RECENT',sp[0],y+2,T.dim,F_(500,10),'left',sp[1]-sp[0]);y+=12}
 return gshLayout(c,y,items,(it,cx,cy,r)=>{if(it.plus){const P=gzHexPath(cx,cy,r);X.fillStyle='rgba(27,20,34,.6)';X.fill(P);X.setLineDash([3,3]);X.strokeStyle=GSH.pick?T.amber:'rgba(155,130,159,.7)';X.lineWidth=1.2;X.stroke(P);X.setLineDash([]);X.strokeStyle='#cdc5de';X.lineWidth=1.6;X.beginPath();X.moveTo(cx-6,cy);X.lineTo(cx+6,cy);X.moveTo(cx,cy-6);X.lineTo(cx,cy+6);X.stroke();
   arHit(cx-r*.85,cy-r*.85,r*1.7,r*1.7,{k:'gadd',x:cx,y:cy-r},['Pin a game','choose favourites for the shelf']);return}gshCell(it.a,cx,cy,r,s,false)})}
const gshEl=(id)=>{let el=document.getElementById(id);if(!el){el=document.createElement('div');el.id=id;el.className='aptf gsh';el.setAttribute('role','menu');el.style.display='none';document.body.appendChild(el)}return el};
const gshEsc=v=>String(v).replace(/[&<>"]/g,ch=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[ch]));
function gshPlace(el,ax,ay,w){const h=el.offsetHeight,x=Math.max(8,Math.min(2560-w-8,ax-24)),y=Math.max(8,ay-12-h);el.style.width=w+'px';el.style.transformOrigin='0 0';el.style.transform=`scale(${SC})`;el.style.left=x*SC+'px';el.style.top=y*SC+'px'}
function gshPickRows(){const s=STEAM||{},pins=new Set(GSH.pins),seen=new Set(),list=[];for(const a of (s.recent||[]).concat(s.library||[])){const id=String(a.appid);if(seen.has(id))continue;seen.add(id);list.push({id,name:a.name})}
 return `<div class=gsh-h><span>PIN GAMES TO THE SHELF</span><span class=gsh-n>${GSH.err?gshEsc(GSH.err):pins.size+' pinned'}</span><button class=gsh-x aria-label="Close">✕</button></div><div class=gsh-l>`+(list.length?list.map(a=>`<button class="it${pins.has(a.id)?' op':''}" role=menuitemcheckbox aria-checked=${pins.has(a.id)} data-gp="${gshEsc(a.id)}"><span class=ck>${pins.has(a.id)?'★':'☆'}</span><span class=nm>${gshEsc(a.name)}</span><span class=ar></span></button>`).join(''):'<div class=gsh-e>No installed Steam games found</div>')+'</div>'}
function gshOpenPick(act){gshCloseMenu();GSH.pick=true;GSH.ax=act.x;GSH.ay=act.y;const el=gshEl('gpick');el.innerHTML=gshPickRows();el.style.display='block';gshPlace(el,act.x,act.y,330);gzDirty()}
function gshOpenMenu(act){gshClosePick();GSH.menu={appid:act.appid,name:act.name};const el=gshEl('gpm');el.innerHTML=`<div class=gsh-h><span>${gshEsc(String(act.name).toUpperCase())}</span></div><button class=it role=menuitem data-gr="${gshEsc(act.appid)}"><span class=ck>▶</span><span class=nm>Play</span><span class=ar></span></button><hr><button class=it role=menuitem data-gu="${gshEsc(act.appid)}"><span class=ck></span><span class=nm>Unpin from the shelf</span><span class=ar></span></button>`;el.style.display='block';gshPlace(el,act.x,act.y,240);gzDirty()}
function gshClosePick(){if(!GSH.pick)return;GSH.pick=false;gshEl('gpick').style.display='none';gzDirty()}
function gshCloseMenu(){if(!GSH.menu)return;GSH.menu=null;gshEl('gpm').style.display='none';gzDirty()}
function gshClose(){gshClosePick();gshCloseMenu()}
function gshRefreshPick(){const el=gshEl('gpick'),l=el.querySelector('.gsh-l'),st=l?l.scrollTop:0;el.innerHTML=gshPickRows();const l2=el.querySelector('.gsh-l');if(l2)l2.scrollTop=st;gshPlace(el,GSH.ax,GSH.ay,330)}
function gshPin(appid,on){if(GSH.busy)return;GSH.busy=true;setTimeout(()=>{GSH.busy=false},3000);gshSend('GP:'+String(appid).replace(/\D/g,'')+':'+(on?1:0))}
document.addEventListener('click',e=>{const pk=e.target.closest&&e.target.closest('#gpick'),mn=e.target.closest&&e.target.closest('#gpm');
 if(pk){e.stopPropagation();if(e.target.closest('.gsh-x')){gshClosePick();return}const b=e.target.closest('[data-gp]');if(b)gshPin(b.dataset.gp,!b.classList.contains('op'));return}
 if(mn){e.stopPropagation();const b=e.target.closest('button');if(!b)return;gshCloseMenu();if(b.dataset.gr)gshSend('GR:'+String(b.dataset.gr).replace(/\D/g,''));else if(b.dataset.gu)gshPin(b.dataset.gu,false);return}
 const ah=arPick(e.clientX/SC,e.clientY/SC),a=ah&&ah.act;if(a&&a.k==='gadd'){GSH.pick?gshClosePick():gshOpenPick(a);return}if(a&&a.k==='gpin'){gshClose();return}   // operator 13:32 PT: launching is a long press, never a click
 if(a&&a.k==='gmode'){GSH.mode=a.m;try{localStorage.setItem('gzShelfMode',a.m)}catch(_){}gshClose();gzDirty();return}
 if(a&&a.k==='gpinb'){gshPin(a.appid,a.on);return}
 gshClose()},true);
addEventListener('contextmenu',e=>{const ah=arPick(e.clientX/SC,e.clientY/SC),a=ah&&ah.act;if(a&&a.k==='gpin'){e.preventDefault();GSH.menu&&GSH.menu.appid===a.appid?gshCloseMenu():gshOpenMenu(a)}});
addEventListener('mousemove',()=>{if(GSH.leave){clearTimeout(GSH.leave);GSH.leave=null}});
try{window.chrome.webview.addEventListener('message',e=>{if(e.data==='APLEAVE1'&&(GSH.pick||GSH.menu)&&!GSH.leave)GSH.leave=setTimeout(()=>{GSH.leave=null;gshClose()},1200)})}catch(_){}

// ---------- long press to play (operator 13:32 PT) ----------
function gshHoldTick(){if(!GSH.hold)return;gzDirty();if(performance.now()-GSH.hold.t0>=GSH_HOLD_MS){const id=GSH.hold.appid;GSH.hold=null;GSH.fired={appid:id,t:performance.now()};gshSend('GR:'+String(id).replace(/\D/g,''));
  const f=()=>{gzDirty();if(GSH.fired&&performance.now()-GSH.fired.t<950)requestAnimationFrame(f);else{GSH.fired=null;gzDirty()}};requestAnimationFrame(f);return}requestAnimationFrame(gshHoldTick)}
function gshHoldCancel(){if(GSH.hold){GSH.hold=null;gzDirty()}}
addEventListener('mousedown',e=>{if(e.button!==0)return;const ah=arPick(e.clientX/SC,e.clientY/SC),a=ah&&ah.act;if(!a||a.k!=='gpin')return;e.preventDefault();gshClose();GSH.hold={appid:a.appid,cx:a.x,cy:a.y+a.r,r:a.r,t0:performance.now()};requestAnimationFrame(gshHoldTick)},true);
addEventListener('mouseup',gshHoldCancel,true);
addEventListener('mousemove',e=>{const h=GSH.hold;if(h&&Math.hypot(e.clientX/SC-h.cx,e.clientY/SC-h.cy)>h.r*1.1)gshHoldCancel()});
addEventListener('blur',gshHoldCancel);
try{window.chrome.webview.addEventListener('message',e=>{if(e.data==='APLEAVE1')gshHoldCancel()})}catch(_){}


// ---------- ce 2026-12-15 operator 13:36 PT: week card stat modes, friends overlay, hub state ----------
// Modes cycle every 9 s while the pointer is away from the week card; the dots (or a click on them) step to the next one.
const WK_MODES=['week','top','when','streak'],WK_LAB={week:['WEEK','HOURS'],top:['TOP','THIS WEEK'],when:['WHEN','TIME OF DAY'],streak:['STREAK','SESSIONS']};
let WKM=0,WKAT=performance.now(),WKHOV=false;
setInterval(()=>{if(!WKHOV&&!document.hidden&&CV.k<.5&&performance.now()-WKAT>9000){WKM=(WKM+1)%WK_MODES.length;WKAT=performance.now();gzDirty()}},1000);
const gzPip=(pts,x,y)=>{let o=false;for(let i=0,j=pts.length-1;i<pts.length;j=i++){const a=pts[i],b=pts[j];if((a[1]>y)!==(b[1]>y)&&x<(b[0]-a[0])*(y-a[1])/(b[1]-a[1])+a[0])o=!o}return o};
function gzWeekHover(x,y){const c=GZ_CELLS.find(q=>q.id==='week'),h=!!c&&gzPip(c.pts,x,y);if(h!==WKHOV){WKHOV=h;if(!h)WKAT=performance.now()}}
function wkTop(c,y){const sp=arSpan(c.pts,y,y+12,10);if(!sp)return y;for(let i=0;i<WK_MODES.length;i++){X.beginPath();X.arc(sp[1]-4-(WK_MODES.length-1-i)*8,y+6,i===WKM?3:2.2,0,7);X.fillStyle=i===WKM?T.teal:'rgba(255,255,255,.2)';X.fill()}
 arHit(sp[1]-10-(WK_MODES.length-1)*8,y-2,16+(WK_MODES.length-1)*9,16,{k:'wkm'},['Week card · '+WK_LAB[WK_MODES[WKM]][0].toLowerCase(),'click for the next view · views change on their own when idle']);return y}
const wkDays=()=>Object.keys((GB&&GB.week)||{}).sort(),wkTot=d=>Object.values(GB.week[d]||{}).reduce((a,b)=>a+b,0);
function wkSess(){const now=Date.now()/1e3;return ((GB&&GB.wsess)||[]).concat((GB&&GB.sessions)||[]).map(q=>({id:q[0],a:q[1],b:q[2]||now})).filter(q=>q.b>q.a)}
function wkFriends(){const F=GB&&GB.friends;return F&&F.ok&&Array.isArray(F.friends)?F.friends:null}
// friends' average per day (seconds) for days that have history; null when no friend has that day yet
function wkFriendDay(d){const fr=wkFriends();if(!fr)return null;const v=fr.filter(f=>f.days&&f.days[d]!=null).map(f=>f.days[d]*60);return v.length?v.reduce((a,b)=>a+b,0)/v.length:null}
function wkFriend2w(){const fr=wkFriends();if(!fr)return null;const pub=fr.filter(f=>f.public);if(!pub.length)return null;return pub.reduce((a,f)=>a+(f.recent||[]).reduce((x,g)=>x+(g.m2w||0),0),0)/pub.length*60/14}
function wkBars(c,y){const days=wkDays(),tots=days.map(wkTot),fd=days.map(wkFriendDay),f2=fd.every(v=>v==null)?wkFriend2w():null,fr=wkFriends();
 const mx=Math.max(3600,...tots,...fd.filter(v=>v!=null),f2||0);
 {const s0=arSpan(c.pts,y,y+14,10);if(s0){txt(dur(tots.reduce((a,b)=>a+b,0))||'0 min',s0[0],y+12,T.ink,F_(600,11),'left',s0[1]-s0[0]-(fr&&s0[1]-s0[0]>170?130:36));
  if(fr&&s0[1]-s0[0]>170)txt(fd.some(v=>v!=null)?'┊ friends':f2!=null?'┄ friends/day':'',s0[1]-48,y+12,'#9bd6ff',F_(600,8.5),'right',(s0[1]-s0[0])*.4)}}
 const sp=arSpan(c.pts,y+22,c.bb.y1-22,10);if(!sp)return y;const x0=sp[0]+4,bw=Math.min(22,(sp[1]-sp[0]-8)/7-6),yb=c.bb.y1-22,hMax=yb-(y+26);
 days.forEach((d,i)=>{let yy=yb;const x=x0+i*(bw+6);for(const[id,v]of Object.entries(GB.week[d])){const h=hMax*v/mx;X.fillStyle=gcol(id);X.fillRect(x,yy-h,bw,h);yy-=h}
  const fv=fd[i];if(fv!=null){const h=Math.max(1,hMax*fv/mx);X.setLineDash([2,2]);X.strokeStyle='rgba(155,214,255,.85)';X.lineWidth=1.2;X.strokeRect(x-1.5,yb-h,bw+3,h);X.setLineDash([])}
  txt('SMTWTFS'[new Date(d+'T12:00').getDay()],x+bw/2,c.bb.y1-10,i===6?T.ink:T.dim,F_(600,8),'center');
  arHit(x,Math.min(yy,fv!=null?yb-hMax*fv/mx:yy),bw,c.bb.y1-22-Math.min(yy,fv!=null?yb-hMax*fv/mx:yy),null,[d,'you · '+(dur(tots[i])||'no play'),...Object.entries(GB.week[d]).map(([id,v])=>gname(id)+' · '+dur(v)),fv!=null?'friends avg · '+(dur(fv)||'0 min'):''])});
 if(f2!=null){const yl=yb-hMax*f2/mx;X.setLineDash([4,3]);X.strokeStyle='rgba(155,214,255,.8)';X.lineWidth=1.2;X.beginPath();X.moveTo(x0-2,yl);X.lineTo(x0+7*(bw+6)-4,yl);X.stroke();X.setLineDash([]);arHit(x0,yl-4,7*(bw+6),8,null,['Friends · average per day',(dur(f2)||'0 min')+' over the last 2 weeks','per-day bars fill in as daily history builds'])}
 return c.bb.y1}
function wkTopGames(c,y){const t={};for(const d of wkDays())for(const[id,v]of Object.entries(GB.week[d]))t[id]=(t[id]||0)+v;const rows=Object.entries(t).filter(e=>e[1]>0).sort((a,b)=>b[1]-a[1]).slice(0,4);
 if(!rows.length)return arCalm(c,y+16,'no play in the last 7 days');const mx=rows[0][1],fr=wkFriends()||[],norm=v=>String(v||'').toLowerCase().replace(/[^a-z0-9]/g,'');y+=20;
 for(const[id,v]of rows){const sp=arSpan(c.pts,y-10,y+12,10);if(!sp){y+=28;continue}const w=sp[1]-sp[0],nm=gname(id),n=fr.filter(f=>(f.recent||[]).some(g=>{const a=norm(g.name),b=norm(nm);return a&&b&&(a===b||a.startsWith(b)||b.startsWith(a))})).length;
  X.beginPath();X.arc(sp[0]+3,y-4,3,0,7);X.fillStyle=gcol(id);X.fill();txt(nm,sp[0]+11,y,T.ink,F_(600,10.5),'left',w*.55);txt(dur(v),sp[1],y,T.mute,F_(600,10),'right');
  X.fillStyle='rgba(255,255,255,.06)';X.fillRect(sp[0]+11,y+5,w-11,4);X.fillStyle=gcol(id);X.fillRect(sp[0]+11,y+5,(w-11)*v/mx,4);
  if(n)txt('+'+n+' friend'+(n>1?'s':''),sp[0]+11+(w-11)*.62,y,'#9bd6ff',F_(600,8.5),'left',w*.3);arHit(sp[0],y-12,w,22,null,[nm,dur(v)+' this week',n?n+' Steam friend'+(n>1?'s':'')+' played it recently':''].filter(Boolean));y+=28}
 return y}
function wkWhen(c,y){const days=wkDays(),grid=days.map(()=>new Array(24).fill(0)),t0=new Date(days[0]+'T00:00').getTime()/1e3;
 for(const q of wkSess()){for(let t=Math.max(q.a,t0);t<q.b;){const dt=new Date(t*1e3),di=days.indexOf(dt.getFullYear()+'-'+String(dt.getMonth()+1).padStart(2,'0')+'-'+String(dt.getDate()).padStart(2,'0')),he=new Date(dt);he.setMinutes(60,0,0);const e=Math.min(q.b,he.getTime()/1e3);if(di>=0)grid[di][dt.getHours()]+=e-t;t=e}}
 const hr=new Array(24).fill(0);grid.forEach(r=>r.forEach((v,h)=>hr[h]+=v));const tot=hr.reduce((a,b)=>a+b,0);let pk=-1,pv=0;for(let h=0;h<24;h++){const v=hr[h]+hr[(h+1)%24];if(v>pv){pv=v;pk=h}}
 const lab=h=>(h%12||12)+(h<12?'a':'p');{const s0=arSpan(c.pts,y,y+14,10);if(s0){txt(tot?lab(pk)+'–'+lab((pk+2)%24):'—',s0[0],y+12,T.ink,F_(600,10.5),'left',s0[1]-s0[0]-44);arHit(s0[0],y,s0[1]-s0[0]-44,14,null,['Peak play time',tot?'most of your play falls '+lab(pk)+'–'+lab((pk+2)%24):'no sessions logged'])}}
 const yb=c.bb.y1-20,y0=y+24,rh=Math.max(5,Math.min(11,(yb-y0)/7-2)),sp=arSpan(c.pts,y0,yb,10);if(!sp)return y;const cw=(sp[1]-sp[0])/24;
 grid.forEach((r,i)=>{const yy=y0+i*(rh+2);r.forEach((v,h)=>{const f=Math.min(1,v/3600);X.fillStyle=f>0?`rgba(43,231,223,${(.18+.82*f).toFixed(2)})`:'rgba(255,255,255,.04)';X.fillRect(sp[0]+h*cw+.5,yy,Math.max(1,cw-1),rh)});
  arHit(sp[0],yy,sp[1]-sp[0],rh+2,null,[days[i],'played '+(dur(r.reduce((a,b)=>a+b,0))||'0 min')])});
 for(const h of[0,6,12,18])txt(lab(h),sp[0]+h*cw,y0+7*(rh+2)+9,T.dim,F_(500,7.5),'left');return yb+10}
function wkStreak(c,y){const days=wkDays(),tots=days.map(wkTot),ss=wkSess().filter(q=>q.b-q.a>=60),t0=new Date(days[0]+'T00:00').getTime()/1e3,wk=ss.filter(q=>q.b>t0);
 let i=tots.length-1,n=0;if(i>=0&&!tots[i])i--;while(i>=0&&tots[i]>0){n++;i--}const lens=wk.map(q=>q.b-q.a),avg=lens.length?lens.reduce((a,b)=>a+b,0)/lens.length:0,lg=lens.length?Math.max(...lens):0,bi=tots.indexOf(Math.max(...tots));
 const fr=wkFriends(),fn=fr?fr.filter(f=>f.game).length:null;
 return arKV(c,y+22,[['streak',n?(n>=7?'7+ days':n+' day'+(n>1?'s':'')):'—',n?T.amber:T.dim],['sessions',lens.length?String(lens.length):'0'],['avg session',avg?dur(avg):null],['longest',lg?dur(lg):null],['best day',tots[bi]?'SMTWTFS'[new Date(days[bi]+'T12:00').getDay()]+' · '+dur(tots[bi]):null],
  ...(fn!=null?[['friends in game now',String(fn),fn?T.green:T.dim]]:[])],17)}
addEventListener('click',e=>{const ah=arPick(e.clientX/SC,e.clientY/SC);if(ah&&ah.act&&ah.act.k==='wkm'){WKM=(WKM+1)%WK_MODES.length;WKAT=performance.now();gzDirty()}});
// friends from the Steam fetcher (host passes state\steam-friends.json through as GB.friends), shaped like the old gamesocial feed
function gzSoc(){const soc=FEED&&FEED.sections&&FEED.sections.gamesocial;if(soc)return soc;const fr=wkFriends();if(!fr)return null;
 return{playing:fr.filter(f=>f.game).map(f=>({name:f.name,game:f.game,source:'Steam'})),online:fr.filter(f=>!f.game&&f.state>0).map(f=>({name:f.name,status:f.state===1?'online':'away'}))}}
// ---------- hub state + long press ----------
let GZSH=null;async function gzShows(){if(Q.get('sample'))return;const r=await gj('/constellation/controls.json');if(r&&r.shows){const was=JSON.stringify(GZSH);GZSH={shows:r.shows,show_running:r.show_running||''};if(was!==JSON.stringify(GZSH))gzDirty()}}gzShows();ApertureIdle.poll(gzShows,5000);   // director: show sequences live in controls.json
const HUB_HOLD_MS=1000,HUB_SHOW={msfs:'concorde',factorio:'factorio',rimworld:'rimworld',racer:'racer'};let HUBH=null,HUBF=null;
function hubState(){const s=STEAM,run=GAMES.find(G=>(g(G.id)||{}).running),st=run?g(run.id):null,rap=s&&s.running_appid?String(s.running_appid):run&&steamFor(run)?String(steamFor(run).appid):'',last=(s&&s.recent&&s.recent[0])||null;
 const ap=rap||(last?String(last.appid):''),name=rap?((s&&s.running_name)||(run&&run.name)||''):(last&&last.name)||'',running=!!(rap||run),norm=v=>String(v||'').toLowerCase().replace(/[^a-z0-9]/g,''),nn=norm(name),soc=gzSoc();
 const party=running&&soc?(soc.playing||[]).filter(f=>{const a=norm(f.game);return a&&nn&&(a===nn||a.startsWith(nn)||nn.startsWith(a))}):[];
 return{ap,name,running,ses:st&&st.since?Date.now()/1e3-st.since:0,party,gid:run?run.id:(GAMES.find(G=>{const sa=steamFor(G);return sa&&String(sa.appid)===ap})||{}).id}}
function hubShow(H){const sh=(GZSH&&GZSH.shows)||[];if(!sh.length)return null;const want=HUB_SHOW[H.gid]||'concorde';return sh.find(x=>x.id===want)||sh.find(x=>x.id==='concorde')||sh[0]}
const hubHoldFrac=w=>HUBH&&HUBH.w===w?Math.min(1,(performance.now()-HUBH.t0)/HUB_HOLD_MS):0,hubFired=w=>!!(HUBF&&HUBF.w===w&&performance.now()-HUBF.t<1100);
function hubRing(cx,cy,r,f){X.beginPath();X.arc(cx,cy,r+3,-Math.PI/2,-Math.PI/2+2*Math.PI*f);X.strokeStyle=T.amber;X.lineWidth=3;X.lineCap='round';X.stroke();X.lineCap='butt'}
function hubFire(a){const H=hubState();
 if(a.w==='cont'){if(!H.running&&H.ap)gshSend('GR:'+H.ap.replace(/\D/g,''))}
 else if(a.w==='party'){if(!H.running&&H.ap){gshSend('GR:'+H.ap.replace(/\D/g,''));setTimeout(()=>gshSend('GF'),1500)}else gshSend('GF')}
 else if(a.w==='dir'&&a.id){const u='/constellation/show?id='+encodeURIComponent(a.id);if(GZSH&&GZSH.show_running)gzPost(u);else gzPost(u).then(()=>gzPost(u))}}   // a show arms on the first press and runs on the second; the long press is the guard
function hubTick(){if(!HUBH)return;gzDirty();if(performance.now()-HUBH.t0>=HUB_HOLD_MS){const a=HUBH;HUBH=null;HUBF={w:a.w,t:performance.now()};hubFire(a);const f=()=>{gzDirty();if(HUBF&&performance.now()-HUBF.t<1150)requestAnimationFrame(f);else{HUBF=null;gzDirty()}};requestAnimationFrame(f);return}requestAnimationFrame(hubTick)}
function hubCancel(){if(HUBH){HUBH=null;gzDirty()}}
addEventListener('mousedown',e=>{if(e.button!==0)return;const ah=arPick(e.clientX/SC,e.clientY/SC),a=ah&&ah.act;if(!a||a.k!=='hubh')return;e.preventDefault();HUBH=Object.assign({t0:performance.now()},a);requestAnimationFrame(hubTick)},true);
addEventListener('mouseup',hubCancel,true);addEventListener('blur',hubCancel);
addEventListener('mousemove',e=>{const h=HUBH;if(h&&Math.hypot(e.clientX/SC-h.x,e.clientY/SC-h.y)>h.r*1.15)hubCancel()});
try{window.chrome.webview.addEventListener('message',e=>{if(e.data==='APLEAVE1')hubCancel()})}catch(_){}


// ---------- ce 2026-12-15 operator 14:39 PT: bridges and docks. Every piece of the game zone connects to its neighbours in the
// same language as the central cluster: glass necks with a hairline edge across each gap, drawn UNDER the cells so only the neck
// shows; the week card docks onto the bottom bar with a concave fillet; the game discs sit in recessed sockets on the spine.
function gzCellK(c,k){return k.c[c.k]*(c.id==='hub'?1-GE(CV.b):1-GE(CV.w))*(c.id==='week'?1-GE(CV.k):1)}
function gzNeck(a,b,w,al){const dx=b[0]-a[0],dy=b[1]-a[1],L=Math.hypot(dx,dy)||1,nx=-dy/L*w/2,ny=dx/L*w/2;X.save();X.globalAlpha*=al;X.beginPath();X.moveTo(a[0]+nx,a[1]+ny);X.lineTo(b[0]+nx,b[1]+ny);X.lineTo(b[0]-nx,b[1]-ny);X.lineTo(a[0]-nx,a[1]-ny);X.closePath();
 X.fillStyle='rgba(38,30,47,.98)';X.fill();X.strokeStyle='rgba(155,130,159,.5)';X.lineWidth=1.25;X.beginPath();X.moveTo(a[0]+nx,a[1]+ny);X.lineTo(b[0]+nx,b[1]+ny);X.moveTo(a[0]-nx,a[1]-ny);X.lineTo(b[0]-nx,b[1]-ny);X.stroke();X.restore();
 GZREG.push([[a[0]+nx,a[1]+ny],[b[0]+nx,b[1]+ny],[b[0]-nx,b[1]-ny],[a[0]-nx,a[1]-ny]].map(([x,y])=>[Math.max(0,Math.min(2560,x)),Math.max(0,Math.min(1440,y))]))}
function gzBridges(k,zk){const C=id=>GZ_CELLS.find(c=>c.id===id),hub=C('hub'),sh=C('shelf'),wk=C('week'),kh=gzCellK(hub,k),ks=gzCellK(sh,k),kw=gzCellK(wk,k),P=(deg,r)=>[GZO.x+r*Math.cos(deg*Math.PI/180),GZO.y+r*Math.sin(deg*Math.PI/180)];
 const pairs=[[kh,ks,P(-67,GZH-16),P(-67,GZH+16)],[kh,kw,P(-22,GZH-16),P(-22,GZH+16)]],rm=(GZH+GZR)/2;pairs.push([ks,kw,P(-50,rm),P(-38,rm)]);
 for(const[a,b,p0,p1]of pairs){const al=Math.min(a,b);if(al<=.6)continue;const sc=(RMO?1:0.9+0.1*al)*zk;X.save();X.translate(GZO.x*(1-sc),GZO.y*(1-sc));X.scale(sc,sc);gzNeck(p0,p1,26,(al-.6)/.4);X.restore()}}
function gzDockFillet(fr,k,zk){const wk=GZ_CELLS.find(c=>c.id==='week'),kw=gzCellK(wk,k);if(kw<=.6||k.bar<.98||zk!==1)return;gzFillet(fr.railY,GZR-GZG/2,RMO?1:0.9+0.1*kw,(kw-.6)/.4)}
function gzFillet(y,R,sc,al){const r=16;
 const xAt=yy=>Math.sqrt(Math.max(0,R*R-(GZO.y-yy)*(GZO.y-yy)))*sc,xa=xAt(y),xb=xAt(y-r);if(!(xa>0))return;
 X.save();X.globalAlpha*=al;X.beginPath();X.moveTo(xb-3,y-r);X.quadraticCurveTo(xa+1,y,xa+r+2,y);X.lineTo(xa+r+2,y+3);X.lineTo(xb-6,y+3);X.closePath();X.fillStyle='rgba(31,23,39,.98)';X.fill();
 X.beginPath();X.moveTo(xb-1,y-r+1);X.quadraticCurveTo(xa+1,y,xa+r+2,y);X.strokeStyle='rgba(155,130,159,.36)';X.lineWidth=1.25;X.stroke();X.restore();GZREG.push([[xb-6,y-r-2],[xa+r+4,y-2],[xa+r+4,y+4],[xb-6,y+4]])}
function gzSockets(fr,cx){if(CV.s>.5)return;const fx=fxE();for(const G of GAMES.concat([{id:'add'}])){const y=gzGy(G);X.save();X.globalAlpha*=.55+.45*fx;X.beginPath();X.arc(cx,y,41,0,7);X.fillStyle='rgba(14,10,20,.92)';X.fill();
 X.strokeStyle='rgba(155,130,159,.36)';X.lineWidth=1.25;X.stroke();X.beginPath();X.arc(cx,y,44,Math.PI*.55,Math.PI*1.45);X.strokeStyle='rgba(255,255,255,.06)';X.lineWidth=2;X.stroke();X.restore()}}
