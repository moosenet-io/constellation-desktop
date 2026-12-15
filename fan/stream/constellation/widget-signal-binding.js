/* Host-owned injection only. runtime is ye's ScopedActivity + planOverlay + transportAdapter. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;else root.ApertureWidgetSignalBinding=api;})(globalThis,function(){
 return function attach({frame,runtime,widgetId,appId,clock,verifiedSource,onFrame,now,physicalPixels=512,reducedMotion=true,quiet=true}){
  if(!frame||!runtime||!widgetId||!appId||!verifiedSource)throw Error('Explicit frame/runtime/widget/app/verified source required');
  const store=new runtime.ScopedActivity({appId,scopes:[{kind:'widget',id:widgetId}],...(now?{now}:{})});
  const connection=runtime.transportAdapter(store,verifiedSource);
  let controller;try{controller=frame.connect({scope:'widget:'+widgetId,store,clock,planOverlay:runtime.planOverlay,onFrame,physicalPixels,reducedMotion,quiet});}catch(error){connection.dispose();throw error;}
  let closed=false;return {store,setVisible:value=>controller.setVisible(value),setMotion:value=>controller.setMotion(value),dispose(){if(closed)return;closed=true;connection.dispose();controller.dispose();}};
 };
});
