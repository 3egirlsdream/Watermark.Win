window.addEventListener('load', async () => {
  await document.fonts.ready;
  const query = new URLSearchParams(location.search);
  if (query.has('inspector')) {
    document.querySelector('.m-application').style.width = (Number(query.get('w')) || 340) + 'px';
    document.querySelector('.main-workspace').style.height = (Number(query.get('h')) || 820) + 'px';
  }
  const scroller=document.querySelector('.inspector-scroll');
  if(query.get('scroll')==='bottom'&&scroller)scroller.scrollTop=scroller.scrollHeight;
  await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
  const selectors = ['.main-workspace','.reference-rail','.reference-library','.reference-preview','.mac-mode-inspector','.inspector-scroll','.inspector-block','.export-block-heading','.ghost-button','.pending-export-note','.wm-export-panel','.wm-export-body','.wm-export-overview','.wm-export-overview-icon','.wm-export-overview strong','.wm-export-format-badge','.wm-export-section','.wm-export-section-heading','.wm-export-choice','.wm-export-choice-mark','.wm-export-choice-check','.wm-export-quality','.mac-inspector-slider','.mac-slider','input[type=number]','.wm-export-resolution-grid','.wm-export-resolution','.wm-export-number-field','.wm-export-number-input','.wm-export-number-input small','.wm-export-destination','.wm-export-selected-directory','.wm-retry','.wm-export-progress','.wm-export-results','.wm-export-results li','.wm-export-actions','.wm-export-run','.wm-export-run>span','.wm-export-run .wm-icon','.wm-export-actions>small'];
  const measure = el => {
    const rect = el.getBoundingClientRect(), s = getComputedStyle(el);
    return { text:el.textContent.trim(), rect:{x:rect.x,y:rect.y,width:rect.width,height:rect.height}, font:s.fontFamily, fontSize:s.fontSize, lineHeight:s.lineHeight, fontWeight:s.fontWeight, color:s.color, background:s.background, radius:s.borderRadius, padding:s.padding, gap:s.gap, border:s.border, display:s.display };
  };
  const data = { viewport:{width:innerWidth,height:innerHeight,devicePixelRatio}, scroll:scroller?{offset:scroller.scrollTop,extent:scroller.scrollHeight,viewport:scroller.clientHeight,width:scroller.clientWidth}:null, fonts:[...document.fonts].map(f=>({family:f.family,status:f.status})), columns:getComputedStyle(document.querySelector('.main-workspace')).gridTemplateColumns, elements:Object.fromEntries(selectors.map(s=>[s,[...document.querySelectorAll(s)].map(measure)])) };
  await fetch('/measure?id=' + encodeURIComponent(query.get('id') || 'default'),{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)});
  if (parent !== window) parent.postMessage({type:'wm-reference-measured'},location.origin);
});
