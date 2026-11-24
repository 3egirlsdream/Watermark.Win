window.watermarkTextContentReference = { async capture() {
    await document.fonts.ready;
    await new Promise(r => setTimeout(r, 600));
    const editor = document.querySelector('.text-content-editor');
    const rect = el => { const r = el.getBoundingClientRect(); return {x:r.x,y:r.y,width:r.width,height:r.height}; };
    const measure = selector => { const el = document.querySelector(selector); if(!el) throw new Error(selector); const s=getComputedStyle(el); return {rect:rect(el),fontSize:s.fontSize,lineHeight:s.lineHeight,fontWeight:s.fontWeight,padding:s.padding,borderRadius:s.borderRadius,background:s.background,color:s.color}; };
    const data = { name:new URLSearchParams(location.search).get('case'),viewport:{width:innerWidth,height:innerHeight},
        provenance:'Original ExifConfig in unmodified persistent MDialog, original desktop ContentStyle and host styles. No native measurements.',
        dialog:measure('.m-dialog'),editor:measure('.text-content-editor'),header:measure('.editor-header'),body:measure('.editor-body'),
        compose:measure('.compose-pane'),library:measure('.field-library'),title:measure('.header-title'),preview:measure('.resolved-preview') };
    await fetch('/text-content-measure/'+data.name,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)});
    parent.postMessage({type:'wm-text-content-measured'},location.origin);
} };
