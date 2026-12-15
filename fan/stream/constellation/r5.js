// r5 frame renderer (Codex art director r5, operator selections 2026-12-10).
// Each Studio/Media page is drawn from its approved 712x627 frame (r5frames.js = primitives extracted from the r5 SVGs),
// with every data-bearing text bound to the live feed. Unbound values never show the frozen design snapshot:
// a binding returns a string, {t,f,tip}, or null (= draw the calm unbound text the design specified, dimmed), or false (= hide).
'use strict';
const R5FONT=(w,s)=>`${w||400} ${s}px "Segoe UI Variable","Segoe UI",sans-serif`;
const R5P={};function r5Path(d){return R5P[d]||(R5P[d]=new Path2D(d))}
function r5In(p,sk){if(!sk)return false;let x=p.x,y=p.y;if(p.k==='p'){const m=/M\s*([\d.]+)[ ,]+([\d.]+)/.exec(p.d);if(m){x=+m[1];y=+m[2]}}if(x==null||y==null)return false;return sk.some(r=>x>=r[0]&&x<=r[0]+r[2]&&y>=r[1]&&y<=r[1]+r[3])}
function r5Draw(name,B,skip){const L=R5FR[name];if(!L)return;B=B||{};
 for(const p of L){if(r5In(p,skip))continue;let b=B[p.id];if(typeof b==='function')b=b();if(b===false)continue;
  let fill=p.f,stroke=p.st,t=p.t,tip=null,dim=false;
  if(b!==undefined){if(b===null){dim=true;if(p.k==='t')t='—'}else if(typeof b==='object'){if('t' in b){if(b.t===null)dim=true;else t=b.t}if(b.f)fill=b.f;if(b.st)stroke=b.st;if(b.tip)tip=b.tip;if(b.hide)continue;if(b.alpha!=null)X.globalAlpha=b.alpha}else t=String(b)}
  if(globalThis.ApertureWidgetAxisTheme){fill=ApertureWidgetAxisTheme.color(fill,p.k==='t'?'text':'fill');stroke=ApertureWidgetAxisTheme.color(stroke,'stroke');}
  if(p.k==='r'){X.beginPath();X.roundRect(p.x,p.y,p.w,p.h,p.r||0);if(fill){if(globalThis.AxisPanels&&AxisPanels.surfacePrimitive(p))AxisPanels.paint(X,{x:p.x,y:p.y,w:p.w,h:p.h});else{X.fillStyle=fill;X.fill()}}if(stroke){X.strokeStyle=stroke;X.lineWidth=p.sw||1;if(p.da)X.setLineDash(p.da);X.stroke();X.setLineDash([])}if(tip)arHit(p.x,p.y,p.w,p.h,null,tip)}
  else if(p.k==='c'){X.beginPath();X.arc(p.x,p.y,p.r,0,7);if(fill){X.fillStyle=fill;X.fill()}if(stroke){X.strokeStyle=stroke;X.lineWidth=p.sw||1;X.stroke()}if(tip)arHit(p.x-p.r-3,p.y-p.r-3,p.r*2+6,p.r*2+6,null,tip)}
  else if(p.k==='p'){const P=r5Path(p.d);if(fill){X.fillStyle=fill;X.fill(P)}if(stroke){X.strokeStyle=stroke;X.lineWidth=p.sw||1;X.lineCap='round';X.lineJoin='round';if(p.da)X.setLineDash(p.da);X.stroke(P);X.setLineDash([])}}
  else if(p.k==='t'){X.font=R5FONT(p.b,p.s);X.fillStyle=dim?T.dim:(fill||T.ink);X.textAlign=p.a==='middle'?'center':p.a==='end'?'right':'left';X.textBaseline='alphabetic';
   try{X.letterSpacing=(p.ls||0)+'px'}catch(e){}
   let s=String(t),mx=(b&&b.max)||null;if(mx&&X.measureText(s).width>mx){while(s.length>1&&X.measureText(s+'…').width>mx)s=s.slice(0,-1);s+='…'}
   X.fillText(s,p.x,p.y);const w=X.measureText(s).width;try{X.letterSpacing='0px'}catch(e){}
   if(tip){const x0=X.textAlign==='center'?p.x-w/2:X.textAlign==='right'?p.x-w:p.x;arHit(x0-2,p.y-p.s-1,w+4,p.s+5,null,tip)}}
  X.globalAlpha=1}}
// shared formatting
const r5n=(v,d=0)=>v==null||!isFinite(v)?null:Number(v).toLocaleString('en-US',{maximumFractionDigits:d,minimumFractionDigits:d});
const r5usd=v=>v==null?null:'$'+(Math.abs(v)<10&&v%1?Number(v).toFixed(2):Math.round(v).toLocaleString('en-US'));
const r5gb=v=>v==null?null:Number(v).toFixed(1)+' GB';
// stat tile helper: value text id + optional colour by state
const r5v=(v,f,tip)=>v==null?null:{t:String(v),f,tip};
// panel calm line inside a rect region (used when a whole module is unbound)
function r5Calm(x,y,s,c){txt(s,x,y,c||T.dim,R5FONT(400,9))}
function rule(x,y,w){X.strokeStyle=T.edge;X.lineWidth=.6;X.beginPath();X.moveTo(x,y);X.lineTo(x+w,y);X.stroke()}
