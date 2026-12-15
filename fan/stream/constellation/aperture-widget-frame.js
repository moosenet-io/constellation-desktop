/* Isolated procedural widget chassis. No transport, polling, effect RPC or private data. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;else root.ApertureWidgetFrame=api;})(globalThis,function(){
 'use strict';
 const tokens=Object.freeze({styleVersion:'aperture-gh-locked-2026-12-12',metalWidth:2,glass:'#19112f',lumina:'#B77CFF',claude:'#E58D57',chatgpt:'#BFC5CF'});
 const mounted=new WeakMap();let serial=0;
 function bounds(r){if(!r||![r.x,r.y,r.width,r.height].every(Number.isFinite)||r.width<100||r.height<26)throw Error('Invalid widget frame bounds');return r;}
 // One connected lens-neck-channel pocket in a 100x26 header cutout. It never covers body data.
 const pocket='M 16 3 C 7 3 3 7 3 14 C 3 21 9 24 16 24 L 91 24 Q 97 24 97 18 L 97 8 Q 97 3 92 3 L 80 3 Q 75 3 75 8 L 75 15 Q 75 18 70 18 L 39 18 Q 32 18 31 13 C 30 7 24 3 16 3 Z';
 const lens='M 16 5 C 9 5 5 8 5 14 C 5 20 10 22 16 22 C 23 22 29 20 29 14 C 29 8 23 5 16 5 Z';
 function geometry(){return {masterSize:512,silhouette:[[0,0],[1,0],[1,1],[0,1]],lens:[[.05,.2],[.29,.2],[.29,.85],[.05,.85]],lensGlyph:{center:[.17,.54],radius:.055},neck:{points:[[.27,.54],[.35,.75],[.45,.75]],width:.035},channel:{points:[[.38,.8],[.89,.8],[.89,.3]],width:.10},dots:[{center:[.81,.3],radius:.025},{center:[.88,.3],radius:.025},{center:[.95,.3],radius:.025}],occlusions:[]};}
 function defaultPlan(){return {state:'unlit',color:'#55515f',glyph:'none',marks:[],fragments:[],progress:null,channel:false,neck:null,animate:false};}
 function svg(plan=defaultPlan()){
  // The host supplies ye's reviewed presentation plan; this layer never derives activity from telemetry.
  const allowed=new Set(['idle','working','verifying','waiting','queued','paused','failed','completed','cancelled','unknown','stale','disabled','unlit']);
  const state=allowed.has(plan.state)?plan.state:'unknown',lit=!['unlit','idle','unknown','stale','disabled'].includes(state),color=/^#[a-f0-9]{6}$/i.test(plan.color||'')?plan.color:'#BFC5CF';
  const marks=Array.isArray(plan.marks)?plan.marks.slice(0,3):[],progress=Number.isFinite(plan.progress)&&plan.progress>=0&&plan.progress<=1?plan.progress:null;
  let out='<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 26" aria-hidden="true"><defs><linearGradient id="metal" x2="1" y2="1"><stop stop-color="#d8d7df"/><stop offset=".5" stop-color="#55515f"/><stop offset="1" stop-color="#aaa7b3"/></linearGradient><clipPath id="glass"><path d="'+pocket+'"/></clipPath></defs><path d="'+pocket+'" fill="#0e0b17" stroke="url(#metal)" stroke-width="1.2"/><path d="'+lens+'" fill="#15111e" stroke="#30283f" stroke-width=".7"/><path d="M31 14 Q32 20 40 20 H90 Q94 20 94 16 V7" fill="none" stroke="#24202f" stroke-width="3"/>';
  if(lit){const glyph=state==='failed'?'M12 10L22 18M22 10L12 18':state==='paused'?'M14 10V18M20 10V18':state==='completed'?'M11 14L16 18L23 10':state==='waiting'||state==='queued'?'M17 9V14L21 16':'M17 8L20 12L24 14L20 16L17 20L14 16L10 14L14 12Z';out+='<path d="'+glyph+'" fill="none" stroke="'+color+'" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round"/>';}
  if(lit&&progress!==null&&progress>0)out+='<path d="M39 20H90Q94 20 94 16V7" pathLength="1" stroke="'+color+'" stroke-width="2" fill="none" stroke-dasharray="'+progress+' 1" clip-path="url(#glass)"/>';
  if(lit&&plan.channel){for(const f of (plan.fragments||[]).slice(0,3)){if([f.start,f.end,f.opacity].every(Number.isFinite)&&f.start>=0&&f.end<=1&&f.end>f.start&&f.opacity>0)out+='<path d="M39 20H94V7" pathLength="1" stroke="'+color+'" stroke-width="1.8" fill="none" stroke-dasharray="'+(f.end-f.start)+' 1" stroke-dashoffset="'+(-f.start)+'" opacity="'+Math.min(1,f.opacity)+'" clip-path="url(#glass)"/>';}
   for(let i=0;i<Math.min(3,Math.max(0,plan.staticTicks||0));i++)out+='<path d="M39 20H94V7" pathLength="1" stroke="'+color+'" stroke-width="1.5" fill="none" stroke-dasharray=".025 1" stroke-dashoffset="'+(-.025-i*.06)+'" clip-path="url(#glass)"/>';}
  if(lit&&plan.neck)out+='<path d="M28 14Q32 20 39 20" fill="none" stroke="'+color+'" stroke-width="1" opacity=".6"/>';
  for(let i=0;i<3;i++){const m=lit?marks[i]:null,c=/^#[a-f0-9]{6}$/i.test(m?.color||'')?m.color:'#302b39',shape=m?.shape;const x=80+i*7;out+=shape==='diamond'?'<path d="M'+x+' 4l2 2l-2 2l-2-2Z" fill="'+c+'"/>':shape==='pause'?'<path d="M'+(x-1)+' 4v4m2-4v4" stroke="'+c+'" fill="none"/>':shape==='cross'?'<path d="M'+(x-2)+' 4l4 4m0-4l-4 4" stroke="'+c+'" fill="none"/>':'<circle cx="'+x+'" cy="6" r="1.8" fill="'+(m&&!m.hollow?c:'#15111d')+'" stroke="'+(m?c:'#48404f')+'" stroke-width=".6"/>';}
  const prefix='ap-widget-'+(++serial)+'-';return (out+'</svg>').replaceAll('id="metal"','id="'+prefix+'metal"').replaceAll('id="glass"','id="'+prefix+'glass"').replaceAll('url(#metal)','url(#'+prefix+'metal)').replaceAll('url(#glass)','url(#'+prefix+'glass)');
 }
 function mount(host,{scope,onDetail}={}){
  if(!host||!scope||typeof scope!=='string')throw Error('Explicit widget scope required');
  let record=mounted.get(host);if(record&&record.scope!==scope)throw Error('Widget scope changed without disposal');
  if(record&&record.signal.isConnected)return record;
  if(record)record.dispose();host.classList.add('ap-material','ap-widget-frame');host.dataset.apWidgetScope=scope;
  const doc=host.ownerDocument,signal=doc.createElement('div'),summary=doc.createElement('span');signal.className='ap-frame-signal';signal.innerHTML=svg();summary.className='ap-frame-summary';summary.textContent='Assistant activity unavailable';host.append(signal,summary);
  record={scope,signal,update(plan,text){signal.innerHTML=svg(plan);summary.textContent=typeof text==='string'?text.slice(0,512):'Assistant activity unavailable';host.dataset.apSignalState=plan?.state||'unlit';},dispose(){signal.remove();summary.remove();host.classList.remove('ap-widget-frame');delete host.dataset.apWidgetScope;delete host.dataset.apSignalState;mounted.delete(host);}};
  // Detail is a host action, never an inlay control that could obscure existing widget controls.
  record.openDetail=()=>{if(typeof onDetail==='function')onDetail(scope);};mounted.set(host,record);return record;
 }
 function decorateCluster(stage){if(!stage)return;stage.querySelectorAll('.card').forEach(c=>c.classList.add('ap-material'));const first=stage.querySelector('.card'),board=stage.querySelector('.board');if(first)mount(first,{scope:'widget:cluster'});if(board)mount(board,{scope:'widget:services'});}
 let podLit=false;
 function paintCanvas(ctx,rect,plan=defaultPlan()){
  bounds(rect);ctx.save();const{x,y,width:w,height:h}=rect;
  /* ce 2026-12-15 polish: same glass edge as the DOM widgets (1px hairline, soft top highlight, 16px radius); no metal ring. The agent pocket is drawn only while an agent is live (quiet until agents work). */
  ctx.beginPath();ctx.roundRect(x+.5,y+.5,w-1,h-1,16);ctx.strokeStyle='rgba(155,130,159,.34)';ctx.lineWidth=1;ctx.stroke();const hl=ctx.createLinearGradient(x,y,x,y+h);hl.addColorStop(0,'rgba(232,220,240,.22)');hl.addColorStop(.3,'rgba(232,220,240,0)');ctx.beginPath();ctx.roundRect(x+1.5,y+1.5,w-3,h-3,15);ctx.strokeStyle=hl;ctx.stroke();
  const live=!!(plan&&['working','verifying','waiting','queued','paused','failed'].includes(plan.state));podLit=live;if(!live){ctx.restore();return}
  const left=x+w-107,top=y+4;ctx.translate(left,top);ctx.fillStyle='#100d19';ctx.strokeStyle='#8c8596';ctx.lineWidth=1;const p=new Path2D(pocket);ctx.fill(p);ctx.stroke(p);ctx.fillStyle='#181320';ctx.fill(new Path2D(lens));ctx.strokeStyle='#292332';ctx.lineWidth=3;ctx.beginPath();ctx.moveTo(31,14);ctx.quadraticCurveTo(32,20,40,20);ctx.lineTo(90,20);ctx.quadraticCurveTo(94,20,94,16);ctx.lineTo(94,7);ctx.stroke();for(let i=0;i<3;i++){ctx.beginPath();ctx.arc(80+i*7,6,1.8,0,Math.PI*2);ctx.fillStyle='#15111d';ctx.fill();ctx.strokeStyle='#48404f';ctx.lineWidth=.6;ctx.stroke();}ctx.restore();
  paintSignalCanvas(ctx,{x:left,y:top},plan);
 }
 function paintSignalCanvas(ctx,pos,plan){
  if(!plan||!['working','verifying','waiting','queued','paused','failed','completed','cancelled'].includes(plan.state))return;
  const color=/^#[a-f0-9]{6}$/i.test(plan.color||'')?plan.color:'#BFC5CF';ctx.save();ctx.translate(pos.x,pos.y);ctx.clip(new Path2D(pocket));ctx.strokeStyle=color;ctx.fillStyle=color;ctx.lineWidth=1.5;ctx.lineCap='round';ctx.beginPath();
  const d=plan.state==='failed'?'M12 10L22 18M22 10L12 18':plan.state==='paused'?'M14 10V18M20 10V18':plan.state==='completed'?'M11 14L16 18L23 10':'M17 8L20 12L24 14L20 16L17 20L14 16L10 14L14 12Z';ctx.stroke(new Path2D(d));
  const point=f=>f*68<=55?[39+f*68,20]:[94,20-(f*68-55)];
  const segment=(a,b,alpha=1)=>{if(![a,b,alpha].every(Number.isFinite)||a<0||b>1||b<=a)return;ctx.globalAlpha=Math.max(0,Math.min(1,alpha));ctx.beginPath();ctx.moveTo(...point(a));if(a*68<55&&b*68>55)ctx.lineTo(94,20);ctx.lineTo(...point(b));ctx.stroke();ctx.globalAlpha=1;};
  if(plan.channel){if(Number.isFinite(plan.progress)&&plan.progress>0&&plan.progress<=1)segment(0,plan.progress,.6);for(const f of (plan.fragments||[]).slice(0,3))segment(f.start,f.end,f.opacity);for(let i=0;i<Math.min(3,Math.max(0,plan.staticTicks||0));i++)segment(.025+i*.06,.05+i*.06,.65);}
  if(plan.neck){ctx.globalAlpha=.6;ctx.stroke(new Path2D('M28 14Q32 20 39 20'));ctx.globalAlpha=1;}
  for(let i=0;i<3;i++){const m=plan.marks?.[i];if(!m)continue;const x=80+i*7;ctx.strokeStyle=/^#[a-f0-9]{6}$/i.test(m.color||'')?m.color:'#BFC5CF';ctx.fillStyle=ctx.strokeStyle;ctx.lineWidth=.8;ctx.beginPath();if(m.shape==='diamond'){ctx.moveTo(x,4);ctx.lineTo(x+2,6);ctx.lineTo(x,8);ctx.lineTo(x-2,6);ctx.closePath();ctx.fill();}else if(m.shape==='pause'){ctx.moveTo(x-1,4);ctx.lineTo(x-1,8);ctx.moveTo(x+1,4);ctx.lineTo(x+1,8);ctx.stroke();}else if(m.shape==='cross'){ctx.moveTo(x-2,4);ctx.lineTo(x+2,8);ctx.moveTo(x+2,4);ctx.lineTo(x-2,8);ctx.stroke();}else{ctx.arc(x,6,1.8,0,Math.PI*2);m.hollow?ctx.stroke():ctx.fill();}}
  ctx.restore();
 }
 function connect({scope,store,clock,planOverlay,onFrame,physicalPixels=512,reducedMotion=true,quiet=true}){
  if(typeof scope!=='string'||!scope.startsWith('widget:')||!store?.scopes?.has(scope)||[...store.scopes].some(s=>s.startsWith('app:')||s.startsWith('widget:')&&s!==scope)||!clock||typeof planOverlay!=='function'||typeof onFrame!=='function')throw Error('Explicit single-widget scoped store, shared clock, planner and callback required');let visible=true,closed=false;
  const client=clock.register(time=>{if(closed)return {animate:false,deadline:Infinity};const now=store.now(),model=store.model(now),plan=planOverlay(model,geometry(),{physicalPixels,visible,reducedMotion,quiet,timeMs:time});onFrame(plan,model);return {animate:plan.animate,deadline:visible?store.deadline(now):Infinity};});const off=store.subscribe(()=>client.invalidate());return {invalidate:()=>client.invalidate(),setVisible(v){visible=!!v;client.invalidate();},setMotion({reduce=true,quietMode=true}={}){reducedMotion=!!reduce;quiet=!!quietMode;client.invalidate();},dispose(){if(closed)return;closed=true;off();client.dispose();}};
 }
 return Object.freeze({tokens,geometry,defaultPlan,svg,mount,decorateCluster,paintCanvas,connect,podLit:()=>podLit});
});
