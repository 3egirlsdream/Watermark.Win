window.watermarkTextContentReference = { async capture() {
    await document.fonts.ready;
    await new Promise(r => setTimeout(r, 600));
    const editor = document.querySelector('.text-content-editor');
    const rect = el => { const r = el.getBoundingClientRect(); return {x:r.x,y:r.y,width:r.width,height:r.height}; };
    const measure = selector => { const el = document.querySelector(selector); if(!el) throw new Error(selector); const s=getComputedStyle(el); return {rect:rect(el),fontSize:s.fontSize,lineHeight:s.lineHeight,fontWeight:s.fontWeight,padding:s.padding,borderRadius:s.borderRadius,background:s.background,color:s.color}; };
    const data = { name:new URLSearchParams(location.search).get('case'),viewport:{width:innerWidth,height:innerHeight},
        provenance:'Original ExifConfig in unmodified persistent MDialog, original desktop ContentStyle and host styles. No native measurements.',
        dialog:measure('.m-dialog'),editor:measure('.text-content-editor'),header:measure('.editor-header'),body:measure('.editor-body'),
        compose:measure('.compose-pane'),library:measure('.field-library'),title:measure('.header-title'),preview:measure('.resolved-preview'),
        fields:Object.fromEntries(['.field-library-header','.field-search','.field-search input','.field-categories','.field-categories button','.field-list','.field-row','.field-main','.field-main strong','.field-main small','.field-actions','.field-used','.field-add','.field-add .wm-icon'].map(selector=>[selector,Array.from(document.querySelectorAll(selector)).map(el=>{const s=getComputedStyle(el);return {rect:rect(el),text:el.textContent.trim(),fontSize:s.fontSize,lineHeight:s.lineHeight,fontWeight:s.fontWeight,padding:s.padding,gap:s.gap,color:s.color,background:s.backgroundColor,border:s.borderBottomWidth,display:s.display};})])) };
    if (data.name?.startsWith('segment-') || data.name?.startsWith('source-')) {
        const selectors = data.name.startsWith('source-')
            ? ['.source-row', '.source-label', '.source-label .wm-icon', '.source-label strong', '.source-label small',
               '.source-picker', '.source-picker .wm-select__trigger', '.source-picker .wm-select__trigger span',
               '.source-picker .wm-select__trigger .wm-icon', '.segment-settings']
            : ['.composer-surface', '.literal-input', '.content-token', '.content-token .wm-icon', '.content-token strong',
            '.composer-toolbar', '.secondary-command', '.secondary-command .wm-icon', '.segment-settings', '.settings-heading',
            '.settings-icon', '.settings-icon .wm-icon', '.settings-heading strong', '.settings-grid', '.field-control input',
            '.segment-actions button', '.segment-actions .wm-icon', '.settings-note', '.empty-composer'];
        data.segment = Object.fromEntries(selectors.map(selector => [selector, Array.from(editor.querySelectorAll(selector), el => {
            const css = getComputedStyle(el);
            return { rect: rect(el), text: el.textContent.trim(), value: el.value, opacity: css.opacity, disabled: !!el.disabled };
        })]));
        delete data.fields;
    }
    await fetch('/text-content-measure/'+data.name,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)});
    parent.postMessage({type:'wm-text-content-measured'},location.origin);
} };
