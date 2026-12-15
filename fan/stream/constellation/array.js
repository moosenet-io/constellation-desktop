// Central array (operator 16:10-16:34 PT, B system): the whole main-display widget set as connected wedge cells around the clock,
// within 70% of the display. Every divider is one continuous line from the clock to the frame edge: radial to a shared hinge radius,
// then a leg turned part-way toward the nearest axis, so neighbours fan out and never cross. Layers: circles near the clock, then
// rectangles following the 70% frame. Outer layers add dividers that branch off where they start, so all gaps stay connected.
// Real data only: a card whose source is missing shows one calm line, never invented values.
'use strict';
// Shared consumers that have not imported the visual kit keep legacy paint behavior.
const AR_UI=globalThis.ApertureUI||{radius:{control:14},effects:{gradient:true},strokeWidth:(_ctx,w)=>w,material:build=>build()};
const AR={C:{x:1720,y:1215},RECT:{x0:516,y0:330,x1:2924,y1:1352},G:6,HRAD:330,KB:0.45,GAP:5};
const arRad=d=>d*Math.PI/180,arU=d=>[Math.cos(arRad(d)),Math.sin(arRad(d))],arN=d=>[-Math.sin(arRad(d)),Math.cos(arRad(d))];
function arLegAng(d){if(d<-135)return -180+AR.KB*(d+180);if(d<=-45)return -90+AR.KB*(d+90);return AR.KB*d}
function arLineX(p,d,q,e){const den=d[0]*e[1]-d[1]*e[0];if(Math.abs(den)<1e-9)return null;const t=((q[0]-p[0])*e[1]-(q[1]-p[1])*e[0])/den;return[p[0]+t*d[0],p[1]+t*d[1]]}
function arToRect(p,d){const R=AR.RECT;let best=null;for(const t of[(R.x0-p[0])/d[0],(R.x1-p[0])/d[0],(R.y0-p[1])/d[1],(R.y1-p[1])/d[1]]){if(!isFinite(t)||t<=1e-6)continue;const x=p[0]+t*d[0],y=p[1]+t*d[1];if(x>=R.x0-.5&&x<=R.x1+.5&&y>=R.y0-.5&&y<=R.y1+.5&&(!best||t<best[0]))best=[t,[x,y]]}return best&&best[1]}
function arSpoke(d,h){const C=AR.C,u=arU(d),n=arN(d),p0=[C.x+h*n[0],C.y+h*n[1]],a=arRad(arLegAng(d)),dir=[Math.cos(a),Math.sin(a)],H=[C.x+AR.HRAD*u[0],C.y+AR.HRAD*u[1]],nl=[-dir[1],dir[0]];
 const tu=arU(d+Math.sign(h)*6),test=[C.x+(AR.HRAD+200)*tu[0],C.y+(AR.HRAD+200)*tu[1]],side=Math.sign((test[0]-H[0])*nl[0]+(test[1]-H[1])*nl[1])||1,q=[H[0]+side*Math.abs(h)*nl[0],H[1]+side*Math.abs(h)*nl[1]];
 return[p0,arLineX(p0,u,q,dir)||q,arToRect(q,dir)]}
function arPerim(p){const R=AR.RECT,[x,y]=p,w=R.x1-R.x0,h=R.y1-R.y0;if(Math.abs(y-R.y0)<1)return x-R.x0;if(Math.abs(x-R.x1)<1)return w+(y-R.y0);if(Math.abs(y-R.y1)<1)return w+h+(R.x1-x);return 2*w+h+(R.y1-y)}
function arWedge(a,b){const R=AR.RECT,L=arSpoke(a,AR.G),Rr=arSpoke(b,-AR.G),pts=[...L],s0=arPerim(L[L.length-1]),e0=arPerim(Rr[Rr.length-1]),P=2*(R.x1-R.x0)+2*(R.y1-R.y0),dist=(e0-s0+P)%P;
 [[R.x0,R.y0],[R.x1,R.y0],[R.x1,R.y1],[R.x0,R.y1]].map(c=>({c,t:(arPerim(c)-s0+P)%P})).filter(o=>o.t>0&&o.t<dist).sort((x,y)=>x.t-y.t).forEach(o=>pts.push(o.c));for(const q of[...Rr].reverse())pts.push(q);return pts}
const arCirc=r=>{const p=[],C=AR.C;for(let i=0;i<96;i++){const t=i/96*2*Math.PI;p.push([C.x+r*Math.cos(t),C.y+r*Math.sin(t)])}return p};
function arShapeP(s,grow){if(s.c)return arCirc(s.c+grow);const r=s.r;return[[r.x0-grow,r.y0-grow],[r.x1+grow,r.y0-grow],[r.x1+grow,r.y1+40],[r.x0-grow,r.y1+40]]}
function arBBox(p){let x0=1e9,y0=1e9,x1=-1e9,y1=-1e9;for(const[x,y]of p){x0=Math.min(x0,x);y0=Math.min(y0,y);x1=Math.max(x1,x);y1=Math.max(y1,y)}return{x0,y0,x1,y1}}
function arPath(pts,r=14){return (globalThis.ApertureUI&&ApertureUI.roundPoly)?ApertureUI.roundPoly(pts,r):null}
// layers (operator 16:58 PT): fewer, larger cells; desktop, workspace and user tools only (cluster and services live on the
// Services panel). Band 1 mirrors the five clock parents; band 2 = desk tools; band 3 = apps and the workspace, Tasks top centre.
const AR_SH=[{c:240},{c:404},{r:{x0:1720-700,x1:1720+700,y0:1215-640,y1:1352}},{r:AR.RECT,outer:1}];
const AR_LAY=[[[-200,-155,-112,-68,-25,20],['comms','day','weather','pc','media']],
 [[-200,-162,-133,-104,-76,-47,-18,20],['mail','desk','agenda','calendar','windows','perf','storage']],
 [[-200,-168,-136,-112,-68,-44,-12,20],['pinrecent','apps-a','launch','tasks','workspaces','wxweek','netpower']]];
// corner cells (operator 17:09 PT): the top-left and top-right cells can host a workspace (cycle) or merge with the workspace beside them
const AR_CORNER={launch:'CL',workspaces:'CR'};let AR_HIDE=new Set();
let AR_CELLS=null;let AR_PAINT_REG=[];
function arBuild(){if(AR_CELLS||!window.polygonClipping)return;const box=[[AR.RECT.x0,AR.RECT.y0],[AR.RECT.x1,AR.RECT.y0],[AR.RECT.x1,AR.RECT.y1],[AR.RECT.x0,AR.RECT.y1]];AR_CELLS=[];
 AR_LAY.forEach(([sp,names],k)=>{const outer=AR_SH[k+1].outer?box:arShapeP(AR_SH[k+1],-AR.G),band=polygonClipping.difference(polygonClipping.intersection([outer],[box]),[arShapeP(AR_SH[k],AR.G)]);
  for(let i=0;i<sp.length-1;i++){const mp=polygonClipping.intersection([arWedge(sp[i],sp[i+1])],band);let best=null,ba=0;for(const poly of mp){const bb=arBBox(poly[0]),ar=(bb.x1-bb.x0)*(bb.y1-bb.y0);if(ar>ba){ba=ar;best=poly[0]}}
   if(best&&ba>0){const pts=best.slice(0,-1),bb0=arBBox(pts);if(bb0.x1-bb0.x0<150||bb0.y1-bb0.y0<90)continue;AR_CELLS.push({id:names[i],k,i,pts,path:arPath(pts),bb:arBBox(pts)})}}})}
// ---------- gadget kit (operator 17:09 PT: same density and complexity as the left Services board; live data only) ----------
let AHIT=[];
const F_=(w,px)=>w+' '+px+'px "Segoe UI"';
function arSpan(pts,y0,y1,pad=9){let best=null;for(const y of[y0,(y0+y1)/2,y1]){const xs=[];for(let i=0;i<pts.length;i++){const a=pts[i],b=pts[(i+1)%pts.length];if((a[1]<=y&&b[1]>y)||(b[1]<=y&&a[1]>y))xs.push(a[0]+(y-a[1])*(b[0]-a[0])/(b[1]-a[1]))}
 xs.sort((a,b)=>a-b);let w=null;for(let i=0;i+1<xs.length;i+=2)if(!w||xs[i+1]-xs[i]>w[1]-w[0])w=[xs[i],xs[i+1]];if(!w)return null;best=best?[Math.max(best[0],w[0]),Math.min(best[1],w[1])]:w}return best&&best[1]-best[0]>2*pad+30?[best[0]+pad,best[1]-pad]:null}
const arHit=(x,y,w,h,act,tip)=>AHIT.push({x,y,w,h,act,tip:tip||['','']});
function arHead(c,card,y){const sp=arSpan(c.pts,y,y+14,12);if(!sp)return null;X.font=F_(700,10.5);const titleWidth=[...card.label].reduce((w,ch)=>w+X.measureText(ch).width+1.6,0);if(sp[1]-sp[0]<titleWidth+(card.cyc?66:0))return null;spaced(card.label,sp[0],y+11,card.c,F_(700,10.5),1.6);
 let r=sp[1];if(card.cyc){const w=58;X.beginPath();X.roundRect(r-w,y,w,15,7.5);X.fillStyle='rgba(147,75,255,.16)';X.fill();X.strokeStyle='rgba(147,75,255,.5)';X.lineWidth=1;X.stroke();txt('⇄ workspace',r-w/2,y+11,'#d9ccff',F_(600,8.5),'center');arHit(r-w,y,w,15,{k:'cyc',cell:c.id},['Use this cell for a workspace','or merge it with the workspace beside it']);r-=w+8}
 X.font=F_(700,10.5);const lw=X.measureText(card.label).width+card.label.length*1.6;if(r-sp[0]-lw>60)txt(card.sub||'',r,y+11,T.dim,F_(500,8.5),'right',r-sp[0]-lw-14);return y+22}
function arSec(c,y,t,right,col){const sp=arSpan(c.pts,y,y+12,12);if(!sp)return y+16;spaced(t,sp[0],y+9,col||T.mute,F_(700,8.5),1.2);if(right)txt(right,sp[1],y+9,T.dim,F_(500,8.5),'right');X.fillStyle='rgba(255,255,255,.06)';X.fillRect(sp[0],y+13,sp[1]-sp[0],1);return y+19}
// stat tiles: big coloured value + caps label (the Services board's headline row)
function arStats(c,y,items,h=38){const sp=arSpan(c.pts,y,y+h,12);if(!sp)return y;const g=6,n=items.length,w=(sp[1]-sp[0]-g*(n-1))/n;if(w<74)return arKV(c,y+12,items.map(it=>[it.l,it.v==null?null:String(it.v),it.c,it.act]),17)-6;/* too narrow for tiles: plain rows */items.forEach((it,i)=>{const x=sp[0]+i*(w+g);X.beginPath();X.roundRect(x,y,w,h,8);X.fillStyle='rgba(255,255,255,.035)';X.fill();X.strokeStyle='rgba(255,255,255,.06)';X.lineWidth=1;X.stroke();
 {const vs=it.v==null?'—':String(it.v);let fs=Math.min(19,h*.48);X.font=F_(600,fs);while(fs>11&&X.measureText(vs).width>w-14){fs-=1;X.font=F_(600,fs)}txt(vs,x+8,y+h*.56,it.v==null?T.dim:(it.c||T.ink),F_(600,fs),'left',w-12)}/* shrink to fit before truncating */spaced((it.l||'').toUpperCase(),x+8,y+h-6,T.dim,F_(700,7),0.8);if(it.act)arHit(x,y,w,h,it.act,it.tip)});return y+h+8}
function arGauge(x,y,r,f,col,big,lab,sub){X.beginPath();X.arc(x,y,r,0,7);X.strokeStyle='rgba(255,255,255,.07)';X.lineWidth=AR_UI.strokeWidth(X,r*.2);X.stroke();if(f!=null){X.beginPath();X.arc(x,y,r,-Math.PI/2,-Math.PI/2+2*Math.PI*Math.max(0.005,Math.min(1,f)));X.strokeStyle=col;X.lineCap='round';X.stroke();X.lineCap='butt'}
 txt(big,x,y+r*.18,T.ink,F_(600,r*.5),'center');if(lab)txt(lab,x,y+r*.55,T.dim,F_(700,Math.max(7,r*.2)),'center');if(sub)txt(sub,x,y+r+14,T.mute,F_(500,9.5),'center')}
function arLine(x,y,w,h,vals,col,fill,mn,mx){const v=vals.filter(q=>q!=null&&isFinite(q));if(v.length<2)return false;mn=mn??Math.min(...v);mx=mx??Math.max(...v);if(mx-mn<1e-6)mx=mn+1;X.beginPath();vals.forEach((q,i)=>{const xx=x+w*i/(vals.length-1),yy=y+h-h*((q??mn)-mn)/(mx-mn);i?X.lineTo(xx,yy):X.moveTo(xx,yy)});
 X.strokeStyle=col;X.lineWidth=1.3;X.stroke();if(fill){X.lineTo(x+w,y+h);X.lineTo(x,y+h);X.closePath();const g=AR_UI.material(()=>{const g=X.createLinearGradient(0,y,0,y+h);g.addColorStop(0,col+'55');g.addColorStop(1,col+'00');return g},col+'55');X.fillStyle=g;X.fill()}return true}
function arChart(c,y,h,series,cap,opt={}){const sp=arSpan(c.pts,y,y+h,12);if(!sp)return y;const x=sp[0],w=sp[1]-sp[0];X.fillStyle='rgba(29,24,50,.75)';X.beginPath();X.roundRect(x,y,w,h,6);X.fill();for(let g=1;g<4;g++){X.fillStyle='rgba(255,255,255,.04)';X.fillRect(x,y+h*g/4,w,1)}
 const all=series.flatMap(s=>s.v.filter(q=>q!=null&&isFinite(q)));let ok=false;if(all.length>1){const mn=opt.min??Math.min(...all),mx=(opt.max??Math.max(...all))||1;
  if(opt.bars)opt.bars.forEach((b,i)=>{const bw=w/opt.bars.length;X.fillStyle='rgba(43,231,223,.22)';const bh=(h-8)*(b||0)/100;X.fillRect(x+i*bw+1,y+h-4-bh,bw-2,bh)});
  for(const s of series)ok=arLine(x+4,y+5,w-8,h-10,s.v,s.c,s.fill,mn,mx*(opt.max?1:1.08))||ok}
 if(!ok)txt('collecting · history builds while the desk runs',x+w/2,y+h/2+4,T.dim,F_(500,9.5),'center');let lx=x;for(const s of series){if(!s.l)continue;X.fillStyle=s.c;X.fillRect(lx,y+h+7,8,2);lx+=12+txt(s.l,lx+12,y+h+11,T.mute,F_(500,9))+16}if(cap)txt(cap,sp[1],y+h+11,T.dim,F_(500,9),'right');return y+h+20}
function arKV(c,y,rows,pitch){const p=pitch||17;for(const r of rows){const sp=arSpan(c.pts,y-11,y+4,12);if(!sp||sp[1]-sp[0]<80){y+=p;continue}const w=sp[1]-sp[0];
 if(r.dot){X.beginPath();X.arc(sp[0]+3,y-4,3,0,7);X.fillStyle=r.dot;X.fill()}const lx=sp[0]+(r.dot?11:0);txt(r[0],lx,y,r.lc||T.mute,F_(500,10.5),'left',w*.52);
 if(r.spark){arLine(sp[1]-w*.38,y-10,w*.16,11,r.spark,r.sc||T.teal)}txt(r[1]??'—',sp[1],y,r[1]==null?T.dim:(r[2]||T.ink),F_(600,10.5),'right',r.spark?w*.2:w*.46);
 if(r.sub){txt(r.sub,lx,y+12,T.dim,F_(500,9),'left',w-12);y+=11}X.fillStyle='rgba(255,255,255,.045)';X.fillRect(sp[0],y+5,w,1);if(r[3])arHit(sp[0],y-12,w,r.sub?28:17,r[3],[r[0],r[4]||r[1]||'']);y+=p}return y}
function arBars(c,y,rows,pitch){const p=pitch||17;for(const r of rows){const sp=arSpan(c.pts,y-10,y+6,12);if(!sp){y+=p;continue}const w=sp[1]-sp[0],bw=Math.min(160,w*.42);txt(r[0],sp[0],y,T.mute,F_(500,10),'left',w-bw-60);
 X.fillStyle='rgba(255,255,255,.07)';X.beginPath();X.roundRect(sp[1]-bw-54,y-6,bw,5,2.5);X.fill();X.fillStyle=r[3]||T.teal;X.beginPath();X.roundRect(sp[1]-bw-54,y-6,Math.max(2,bw*Math.max(0,Math.min(1,r[1]||0))),5,2.5);X.fill();txt(r[2],sp[1],y,T.ink,F_(600,10),'right',50);
 if(r[4])arHit(sp[0],y-11,w,16,r[4],r[5]);y+=p}return y}
function arTiles(c,y,list,sz=26,pitch=50,maxRows=9){let i=0,rows=0;const lf=F_(500,Math.max(8.5,sz/4.4).toFixed(1));while(i<list.length&&rows<maxRows&&y<c.bb.y1-sz){const sp=arSpan(c.pts,y,y+sz+14,10);if(!sp){y+=sz+12;continue}const n=Math.max(1,Math.floor((sp[1]-sp[0])/pitch)),pw=(sp[1]-sp[0])/n;
 for(let k=0;k<n&&i<list.length;k++,i++){const it=list[i],x=sp[0]+k*pw+(pw-sz)/2,im=it.icon?iconImg(it.icon):null;X.beginPath();X.roundRect(x-3,y-3,sz+6,sz+6,8);X.fillStyle=it.on?'rgba(43,231,223,.10)':'rgba(255,255,255,.025)';X.fill();
  if(im)X.drawImage(im,x,y,sz,sz);else{X.beginPath();X.roundRect(x,y,sz,sz,sz*.24);X.fillStyle=it.c||HUE(it.n);X.globalAlpha*=.9;X.fill();X.globalAlpha/=.9;txt(it.g||ini(it.n),x+sz/2,y+sz*.64,T.bg,F_(700,Math.round(sz/2.8)),'center')}
  if(it.dot){X.beginPath();X.arc(x+sz,y,3.5,0,7);X.fillStyle=it.dot;X.fill();X.strokeStyle=T.bg;X.lineWidth=1.5;X.stroke()}if(it.on){X.fillStyle=T.teal;X.fillRect(x+sz*.3,y+sz+3,sz*.4,2)}
  txt(it.n,x+sz/2,y+sz+6+sz/4.4,it.on?T.ink:T.mute,lf,'center',pw-4);if(it.act)arHit(x-4,y-4,sz+8,sz+16,it.act,[it.n,it.tip||''])}y+=sz+14+sz/4;rows++}return y}
function arChips(c,y,list,h=17){let sp=arSpan(c.pts,y-11,y+6,12);if(!sp)return y;let x=sp[0];for(const ch of list){X.font=F_(600,9.5);const w=X.measureText(ch.t).width+16+(ch.sw?10:0);if(x+w>sp[1]){y+=h+4;sp=arSpan(c.pts,y-11,y+6,12);if(!sp)break;x=sp[0]}
 X.beginPath();X.roundRect(x,y-h+5,w,h,h/2);X.fillStyle=ch.on?'rgba(43,231,223,.16)':'rgba(255,255,255,.045)';X.fill();X.strokeStyle=ch.on?'rgba(43,231,223,.65)':'rgba(255,255,255,.07)';X.lineWidth=1;X.stroke();
 if(ch.sw){X.beginPath();X.arc(x+9,y-h/2+5,3.5,0,7);X.fillStyle=ch.sw;X.fill()}txt(ch.t,x+w/2+(ch.sw?5:0),y+1,ch.on?'#dffffd':T.mute,F_(600,9.5),'center');if(ch.act)arHit(x,y-h+5,w,h,ch.act,[ch.t,ch.tip||'']);x+=w+5}return y+h+5}
function arCalm(c,y,s){const sp=arSpan(c.pts,y-10,y+4,12);if(sp)txt(s,sp[0],y,T.dim,F_(500,10),'left',sp[1]-sp[0]);return y+16}
const arHv=h=>h.map(b=>b.s/b.n);
const arDur=s=>s<3600?Math.round(s/60)+' min':Math.floor(s/3600)+' h '+Math.round(s%3600/60)+' m';
// history that survives a page reload (per-viewer convenience; the source of truth is the live poll)
try{const h=JSON.parse(localStorage.getItem('cenHist')||'null');if(h&&typeof HIST!=='undefined'){const cut=Math.floor(Date.now()/1e4)-360;for(const k in HIST)if(h[k])HIST[k].push(...h[k].filter(b=>b.b>cut))}}catch(e){}
setInterval(()=>{try{localStorage.setItem('cenHist',JSON.stringify(HIST))}catch(e){}},60000);
// ---------- cards ----------
function arCards(){const A=(typeof APPS!=='undefined'&&APPS)||{},ins=A.installed||[],o=olk(),w=wx(),p=PCD,m=LIVE&&LIVE.music,ch=(DAY&&DAY.comms&&DAY.comms.channels)||{},C=CTL||{},tr=C.tray||{},au=C.audio||{},hue=C.hue||{},lt=C.light||{};
 const none=(c,y,s)=>arCalm(c,y,s||'source not connected yet');
 const app=(a)=>({n:a.name,icon:a.id,act:{k:'launch',id:a.id},on:(A.windows||[]).some(x=>x.app===a.id),tip:(A.windows||[]).some(x=>x.app===a.id)?'open · click to launch another':'click to launch'});
 const sorted=ins.slice().sort((a,b)=>a.name.localeCompare(b.name)),findApp=n=>ins.find(a=>a.name.toLowerCase().includes(n));
 const CHN=[['discord','Discord',T.vio,'discord'],['whatsapp','WhatsApp',T.green,'whatsapp'],['phonelink','Phone',T.amber,'phone link'],['linkedin','LinkedIn',T.mute,'linkedin']];
 const chk=CHN.map(q=>q[0]).filter(k=>ch[k]),unread=chk.length?chk.reduce((a,k)=>a+(ch[k].unread||0),0):null,missed=chk.length?chk.reduce((a,k)=>a+(ch[k].missed||0),0):null;
 const evs=(o&&o.events)||[],tasks=(o&&o.tasks)||[],today=new Date().toDateString(),now=Date.now();
 const dueIn=d=>{if(!d)return null;const t=new Date(d+'T23:59').getTime();return Math.floor((t-now)/864e5)};
 const sp=(id,op)=>({k:'act',uuid:'net.moosenet.spotify',settings:{op}});
 return{
 // ===== band 1: the five clock parents, one level deeper =====
 comms:{label:'COMMS',c:T.vio,sub:unread==null?'':unread?'WAITING':'CLEAR',f:(c,y)=>{if(unread==null)return none(c,y,'communications source not connected');y=arStats(c,y,[{v:unread,l:'unread',c:unread?T.vio:T.dim},{v:missed,l:'missed',c:missed?T.pink:T.dim}],34);
  return arKV(c,y+8,CHN.map(([k,l,col,an])=>{const q=ch[k]||{},a=findApp(an);const r=[l,q.unread?String(q.unread):'—',q.unread?col:T.dim,a?{k:'launch',id:a.id}:null,a?'open '+a.name:''];r.dot=q.unread?col:'rgba(255,255,255,.12)';if(!ch[k]){r[1]=null}else if(!q.unread)r[1]='clear';r.sub=q.unread&&q.last?'latest '+q.last:'';return r}),19)}},
 day:{label:'DAY',c:T.teal,sub:new Date().toLocaleDateString([],{weekday:'long'}).toUpperCase(),f:(c,y)=>{if(!o)return none(c,y,'calendar loading');
  const up=(upcoming()||[]).filter(e=>!e.all_day),nx=up[0],sp0=arSpan(c.pts,y,y+40,12);
  if(nx&&sp0){const mins=Math.round((new Date(nx.start)-now)/6e4);txt(mins<=0?'now':mins<60?'in '+mins+' min':'at '+hm(nx.start),sp0[0],y+10,mins<=30?T.teal:T.mute,F_(600,10));txt(nx.title,sp0[0],y+28,T.ink,F_(600,14),'left',sp0[1]-sp0[0]);arHit(sp0[0],y,sp0[1]-sp0[0],34,{k:'surface',tab:'calendar'},[nx.title,hm(nx.start)+' – '+hm(nx.end)]);y+=42}else y=arCalm(c,y+8,'no timed events in 48 h')+4;
  // today strip: 24 h, event blocks, now marker
  const s1=arSpan(c.pts,y,y+22,12);if(s1){const x=s1[0],ww=s1[1]-s1[0],d0=new Date();d0.setHours(0,0,0,0);X.fillStyle='rgba(29,24,50,.9)';X.beginPath();X.roundRect(x,y,ww,12,4);X.fill();
   for(const e of evs){if(e.all_day||new Date(e.start).toDateString()!==today)continue;const a=(new Date(e.start)-d0)/864e5,b=(new Date(e.end||e.start)-d0)/864e5;X.fillStyle='rgba(43,231,223,.55)';X.fillRect(x+ww*a,y+2,Math.max(3,ww*(b-a)),8)}
   const k=(now-d0)/864e5;X.fillStyle=T.amber;X.fillRect(x+ww*k-1,y-2,2,16);[0,6,12,18].forEach(hh=>txt(String(hh),x+ww*hh/24,y+22,T.dim,F_(500,8),'left'));y+=32}
  const od=tasks.filter(t=>dueIn(t.due)!=null&&dueIn(t.due)<0).length,dt=tasks.filter(t=>dueIn(t.due)===0).length,et=evs.filter(e=>new Date(e.start).toDateString()===today).length;
  return arKV(c,y+6,[['events today',String(et)],['tasks due today',String(dt),dt?T.amber:null,{k:'surface',tab:'task',i:0}],['overdue',String(od),od?T.red:T.dim]],17)}},
 weather:{label:'WEATHER',c:T.amber,sub:(w&&w.place||'').toUpperCase(),f:(c,y)=>{if(!w)return none(c,y,'weather loading');const cu=w.current,dl=w.daily||{},s0=arSpan(c.pts,y,y+34,12);if(!s0)return y;
  txt(Math.round(cu.temperature_2m)+'°',s0[0],y+28,T.ink,F_(300,32));txt(WMO[cu.weather_code]||'',s0[0]+70,y+14,T.ink,F_(600,11),'left',s0[1]-s0[0]-70);txt(`feels ${Math.round(cu.apparent_temperature??cu.temperature_2m)}° · ${dl.temperature_2m_max?Math.round(dl.temperature_2m_max[0])+'° / '+Math.round(dl.temperature_2m_min[0])+'°':''}`,s0[0]+70,y+28,T.mute,F_(500,9.5),'left',s0[1]-s0[0]-70);
  y+=40;const h=w.hourly;if(h){const n=new Date();n.setMinutes(0,0,0);const i0=Math.max(0,h.time.findIndex(t=>new Date(t)>=n));y=arChart(c,y,30,[{v:h.temperature_2m.slice(i0,i0+12),c:T.amber,fill:true}],'next 12 h · rain '+Math.max(...h.precipitation_probability.slice(i0,i0+12))+'%',{bars:h.precipitation_probability.slice(i0,i0+12)})}
  return arKV(c,y,[['wind · humidity',Math.round(cu.wind_speed_10m)+' mph · '+cu.relative_humidity_2m+'%']])}},
 pc:{label:'DORK-SLAYER',c:T.teal,sub:p?(p.gpu_name||'').toUpperCase():'',f:(c,y)=>{if(!p)return none(c,y,'PC sensors unavailable');const s0=arSpan(c.pts,y,y+78,12);if(s0){const ww=s0[1]-s0[0],r=Math.min(28,ww/6);
   arGauge(s0[0]+ww*.22,y+r+4,r,(p.cpu_pct||0)/100,T.vio,num(p.cpu_pct)+'%','CPU',num(p.cpu_c)+'° · '+num(p.cpu_w)+' W');arGauge(s0[0]+ww*.72,y+r+4,r,(p.gpu_pct||0)/100,T.teal,num(p.gpu_pct)+'%','GPU',num(p.gpu_c)+'° · '+num(p.gpu_w)+' W');y+=2*r+30}
  y=arBars(c,y,[['RAM',p.ram_used_gb/p.ram_total_gb,num(p.ram_used_gb,1)+' / '+num(p.ram_total_gb,0)+' G',T.vio],['VRAM',p.vram_used_gb/p.vram_total_gb,num(p.vram_used_gb,1)+' / '+num(p.vram_total_gb,0)+' G',T.teal]],17);
  return arKV(c,y+2,[['coolant · pump',num(p.water_est_c,1)+'° · '+num(p.pump_pct)+'%'],['desk power',num(p.load_w)+' W',null]],16)}},
 media:{label:'MEDIA',c:T.pink,sub:m&&m.track?(m.playing===true?'PLAYING':m.playing===false?'PAUSED':''):'',f:(c,y)=>{if(!m||!m.track)return none(c,y,'nothing playing');const s0=arSpan(c.pts,y,y+60,12);if(!s0)return y;const ww=s0[1]-s0[0];
  txt(m.track,s0[0],y+12,T.ink,F_(600,12.5),'left',ww);txt(m.artist||'',s0[0],y+27,T.mute,F_(500,10),'left',ww);txt(m.album||'',s0[0],y+40,T.dim,F_(500,9),'left',ww);y+=50;
  if(m.duration_ms){const k=Math.min(1,(m.progress_ms||0)/m.duration_ms),f=ms=>Math.floor(ms/6e4)+':'+String(Math.floor(ms/1e3)%60).padStart(2,'0');X.fillStyle='rgba(255,255,255,.08)';X.fillRect(s0[0],y,ww,3);X.fillStyle=T.pink;X.fillRect(s0[0],y,ww*k,3);txt(f(m.progress_ms||0),s0[0],y+14,T.dim,F_(500,8.5));txt(f(m.duration_ms),s0[1],y+14,T.dim,F_(500,8.5),'right');y+=24}
  const b=[['⏮','prev'],[m.playing?'⏸':'▶','play'],['⏭','next'],['♥','like']],bw=Math.min(34,(ww-12)/4);b.forEach(([g,op],i)=>{const x=s0[0]+i*(ww/4)+(ww/4-bw)/2;X.beginPath();X.roundRect(x,y,bw,24,12);X.fillStyle=op==='play'?'rgba(240,106,207,.2)':'rgba(255,255,255,.05)';X.fill();txt(g,x+bw/2,y+16,op==='play'?'#ffd6f3':T.mute,F_(600,12),'center');arHit(x,y,bw,24,sp('',op),['Spotify',op])});return y+32}},
 // ===== band 2: desk tools =====
 mail:{label:'MAIL',c:T.vio,sub:'OUTLOOK',f:(c,y)=>{if(!o)return none(c,y,(DAY&&DAY.outlook&&DAY.outlook.error)||'mail loading');const ac=(o.mail||[]).filter(q=>q.acct&&!/^(Archives|Internet)/i.test(q.acct)),tot=o.unread||0,em=ch.email||{};
  y=arStats(c,y,[{v:tot,l:'unread',c:tot?T.vio:T.dim,act:{k:'surface',tab:'mail'}},{v:ac.length,l:'accounts'},{v:em.last||null,l:'latest'}],36);y=arSec(c,y+2,'ACCOUNTS',tot+' unread');
  return arBars(c,y+10,ac.map(q=>[q.acct,tot?q.unread/tot:0,q.unread?q.unread+' unread':'clear',T.vio,{k:'surface',tab:'mail'},[q.acct,q.unread+' unread']]),18)}},
 desk:{label:'DESK',c:T.teal,sub:'AUDIO · LIGHTS · SCENES',f:(c,y)=>{
  y=arSec(c,y,'AUDIO',(au.out||'—')+(au.micmute==='1'?' · mic muted':''));y=arChips(c,y+12,[['Headset','out headset',au.out==='headset'],['Speakers','out speakers',au.out==='speakers'],['Mic '+(au.micmute==='1'?'muted':'live'),'micmute',au.micmute!=='1']].map(([t,cmd,on])=>({t,on,act:{k:'audio',cmd},tip:'audio'})));
  const chs=[{name:'Master',vol:String(au.master||'').split('|')[0],mute:String(au.master||'').split('|')[1]==='1',color:T.ink}].concat(au.channels||[]);
  for(const q of chs){const s0=arSpan(c.pts,y-9,y+5,12);if(!s0){y+=18;continue}const ww=s0[1]-s0[0],bx=s0[0]+ww*.3,bw=ww*.56,v=Math.max(0,Math.min(1,parseFloat(q.vol)||0)),pk=Math.max(0,Math.min(1,parseFloat(q.peak)||0));
   txt(q.name,s0[0],y,q.mute?T.dim:T.mute,F_(500,10),'left',ww*.28);X.fillStyle='rgba(255,255,255,.07)';X.beginPath();X.roundRect(bx,y-7,bw,7,3.5);X.fill();X.fillStyle=q.mute?T.dim:(q.color||T.teal);X.beginPath();X.roundRect(bx,y-7,Math.max(3,bw*v),7,3.5);X.fill();
   if(pk>0){X.fillStyle='rgba(255,255,255,.55)';X.fillRect(bx+bw*pk,y-9,1.5,11)}txt(q.mute?'muted':Math.round(v*100)+'%',s0[1],y,q.mute?T.dim:T.ink,F_(600,10),'right');
   const nm=q.name==='Master'?'master':q.name;AHIT.push({x:bx,y:y-10,w:bw,h:14,act:{k:'vol',name:nm,x0:bx,w:bw},tip:[q.name,'click to set volume']});y+=18}
  y=arSec(c,y+4,'LIGHTS',hue.paired?(hue.groups||[]).filter(g=>g.on).length+' / '+(hue.groups||[]).length+' rooms on':'hue not paired');
  if(hue.paired){y=arChips(c,y+12,(hue.groups||[]).map(g=>({t:g.name+' '+(g.on?Math.round((g.bri||0)/2.54)+'%':'off'),on:g.on,act:{k:'act',uuid:'net.moosenet.hue',settings:{op:'toggle',target:g.id}},tip:'toggle room'})));
   y=arChips(c,y+2,(hue.lights||[]).map(l=>({t:l.name,on:l.on&&l.reach,sw:l.on?l.col:'#333',act:{k:'act',uuid:'net.moosenet.hue',settings:{op:'toggle',target:l.id}},tip:l.reach?'toggle light':'unreachable'})))}
  y=arSec(c,y+4,'SCENE',(lt.scene||'').replace(/-/g,' '));return arChips(c,y+12,[['Normal','normal',false],['Builds','build',tr.builder==='1'],['Tdarr','tdarr',tr.tdarr==='1'],['Full power','full',tr.full_power==='1'],['Game','game',tr.game==='1'],['Night','overnight',tr.overnight==='1']].map(([t,op,on])=>({t,on,act:{k:'op',op},tip:'desktop scene'})))}},
 agenda:{label:'AGENDA',c:T.teal,sub:'48 H',f:(c,y)=>{const u=upcoming();if(!u)return none(c,y,'calendar loading');if(!u.length)return arCalm(c,y+4,'clear for 48 h');let last='';
  for(const e of u.slice(0,10)){const d=new Date(e.start),day=d.toDateString()===today?'TODAY':d.toLocaleDateString([],{weekday:'long'}).toUpperCase();if(day!==last){y=arSec(c,y+2,day,'');last=day;y+=8}
   const r=[e.all_day?'all day':hm(e.start),e.title,null,{k:'surface',tab:'calendar'},e.title];r.sub=e.end&&!e.all_day?arDur((new Date(e.end)-d)/1e3)+(e.where?' · '+e.where:''):(e.cal||'');y=arKV(c,y,[r],20)}return y}},
 calendar:{label:'CALENDAR',c:T.teal,sub:new Date().toLocaleDateString([],{month:'short',year:'numeric'}).toUpperCase(),f:(c,y)=>{const s0=arSpan(c.pts,y+20,y+90,10);if(!s0)return y;const d=new Date(),y0=d.getFullYear(),m0=d.getMonth(),start=(new Date(y0,m0,1).getDay()+6)%7,days=new Date(y0,m0+1,0).getDate(),cw=(s0[1]-s0[0])/7,rh=Math.min(20,(c.bb.y1-y-40)/7);
  const has=new Set(evs.map(e=>new Date(e.start)).filter(t=>t.getMonth()===m0).map(t=>t.getDate()));['M','T','W','T','F','S','S'].forEach((l,i)=>txt(l,s0[0]+cw*i+cw/2,y+8,T.dim,F_(700,8),'center'));
  for(let n=1;n<=days;n++){const cc=(start+n-1)%7,r=Math.floor((start+n-1)/7),cx=s0[0]+cw*cc+cw/2,cy=y+24+r*rh;if(n===d.getDate()){X.beginPath();X.arc(cx,cy-3.5,8,0,7);X.fillStyle='rgba(43,231,223,.18)';X.fill();X.strokeStyle=T.teal;X.lineWidth=1;X.stroke()}
   txt(n,cx,cy,n===d.getDate()?T.teal:cc>4?T.mute:T.ink,F_(500,9.5),'center');if(has.has(n)){X.beginPath();X.arc(cx,cy+4,1.6,0,7);X.fillStyle=T.amber;X.fill()}}arHit(s0[0],y,s0[1]-s0[0],rh*7+20,{k:'surface',tab:'calendar'},['Calendar','open the calendar workspace']);return y+24+rh*6}},
 windows:{label:'WINDOWS',c:T.pink,sub:(A.windows||[]).length+' OPEN',f:(c,y)=>{const g=ringItems('windows');if(!g.length)return none(c,y,'window list loading');
  return arKV(c,y,g.map(q=>{const r=[q.name,q.sub||'',q.on?T.teal:T.mute,q.act,q.title];r.dot=q.on?T.teal:'rgba(255,255,255,.14)';r.lc=q.on?T.ink:T.mute;return r}),17)}},
 perf:{label:'PERFORMANCE',c:T.vio,sub:'DORK-SLAYER · 1 H',f:(c,y)=>{if(!p)return none(c,y,'PC sensors unavailable');
  y=arStats(c,y,[{v:num(p.cpu_pct)+'%',l:'cpu',c:T.vio},{v:num(p.gpu_pct)+'%',l:'gpu',c:T.teal},{v:num(p.cpu_c)+'°',l:'cpu temp',c:(p.cpu_c||0)>=85?T.red:T.amber},{v:num(p.load_w)+' W',l:'desk',c:T.amber}],36);
  y=arSec(c,y+2,'LOAD','1 h');y=arChart(c,y+4,46,[{v:arHv(HIST.cpu),c:T.vio,l:'CPU',fill:true},{v:arHv(HIST.gpu),c:T.teal,l:'GPU'}],'',{min:0,max:100});
  y=arSec(c,y,'TEMPERATURE','°C');y=arChart(c,y+4,40,[{v:arHv(HIST.cpuc),c:T.amber,l:'CPU'},{v:arHv(HIST.gpuc),c:T.teal,l:'GPU'}],'');
  const cs=p.cores||[];if(cs.length){y=arSec(c,y,'THREADS',cs.length+' · busiest '+num(Math.max(...cs))+'%');const s0=arSpan(c.pts,y+2,y+30,12);if(s0){const n=cs.length,wd=(s0[1]-s0[0])/n;cs.forEach((v,i)=>{X.fillStyle='rgba(29,24,50,.9)';X.fillRect(s0[0]+i*wd+1,y+2,wd-2,26);X.fillStyle=v>85?T.amber:T.vio;X.fillRect(s0[0]+i*wd+1,y+28-26*v/100,wd-2,26*v/100)});y+=38}}
  y=arSec(c,y,'COOLING',p.fan_mode||'');return arBars(c,y+10,[['pump',(p.pump_pct||0)/100,num(p.pump_rpm)+' rpm',T.teal],['radiator',(p.radiator_pct||0)/100,num(p.rad_rpm)+' rpm',T.teal],['case',(p.case_pct||0)/100,num(p.case_pct)+'%',T.teal]],17)}},
 storage:{label:'STORAGE',c:T.pink,sub:'DRIVES',f:(c,y)=>{const ds=((p&&p.disks)||[]).slice().sort((a,b)=>a.name.localeCompare(b.name));if(!ds.length)return none(c,y,'PC sensors unavailable');const fr=ds.reduce((a,d)=>a+d.free_gb,0),tt=ds.reduce((a,d)=>a+d.total_gb,0);
  y=arStats(c,y,[{v:(fr/1000).toFixed(1)+' T',l:'free',c:T.pink},{v:(tt/1000).toFixed(1)+' T',l:'total'}],34);return arBars(c,y+8,ds.map(d=>{const u=1-d.free_gb/d.total_gb;return[d.name+':',u,Math.round(d.free_gb)+' G free',u>.9?T.red:u>.8?T.amber:T.pink]}),17)}},
 // ===== band 3: apps and the workspace =====
 pinrecent:{label:'SEARCH · PINNED · RECENT',c:T.amber,sub:'APPS',f:(c,y)=>{   // operator 01:00 PT: app search lives here (Win key focuses it)
  {const sp=arSpan(c.pts,y-2,y+30,12);if(sp){ARQ_POS={x:sp[0],y:y-2,w:sp[1]-sp[0]};y+=40}}
  const q=(typeof arqVal==='function'?arqVal():'');if(q){const ms=runMatches(q).slice(0,14);ARQ_TOP=ms[0]||null;y=arSec(c,y,'RESULTS',ms.length?ms.length+' match'+(ms.length>1?'es':'')+' · Enter opens the first':'no match');
   return arKV(c,y+10,ms.map((m,i)=>[(i?'':'▸ ')+m.name,m.act.k==='launch'?'app':'service',i?null:T.teal,m.act]),17)}ARQ_TOP=null;
  const pi=(A.pinned||[]).map(id=>ins.find(a=>a.id===id)).filter(Boolean);y=pi.length?arTiles(c,y,pi.map(app),30,58,1):arCalm(c,y,'pin apps with ☆ in All apps');
  y=arSec(c,y+2,'RECENT','');return arKV(c,y+10,(A.recent||[]).slice(0,8).map(r=>[r.name,ago2(r.at),null,{k:'launch',id:r.id}]),17)}},
 'apps-a':{label:'ALL APPS',c:T.teal,sub:ins.length+' INSTALLED · '+new Set((A.windows||[]).map(x=>x.app)).size+' RUNNING',f:(c,y)=>{for(const[cat,l]of[['work','WORK'],['tools','TOOLS'],['other','OTHER']]){const L=sorted.filter(a=>(a.cat||'other')===cat);if(!L.length)continue;y=arSec(c,y,l,String(L.length));y=arTiles(c,y+6,L.map(app),26,52,3)}return y}},
 launch:{label:'LAUNCHPAD',c:T.vio,sub:'TOOLS · SHOWS · SCENES',cyc:true,f:(c,y)=>{const it=ringItems('constellation').filter(q=>!q.act||q.act.k==='launch');y=arSec(c,y,'CONSTELLATION TOOLS',it.filter(q=>q.icon).length+' installed');
  y=arTiles(c,y+6,it.map(q=>({n:q.name,icon:q.icon,g:q.glyph,on:(A.windows||[]).some(x=>x.app===q.icon),act:q.act,tip:q.icon?'launch':'not installed'})),34,90,1);
  const sh=C.shows||[];if(sh.length){y=arSec(c,y+2,'SHOWS',C.show_running?'running: '+C.show_running:'tap to arm, again to start');y=arChips(c,y+12,sh.map(s=>({t:s.title,on:s.armed||C.show_running===s.id,act:{k:'show',id:s.id},tip:s.armed?'armed · tap again to start':'arm this show'})))}
  const sc=(C.scenes||[]);if(sc.length){y=arSec(c,y+2,'LIGHT SCENES',(lt.scene||'').replace(/-/g,' '));y=arChips(c,y+12,sc.slice(0,18).map(s=>({t:s.name,on:lt.scene===s.id,sw:(s.pal||[])[0],act:{k:'light',k2:'scene',v:s.id},tip:s.cat})))}return y}},
 tasks:{label:'TASKS',c:T.teal,sub:'OUTLOOK',f:(c,y)=>{if(!o)return none(c,y,'tasks loading');const od=tasks.filter(t=>dueIn(t.due)!=null&&dueIn(t.due)<0).length,wk=tasks.filter(t=>{const d=dueIn(t.due);return d!=null&&d>=0&&d<7}).length;
  y=arStats(c,y,[{v:tasks.length,l:'open'},{v:wk,l:'due 7 d',c:wk?T.amber:T.dim},{v:od,l:'overdue',c:od?T.red:T.dim}],32);if(!tasks.length)return arCalm(c,y+6,'no open tasks');
  return arKV(c,y+10,tasks.slice(0,10).map((q,i)=>{const d=dueIn(q.due);return['▸ '+q.title,q.due?(d<0?Math.abs(d)+' d late':d===0?'today':d===1?'tomorrow':'in '+d+' d'):'—',d!=null&&d<0?T.red:d!=null&&d<=1?T.amber:T.mute,{k:'surface',tab:'task',i},'open as a workspace']}),17)}},
 workspaces:{label:'WORKSPACES',c:T.vio,sub:'PERSONAL OS',cyc:true,f:(c,y)=>{const open=(typeof WSP!=='undefined'?WSP:[]).filter(q=>!q.closing);y=arSec(c,y,'OPEN',open.length?open.length+' on the desk':'none open');
  if(open.length)y=arKV(c,y+10,open.map(q=>{const r=[((typeof WTYPES!=='undefined'&&WTYPES[q.type])||{}).n+(q.title?' · '+q.title:''),q.slot+(q.merged?' + cell':''),T.mute,{k:'wsfocus',id:q.id},'flash it'];r.dot=((typeof WTYPES!=='undefined'&&WTYPES[q.type])||{}).c;r.lc=T.ink;return r}),17);else y+=4;
  y=arSec(c,y+2,'START','opens in the free space around the array');return arTiles(c,y+6,Object.entries(typeof WTYPES!=='undefined'?WTYPES:{}).map(([k,t])=>({n:t.n,g:t.g,c:t.c,act:{k:'surface',tab:k},tip:t.d})),30,70,2)}},
 wxweek:{label:'WEATHER',c:T.amber,sub:'24 H · 7 DAY',f:(c,y)=>{if(!w||!w.daily)return none(c,y,'loading');const h=w.hourly,d=w.daily;if(h){const n=new Date();n.setMinutes(0,0,0);const i0=Math.max(0,h.time.findIndex(t=>new Date(t)>=n));
   y=arChart(c,y,54,[{v:h.temperature_2m.slice(i0,i0+24),c:T.amber,fill:true,l:'temp'}],`${Math.round(Math.min(...h.temperature_2m.slice(i0,i0+24)))}°–${Math.round(Math.max(...h.temperature_2m.slice(i0,i0+24)))}° · rain bars`,{bars:h.precipitation_probability.slice(i0,i0+24)})}
  const lo=Math.min(...d.temperature_2m_min),hi=Math.max(...d.temperature_2m_max);y=arSec(c,y,'7 DAY',Math.round(lo)+'° – '+Math.round(hi)+'°');y+=10;
  for(let i=0;i<Math.min(7,d.time.length);i++){const s0=arSpan(c.pts,y-10,y+5,12);if(!s0){y+=19;continue}const ww=s0[1]-s0[0],bx=s0[0]+ww*.42,bw=ww*.34;txt(i?new Date(d.time[i]+'T12:00').toLocaleDateString([],{weekday:'short'}):'Today',s0[0],y,i?T.mute:T.ink,F_(500,10.5));txt(WMO[d.weather_code[i]]||'',s0[0]+ww*.13,y,T.dim,F_(500,9.5),'left',ww*.27);
   txt(Math.round(d.temperature_2m_min[i])+'°',bx-6,y,T.mute,F_(500,10),'right');X.fillStyle='rgba(255,255,255,.07)';X.beginPath();X.roundRect(bx,y-6,bw,5,2.5);X.fill();const a=(d.temperature_2m_min[i]-lo)/(hi-lo||1),b=(d.temperature_2m_max[i]-lo)/(hi-lo||1),g=AR_UI.material(()=>{const g=X.createLinearGradient(bx,0,bx+bw,0);g.addColorStop(0,T.teal);g.addColorStop(1,T.amber);return g},T.teal);X.fillStyle=g;X.beginPath();X.roundRect(bx+bw*a,y-6,Math.max(4,bw*(b-a)),5,2.5);X.fill();
   txt(Math.round(d.temperature_2m_max[i])+'°',s0[1],y,T.ink,F_(600,10),'right');y+=19}
  if(d.sunrise)y=arKV(c,y+4,[['sunrise · sunset',hm(d.sunrise[0])+' · '+hm(d.sunset[0])]]);return y}},
 netpower:{label:'NETWORK · POWER',c:T.teal,sub:'1 H',f:(c,y)=>{if(!p)return none(c,y,'PC sensors unavailable');const pw=arHv(HIST.pw),avg=pw.length?pw.reduce((a,b)=>a+b,0)/pw.length:null;
  y=arStats(c,y,[{v:num(p.net_rx_mbps,1),l:'↓ mb/s',c:T.teal},{v:num(p.net_tx_mbps,1),l:'↑ mb/s',c:T.pink},{v:num(p.load_w)+' W',l:'now',c:T.amber},{v:avg!=null?Math.round(avg)+' W':null,l:'1 h avg'}],34);
  y=arChart(c,y+2,40,[{v:arHv(HIST.rx),c:T.teal,l:'down',fill:true},{v:arHv(HIST.tx),c:T.pink,l:'up'}],'',{min:0});return arChart(c,y,34,[{v:pw,c:T.amber,l:'desk W',fill:true}],'',{min:0})}}}}
// ---------- draw + hit + region ----------
let AR_PHASE_FROM=AR_LAY.map(()=>0),AR_LINK_FROM=AR_LAY.map(()=>0),AR_INTERRUPTED=false;
function arCaptureFrom(now,v){const f=AR_LAY.map((_,k)=>arProg(now,k)),l=AR_LAY.map((_,k)=>arLinkProg(now,k));AR_PHASE_FROM=f;AR_LINK_FROM=l;AR_INTERRUPTED=!!v&&f.some(x=>x>.001);return f.some(x=>x>.001)||l.some(x=>x>.001)}
function arProg(now,k){const t=now-T0;if(RM)return TGT?1:0;const from=AR_PHASE_FROM[k];return TGT?from+(1-from)*E_C(cl((t-(AR_INTERRUPTED&&from>.001?0:260+k*90))/320)):from*(1-E_X(cl((t-(4-k)*30)/180)))}
function arLinkProg(now,k){const t=now-T0;if(RM)return TGT?1:0;const from=AR_LINK_FROM[k];return TGT?from+(1-from)*E_C(cl((t-(AR_INTERRUPTED&&from>.001?0:200+k*90))/320)):from*(1-E_X(cl((t-(4-k)*30-40)/180)))}
let ARQ_POS=null,ARQ_TOP=null;
function drawArray(now){AHIT=[];ARQ_POS=null;arBuild();const M=arProg(now,0)>.001?arCards():{},plan=typeof wzPlan==='function'?wzPlan(now):[];
 /* operator 2026-12-11 16:33 PT: no dock bridge bars on the primary widget; cards join the hub directly. */if(false&&globalThis.ApertureAssemblyLinks)ApertureAssemblyLinks.draw({active:!HIDE,cells:AR_CELLS||[],hidden:AR_HIDE,C:AR.C,rect:AR.RECT,cy:CY,layers:AR_LAY,spoke:arSpoke,opening:!!TGT,phase:k=>arLinkProg(now,k),labels:Object.fromEntries(Object.entries(M).map(([id,c])=>[id,c.label])),workspaces:plan.filter(q=>q.g&&q.k>.01).map(q=>({id:q.ws.slot,label:q.ws.type,shape:q.g.shape,k:q.k})),offset:OFX,X,makePath:arPath,material:AR_UI.material,stroke:w=>AR_UI.strokeWidth(X,w),dirty:()=>{DIRTY=ApertureUI.markDirty()}});
 try{drawArray2(now,M)}finally{if(typeof arqPlace==='function')arqPlace(now)}}
function drawArray2(now,M){AR_PAINT_REG=[];arBuild();if(!AR_CELLS)return;const any=arProg(now,0);if(any<=0.001||HIDE)return;
 for(const c of AR_CELLS){if(AR_HIDE.has(c.id))continue;const k=arProg(now,c.k);if(k<=0.001)continue;const card=M[c.id];if(!card)continue;AR_PAINT_REG.push(c.pts);X.save();/* ce 2026-12-15 (operator: no dark backing without content, opening or closing): material fades as k^2 so it is never darker than the content on it */X.globalAlpha=k*k*(typeof MATV!=='undefined'?MATV:1);
  const s=1;X.translate(AR.C.x*(1-s),AR.C.y*(1-s));X.scale(s,s);
  const bb=c.bb;ApertureUI.layer(X,'array:'+(globalThis.AxisPanels?.revision||0)+':'+c.id+':'+card.c+':'+ApertureUI.quality+':'+JSON.stringify(c.pts),[bb.x0-2,bb.y0-2,bb.x1-bb.x0+4,bb.y1-bb.y0+4],cx=>{ if(globalThis.AxisPanels)AxisPanels.paint(cx,{x:bb.x0,y:bb.y0,w:bb.x1-bb.x0,h:bb.y1-bb.y0},c.path);else{cx.fillStyle=T.glass;cx.fill(c.path);cx.strokeStyle=T.edge;cx.stroke(c.path)}
});X.globalAlpha=k;
  if(k>0.05){X.save();X.clip(c.path);let y=arHead(c,card,bb.y0+10);for(let dy=20;y==null&&dy<400;dy+=20)y=arHead(c,card,bb.y0+10+dy);try{if(y!=null)card.f(c,y+4)}catch(e){if(!window.__arErr){window.__arErr=1;console.error(c.id,e)}}X.restore();if(k>0.85)AHIT.unshift({path:c.path,card:true,tip:[card.label,card.sub||'']})}
  X.restore()}}
function arRegion(){if(HIDE)return[];return AR_PAINT_REG.map(p=>p.map(q=>q.map(Math.round))).concat(globalThis.ApertureAssemblyLinks?ApertureAssemblyLinks.regions():[])}

function arPick(bx,by){for(let i=AHIT.length-1;i>=0;i--){const h=AHIT[i];if(h.path){X.setTransform(1,0,0,1,0,0);if(X.isPointInPath(h.path,bx,by))return h}else if(bx>=h.x&&bx<=h.x+h.w&&by>=h.y&&by<=h.y+h.h)return h}return globalThis.ApertureAssemblyLinks?ApertureAssemblyLinks.pick(bx,by):null}
// largest axis-aligned rectangle inside a cell (for a workspace hosted in, or merged with, a corner cell)
function arCellRect(id,pad=10){if(!AR_CELLS)return null;const c=AR_CELLS.find(q=>q.id===id);if(!c)return null;let best=null;const bb=c.bb;
 for(let y0=bb.y0+pad;y0<bb.y1-80;y0+=12)for(let y1=bb.y1-pad;y1>y0+80;y1-=12){const s=arSpan(c.pts,y0,y1,pad);if(!s)continue;const a=(s[1]-s[0])*(y1-y0);if(!best||a>best.a)best={x:s[0],y:y0,w:s[1]-s[0],h:y1-y0,a}}return best&&{x:best.x,y:best.y,w:best.w,h:best.h,pts:c.pts}}
