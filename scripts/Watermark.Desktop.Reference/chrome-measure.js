window.addEventListener('load', async () => {
  await document.fonts.ready;
  await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
  const selectors=['.mac-feature-rail','.feature-button','.feature-button .m-btn__content','.feature-button svg','.feature-button .m-btn__content > span','.mac-media-strip','.media-strip-header','.media-strip-header strong','.media-strip-header > span','.media-scroll','.media-empty','.media-tile','.media-thumb','.media-check','.media-check input','.stack-badge','.media-thumb-placeholder svg'];
  const measure=element=>{const r=element.getBoundingClientRect(),s=getComputedStyle(element);return{text:element.textContent.trim(),rect:{x:r.x,y:r.y,width:r.width,height:r.height},clientWidth:element.clientWidth,scrollHeight:element.scrollHeight,font:s.fontFamily,fontSize:s.fontSize,lineHeight:s.lineHeight,fontWeight:s.fontWeight,padding:s.padding,border:s.border,radius:s.borderRadius,color:s.color,background:s.background,shadow:s.boxShadow};};
  const data={viewport:{width:innerWidth,height:innerHeight,devicePixelRatio},elements:Object.fromEntries(selectors.map(selector=>[selector,[...document.querySelectorAll(selector)].map(measure)]))};
  await fetch('/measure?id='+encodeURIComponent(new URLSearchParams(location.search).get('id')||'chrome'),{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)});
  if(parent!==window)parent.postMessage({type:'wm-reference-measured'},location.origin);
});
