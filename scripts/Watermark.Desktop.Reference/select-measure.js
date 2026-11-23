window.addEventListener('load', async () => {
  await document.fonts.ready; await new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)));
  const query=new URLSearchParams(location.search),root=document.querySelector('.wm-select');
  if(query.has('focus'))root.querySelector('.wm-select__trigger').focus();
  if(query.has('scroll')){const list=root.querySelector('.wm-select__options');if(list)list.scrollTop=list.scrollHeight;}
  const selectors=['.wm-select','.wm-select__label','.wm-select__trigger','.wm-select__trigger > span','.wm-select__trigger .wm-icon','.wm-select__options','.wm-select__options button','.wm-select__options button > span','.wm-select__options .is-selected','.wm-select__options .wm-icon'];
  const measure=e=>{const r=e.getBoundingClientRect(),s=getComputedStyle(e);return{text:e.textContent.trim(),rect:{x:r.x,y:r.y,width:r.width,height:r.height},boxSizing:s.boxSizing,fontFamily:s.fontFamily,fontSize:s.fontSize,fontWeight:s.fontWeight,lineHeight:s.lineHeight,padding:s.padding,gap:s.gap,color:s.color,background:s.backgroundColor,border:s.border,borderRadius:s.borderRadius,boxShadow:s.boxShadow,outline:s.outline,outlineOffset:s.outlineOffset,focusVisible:e.matches(':focus-visible'),scrollHeight:e.scrollHeight,clientHeight:e.clientHeight,scrollWidth:e.scrollWidth,clientWidth:e.clientWidth};};
  await fetch('/measure?id='+encodeURIComponent('select-'+query.get('case')),{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({name:query.get('case'),viewport:{width:innerWidth,height:innerHeight,devicePixelRatio},elements:Object.fromEntries(selectors.map(s=>[s,[...document.querySelectorAll(s)].map(measure)]))})});
  if(parent!==window)parent.postMessage({type:'wm-reference-measured'},location.origin);
});
