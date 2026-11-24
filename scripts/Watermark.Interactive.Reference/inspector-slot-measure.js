window.watermarkSlotReference={async capture(){
 await document.fonts.ready;await new Promise(r=>setTimeout(r,250));
 const measure=e=>{const r=e.getBoundingClientRect(),s=getComputedStyle(e);return {text:e.textContent.trim(),nativeDisabled:e.disabled,disabled:e.disabled||e.classList.contains('m-btn--disabled'),rect:{x:r.x,y:r.y,width:r.width,height:r.height},fontSize:s.fontSize,fontWeight:s.fontWeight,lineHeight:s.lineHeight,color:s.color,background:s.backgroundColor,borderRadius:s.borderRadius,padding:s.padding,opacity:s.opacity,minWidth:s.minWidth,gap:s.gap};};
 const row=[...document.querySelectorAll('.resource-field')].find(e=>e.querySelector('span')?.textContent==='自动填充顺序');if(!row)throw new Error('Missing original slot order row');
 const name=new URLSearchParams(location.search).get('case')||'single';
 const result={name,provenance:'Live Edge computed styles of unmodified MacSelectionInspector/Masa/WmIcon with original host/scoped CSS; no native measurements.',viewport:{width:innerWidth,height:innerHeight,dpr:devicePixelRatio},row:measure(row),caption:measure(row.querySelector('span')),detail:measure(row.querySelector('small')),buttons:[...row.querySelectorAll('button')].map(measure),icons:[...row.querySelectorAll('svg')].map(measure),markup:row.outerHTML,headings:[...document.querySelectorAll('.inspector-group h3')].map(e=>e.textContent.trim())};
 await fetch('/slot-measure/'+name,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(result)});parent.postMessage({type:'wm-slot-measured'},location.origin);
}};
