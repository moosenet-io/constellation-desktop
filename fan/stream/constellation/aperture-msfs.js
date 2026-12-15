/* Rendering invalidation only; no network requests or control commands. */
(function(){'use strict';
window.apertureRenderQueue=function(paint){let pending=0,dirty=false,args=[],last=0;
 function frame(t){pending=0;if(document.hidden)return;if(!dirty)return;const interval=1000/ApertureUI.tiers[ApertureUI.quality].fps;if(t-last<interval-.5){pending=ApertureUI.requestFrame(frame);return}dirty=false;last=t;const start=performance.now();paint(...args);ApertureUI.sample(performance.now()-start,null,true);if(dirty&&!pending)pending=ApertureUI.requestFrame(frame)}
 function invalidate(...next){args=next;dirty=true;if(!document.hidden&&!pending)pending=ApertureUI.requestFrame(frame)}
 document.addEventListener('visibilitychange',()=>{if(!document.hidden&&dirty&&!pending)pending=ApertureUI.requestFrame(frame)});
 window.addEventListener('aperture:quality-changed',()=>invalidate(...args));return invalidate;};
 document.addEventListener('pointerover',e=>{const t=e.target.closest?.('.h b,.h i,.s .l,.st span,.calm,.chip,.pill,.md,.tab');if(t&&(!t.hasAttribute('title')||t.dataset.apAutoTitle===t.title)){const label=t.getAttribute('aria-label')||t.textContent.trim();t.title=label;t.dataset.apAutoTitle=label;}},{passive:true});
})();