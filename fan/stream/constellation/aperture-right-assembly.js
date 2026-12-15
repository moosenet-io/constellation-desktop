/* Connected right assembly: pure phase/geometry helpers. Original Aperture construction. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;else root.ApertureRightAssembly=api;})(typeof globalThis!=='undefined'?globalThis:this,function(){
 'use strict';
 const clamp=x=>Math.max(0,Math.min(1,x)),ease=x=>1-Math.pow(1-clamp(x),3);
 const open={c0:[0,260],c1:[120,300],bar:[380,480],sp:[860,260],arm:[1120,260]};
 const close={arm:[0,220],sp:[220,260],bar:[480,280],c1:[760,240],c0:[1000,220]};
 class Motion{
  constructor(reduced=false){this.reduced=reduced;this.target=false;this.at=-1e9;this.from={c0:1,c1:0,bar:0,sp:0,arm:0};}
  sample(now){const out={},schedule=this.target?open:close,order=this.target?['c0','c1','bar','sp','arm']:['arm','sp','bar','c1','c0'];for(const key of Object.keys(this.from)){const[d,ms]=this.reduced?[order.indexOf(key)*80,80]:schedule[key],target=key==='c0'?1:this.target?1:0;out[key]=this.from[key]+(target-this.from[key])*ease((now-this.at-d)/ms);}return out;}
  retarget(target,now){target=!!target;if(target===this.target)return false;this.from=this.sample(now);this.target=target;this.at=now;return true;}
  moving(now){return now-this.at<(this.reduced?400:this.target?1380:1220);}
 }
 class Pane{
  constructor(reduced=false){this.reduced=reduced;this.value=0;this.from=0;this.target=false;this.at=-1e9;}
  sample(now){return this.from+((this.target?1:0)-this.from)*ease((now-this.at)/(this.reduced?80:this.target?320:280));}
  retarget(target,now){target=!!target;if(target===this.target)return false;this.from=this.sample(now);this.target=target;this.at=now;return true;}
  moving(now){return now-this.at<(this.reduced?80:this.target?320:280);}
 }
 function links(cells,k,scale,rootY,barStart,railY,reduced=false){
  const active=Math.max(k.c0,k.c1,k.bar,k.sp,k.arm);if(active<=.001)return[];
  // Structural spine reaches the join-facing port BEFORE every visible primary/card.
  const out=[[[8,rootY],[8,1440-8]]];
  for(const c of cells){const p=k[c.k===0?'c0':'c1'];if(p<=.001)continue;const a=(c.a0+c.a1)/2*Math.PI/180,sc=(reduced?1:.9+.1*p)*scale,r=(c.r0+c.r1)/2*sc;out.push([[8,1432],[Math.max(8,Math.cos(a)*r),1440+Math.sin(a)*r]]);}
  if(k.bar>.001){out.push([[8,1432],[barStart+16,1432],[barStart+16,Math.min(1432,railY+12)]]);}
  return out;
 }
 function seam(fly,node){const gy=(node[1]+node[3])/2,fy=Math.max(fly[1]+12,Math.min(fly[3]-12,gy)),right=fly[2],nx=node[0]+4;return[[nx,gy],[right-4,gy],[right-4,fy]];}
 return{Motion,Pane,links,seam,open,close,ease};
});
