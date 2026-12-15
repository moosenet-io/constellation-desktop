/* No chassis implementation here: PANELS-1 owns frame paint/mount. The existing
 * widget inlay and scoped activity reducer stay widget-owned and remain usable
 * before the host publishes the canonical shared-frame implementation. */
(function(root){
 'use strict';
 const legacy=root.ApertureWidgetFrame,theme=root.ApertureWidgetAxisTheme;
 if(!legacy||!theme)throw Error('Widget frame and Axis theme must load first');
 let shared=null;const mounts=new WeakMap(),mountedHosts=new Set(),published=new Map();
 const plan=p=>theme.plan(p);
 function present(scope,p,model){
  if(!shared?.presentScopedSignal||!scope)return;
  const marks=(p?.marks||[]).map(m=>m?`${m.color}/${m.shape}/${!!m.hollow}`:'').join('|');
  const old=published.get(scope),key=[p?.state,p?.color,p?.progress,marks].join('|'),jobs=model?.jobs||old?.jobs||null;
  if(old&&old.key===key&&old.jobs===jobs)return; // never publish changing per-frame fragment phases
  published.set(scope,{key,jobs});
  shared.presentScopedSignal(scope,{plan:p,model:model?{state:model.state,reason:model.reason,activity:model.activity,participants:model.participants}:null,alwaysVisible:true,quietMaySuppress:false,scopeKind:'widget',telemetryIsNotWork:true});
 }
 function material(host,scope){
  let rec=mounts.get(host);if(rec&&rec.api===shared)return rec;
  if(rec){rec.handle.dispose();mounts.delete(host);mountedHosts.delete(host);}
  if(!shared)return null;
  const handle=shared.mountFrame(host,{scope:scope||null,passive:!scope,signalOwnedByWidget:true,preserveContent:true,frameWidth:2});
  if(!handle||typeof handle.dispose!=='function')throw Error('Shared frame mount must be disposable');
  host.dataset.axisSharedFrame='true';rec={api:shared,handle};mounts.set(host,rec);mountedHosts.add(host);return rec;
 }
 function mount(host,options={}){
  const record=legacy.mount(host,options);material(host,options.scope);
  if(record.axisAdapted)return record;
  const update=record.update.bind(record),dispose=record.dispose.bind(record);
  record.update=(p,text)=>{const normalized=plan(p);update(normalized,text);present(options.scope,normalized);material(host,options.scope);};
  record.dispose=()=>{const rec=mounts.get(host);if(rec){rec.handle.dispose();mounts.delete(host);mountedHosts.delete(host);}if(published.delete(options.scope))shared?.presentScopedSignal?.(options.scope,null);delete host.dataset.axisSharedFrame;dispose();};
  record.axisAdapted=true;return record;
 }
 function paintCanvas(ctx,rect,p){
  const normalized=plan(p);
  if(!rect||![rect.x,rect.y,rect.width,rect.height].every(Number.isFinite)||rect.width<100||rect.height<26)throw Error('Invalid widget frame bounds');
  if(!shared)return legacy.paintCanvas(ctx,rect,normalized);
  present('widget:studio',normalized);
  shared.paintCanvas(ctx,rect,{scope:'widget:studio',signalOwnedByWidget:true,preserveContent:true,frameWidth:2});
  // Reuse only the established widget pocket; clip away the legacy outer frame.
  ctx.save();ctx.beginPath();ctx.rect(rect.x+rect.width-107,rect.y+4,100,26);ctx.clip();legacy.paintCanvas(ctx,rect,normalized);ctx.restore();
 }
 function decorateCluster(stage){
  legacy.decorateCluster(stage);
  if(!stage)return;
  for(const host of mountedHosts){if(!host.isConnected){mounts.get(host)?.handle.dispose();mounts.delete(host);mountedHosts.delete(host);}}
  for(const card of stage.querySelectorAll('.card'))material(card,card.dataset.apWidgetScope);
  const first=stage.querySelector('.card'),board=stage.querySelector('.board');
  if(first)mount(first,{scope:'widget:cluster'});if(board)mount(board,{scope:'widget:services'});
 }
 function install(api){
  if(!api||typeof api.mountFrame!=='function'||typeof api.paintCanvas!=='function')throw Error('Shared frame requires mountFrame(host,options) and paintCanvas(ctx,rect,options)');
  if(shared===api)return;shared=api;published.clear();
  for(const stage of root.document?.querySelectorAll('#stage')||[])decorateCluster(stage);
  root.ApertureUI?.markDirty?.();root.dispatchEvent?.(new Event('aperture:widget-material'));
 }
 root.ApertureWidgetAxisFrame=Object.freeze({install,get ready(){return shared!==null},get persistentSignalReady(){return typeof shared?.presentScopedSignal==='function'},contract:'PANELS-1 frame-only; disposable DOM mount; synchronous canvas paint; optional presentScopedSignal publishes to shared always-visible overlay'});
 root.ApertureWidgetFrame=Object.freeze({...legacy,tokens:Object.freeze({...legacy.tokens,...theme.tokens,styleVersion:theme.tokens.version}),svg:p=>legacy.svg(plan(p)),mount,decorateCluster,paintCanvas,
  connect(options){if(typeof options?.onFrame!=='function')throw Error('Widget frame callback required');return legacy.connect({...options,onFrame(p,m){const normalized=plan(p);present(options.scope,normalized,m);options.onFrame(normalized,m);}});}});
 if(root.AperturePanelFrame?.mountFrame&&root.AperturePanelFrame?.paintCanvas)install(root.AperturePanelFrame);
 root.addEventListener?.('aperture:panel-frame-ready',e=>{if(e.detail?.mountFrame&&e.detail?.paintCanvas)install(e.detail)});
})(globalThis);
