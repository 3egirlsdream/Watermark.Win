window.addEventListener('load', async () => {
  await document.fonts.ready;
  await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
  const selectors=['.mac-preview-workspace','.preview-pane','.preview-empty','.preview-empty svg','.preview-empty span','.preview-toolbar','.mode-pill','.compare-hold','.preview-action','.preview-stage','.wm-preview-image','.preview-loading','.preview-loading span','.m-progress-circular','.original-badge'];
  const measure=element=>{const r=element.getBoundingClientRect(),s=getComputedStyle(element);return{text:element.textContent.trim(),rect:{x:r.x,y:r.y,width:r.width,height:r.height},font:s.fontFamily,fontSize:s.fontSize,lineHeight:s.lineHeight,fontWeight:s.fontWeight,padding:s.padding,border:s.border,radius:s.borderRadius,color:s.color,background:s.background};};
  const data={viewport:{width:innerWidth,height:innerHeight,devicePixelRatio},elements:Object.fromEntries(selectors.map(selector=>[selector,[...document.querySelectorAll(selector)].map(measure)]))};
  data.toolbarTextLines = Object.fromEntries(['.mode-pill','.compare-hold'].map(selector => {
    const lines = [];
    const element = document.querySelector(selector);
    if (element) {
      const range = document.createRange();
      range.selectNodeContents(element);
      for (const { x, y, width, height } of range.getClientRects()) lines.push({ x, y, width, height });
    }
    return [selector, lines];
  }));
  const exifIcon = document.querySelector('.preview-action svg');
  data.exifIcon = exifIcon ? measure(exifIcon) : null;
  const query=new URLSearchParams(location.search);
  const post = (id, body) => fetch('/measure?id='+encodeURIComponent(id),{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)});
  if (query.has('toolbar-states')) {
    const buttons = document.querySelectorAll('.compare-hold, .preview-action');
    const snapshot = (button, name) => {
      const style = getComputedStyle(button), overlay = getComputedStyle(button, '::before');
      const id = button.matches('.compare-hold') ? 'hold' : 'exif';
      post(`preview-toolbar-${id}-${name}`, {
        focusVisible: button.matches(':focus-visible'), hovered: button.matches(':hover'),
        outline: style.outline, outlineOffset: style.outlineOffset,
        overlayOpacity: overlay.opacity, overlayColor: overlay.backgroundColor, backgroundColor: style.backgroundColor,
        button: measure(button), icon: id === 'exif' ? measure(exifIcon) : null,
      });
    };
    for (const button of buttons) {
      snapshot(button, 'idle');
      button.addEventListener('pointerenter', () => setTimeout(() => snapshot(button, 'hover'), 300));
      button.addEventListener('focus', () => setTimeout(() => {
        if (button.matches(':focus-visible')) snapshot(button, 'focus');
      }, 300));
    }
  }
  await post(query.get('id') || 'preview', data);
  if(parent!==window)parent.postMessage({type:'wm-reference-measured'},location.origin);
});
