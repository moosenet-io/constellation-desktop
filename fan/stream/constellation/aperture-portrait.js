/* Full hover names follow actual DOM text; authored purpose titles win. */
(()=>{'use strict';document.addEventListener('pointerover',e=>{
 const el=e.target.closest?.('[data-full-text],button,.chip,.btn,.kv b,.nm,h3>span,h3>small,h4>span');
 if(!el||el.hasAttribute('title')&&el.dataset.apPortraitTitle!==el.title)return;
 const text=el.getAttribute('data-full-text')||el.textContent.trim();
 if(text){el.title=text;el.dataset.apPortraitTitle=text;}
},{passive:true});})();
/* Flatten inline material/meter gradients only in low CSS; keep their actual
   first colour, including alert roles. No layout measurement or data change. */
(()=>{'use strict';const known=new WeakMap();
 function colour(image){return image.match(/#[0-9a-f]{3,8}\b|rgba?\([^)]*\)|hsla?\([^)]*\)|var\(--[^)]+\)/i)?.[0]||null;}
 function update(el){if(!el?.style||!el.matches('.bar>i,.card,.glass,#arm,#port,#conn'))return;const image=el.style.backgroundImage;
  if(known.get(el)===image)return;known.set(el,image);
  const flat=image.includes('gradient(')?colour(image):null;
  if(flat){el.style.setProperty('--ap-low-flat',flat);el.classList.add('ap-inline-gradient');}
  else if(el.classList.contains('ap-inline-gradient')){el.classList.remove('ap-inline-gradient');el.style.removeProperty('--ap-low-flat');}
 }
 function scan(node){if(node.nodeType!==1)return;update(node);node.querySelectorAll('[style]').forEach(update);}
 function start(){scan(document.body);new MutationObserver(records=>{for(const r of records){if(r.type==='attributes')update(r.target);else r.addedNodes.forEach(scan);}}).observe(document.body,{subtree:true,childList:true,attributes:true,attributeFilter:['style']});}
 if(document.body)start();else document.addEventListener('DOMContentLoaded',start,{once:true});
})();
