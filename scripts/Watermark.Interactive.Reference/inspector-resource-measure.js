window.watermarkInspectorReference={async capture(){
 await document.fonts.ready; await new Promise(r=>setTimeout(r,250));
 const measure=e=>{const r=e.getBoundingClientRect(),s=getComputedStyle(e);return {tag:e.tagName,text:e.textContent.trim(),value:e.value,disabled:e.disabled,classes:e.className,rect:{x:r.x,y:r.y,width:r.width,height:r.height},fontFamily:s.fontFamily,fontSize:s.fontSize,fontWeight:s.fontWeight,lineHeight:s.lineHeight,letterSpacing:s.letterSpacing,color:s.color,background:s.backgroundColor,border:s.border,borderRadius:s.borderRadius,padding:s.padding,opacity:s.opacity,minWidth:s.minWidth,gap:s.gap,display:s.display,scrollWidth:e.scrollWidth,clientWidth:e.clientWidth};};
 const selectors=['.mac-selection-inspector','.inspector-group','.resource-field','.resource-field>div','.resource-field span','.resource-field small','.resource-field button','.resource-field button .m-btn__content','.mac-color-input','.color-label','.color-control-row','.color-preview','.color-text-input','.color-expand-button'];
 const name=new URLSearchParams(location.search).get('case')||'single';
 const result={name,provenance:'Live Edge computed styles of unmodified MacSelectionInspector and MacColorInput, with original host/Masa/scoped CSS; no native values or user resources.',viewport:{width:innerWidth,height:innerHeight,dpr:devicePixelRatio},markup:[...document.querySelectorAll('.resource-field')].map(e=>e.outerHTML),elements:Object.fromEntries(selectors.map(s=>[s,[...document.querySelectorAll(s)].filter(e=>e.getClientRects().length).map(measure)]))};
 await fetch('/inspector-measure/'+name,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(result)});
 parent.postMessage({type:'wm-inspector-measured'},location.origin);
}};
