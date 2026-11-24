window.watermarkToolbarReference={async capture(){
 await document.fonts.ready;await new Promise(r=>setTimeout(r,250));
 const measure=e=>{const r=e.getBoundingClientRect(),s=getComputedStyle(e);return {text:e.textContent.trim(),rect:{x:r.x,y:r.y,width:r.width,height:r.height},fontFamily:s.fontFamily,fontSize:s.fontSize,letterSpacing:s.letterSpacing,fontWeight:s.fontWeight,lineHeight:s.lineHeight,color:s.color,background:s.backgroundColor,padding:s.padding,gap:s.gap,opacity:s.opacity,borderRadius:s.borderRadius,border:s.border,boxShadow:s.boxShadow,display:s.display,disabled:e.disabled===true||e.getAttribute('aria-disabled')==='true'||e.classList.contains('m-btn--disabled')};};
 const root=document.querySelector('.designer-toolbar');if(!root)throw new Error('Missing original toolbar');
 const selectors=['.toolbar-leading','.template-identity','.template-name','.unsaved-dot','.toolbar-trailing','.toolbar-divider','.zoom-control','.zoom-readout','.save-spinner'];
 const elements=Object.fromEntries(selectors.map(s=>[s,[...root.querySelectorAll(s)].map(measure)]));
 const buttons=[...root.querySelectorAll('button')].map(e=>({label:e.getAttribute('aria-label'),classes:e.className,html:e.innerHTML,...measure(e),content:e.querySelector('.m-btn__content')?measure(e.querySelector('.m-btn__content')):null,icons:[...e.querySelectorAll('svg')].map(i=>({...measure(i),path:i.querySelector('path')?.getAttribute('d')})),spans:[...e.querySelectorAll('.m-btn__content>span')].map(measure)}));
 const result={viewport:{width:innerWidth,height:innerHeight,dpr:devicePixelRatio},toolbar:measure(root),elements,buttons};
 const name=new URLSearchParams(location.search).get('case');const response=await fetch('/toolbar-measure/'+name,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(result)});if(!response.ok)throw new Error('Capture failed: '+response.status);window.parent.postMessage({type:'wm-toolbar-measured'},location.origin);
}};
