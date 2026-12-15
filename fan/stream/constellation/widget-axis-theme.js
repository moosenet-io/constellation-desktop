/* Widget content palette adapter; shared frame geometry belongs to PANELS-1. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;else root.ApertureWidgetAxisTheme=api;})(globalThis,function(){
 'use strict';
 const tokens=Object.freeze({version:'axis-satin-v1.1',glass:'rgba(16,13,32,.94)',well:'#1B1422',edge:'#78637E',ink:'#F5F3FF',secondary:'#CDC5DE',muted:'#B4A8C1',healthOk:'#A5D46A',system:'#3FBF9A',lumina:'#B77CFF',claude:'#FD965D',chatgpt:'#CDD3E5',frameWidth:2,radius:5});
 const palette=Object.freeze({'#161330':tokens.glass,'#1d1832':tokens.well,'#302a49':tokens.edge,'#0b0a1a':'#100D20','#9b96b8':tokens.secondary,'#6d6890':tokens.muted,'#37e08a':tokens.healthOk,'#f5f3ff':tokens.ink,'#934bff':'#B49DEF','#e58d57':tokens.claude,'#bfc5cf':tokens.chatgpt});
 function color(value,role='stroke'){if(typeof value!=='string')return value;if(value.toLowerCase()==='#302a49')return role==='fill'?'#0C0B16':role==='text'?tokens.muted:tokens.edge;return palette[value.toLowerCase()]||value;}
 function plan(input){if(!input||typeof input!=='object')return input;return {...input,color:color(input.color),marks:Array.isArray(input.marks)?input.marks.map(m=>m?{...m,color:color(m.color)}:m):input.marks};}
 function skin(ctx,rect,plan){const shared=globalThis.AperturePanelFrame;if(shared&&typeof shared.paintCanvas==='function')return shared.paintCanvas(ctx,rect,{plan:plan,scope:'widget:studio',contentOnly:true});return false;}
 return Object.freeze({tokens,color,plan,skin});
});
