window.addEventListener('load', async () => {
  await document.fonts.ready;
  await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
  const selectors=['.mac-preview-workspace','.preview-pane','.preview-empty','.preview-empty svg','.preview-empty span','.preview-toolbar','.mode-pill','.compare-hold','.preview-action','.preview-stage','.wm-preview-image','.preview-loading','.preview-loading span','.m-progress-circular','.original-badge'];
  const measure=element=>{const r=element.getBoundingClientRect(),s=getComputedStyle(element);return{text:element.textContent.trim(),rect:{x:r.x,y:r.y,width:r.width,height:r.height},font:s.fontFamily,fontSize:s.fontSize,lineHeight:s.lineHeight,fontWeight:s.fontWeight,padding:s.padding,border:s.border,radius:s.borderRadius,color:s.color,background:s.background};};
  const data={viewport:{width:innerWidth,height:innerHeight,devicePixelRatio},elements:Object.fromEntries(selectors.map(selector=>[selector,[...document.querySelectorAll(selector)].map(measure)]))};
  const query=new URLSearchParams(location.search);
  await fetch('/measure?id='+encodeURIComponent(query.get('id')||'preview'),{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)});
  if(parent!==window)parent.postMessage({type:'wm-reference-measured'},location.origin);
});
