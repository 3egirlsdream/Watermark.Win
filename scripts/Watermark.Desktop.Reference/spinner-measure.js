window.addEventListener('load', async () => {
  await document.fonts.ready;
  await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
  const query = new URLSearchParams(location.search), milliseconds = Number(query.get('spinner-ms') || 0);
  const host = document.querySelector('.preview-loading .m-progress-circular'), svg = host.querySelector('svg'), circle = svg.querySelector('circle');
  const animations = svg.getAnimations({ subtree: true }).filter(animation => animation.animationName?.startsWith('progress-circular-'));
  for (const animation of animations) { animation.pause(); animation.currentTime = milliseconds; }
  await new Promise(resolve => requestAnimationFrame(resolve));
  const h = getComputedStyle(host), s = getComputedStyle(svg), c = getComputedStyle(circle);
  const width = parseFloat(h.width), height = parseFloat(h.height);
  const [ox, oy] = s.transformOrigin.split(' ').map(parseFloat);
  const clone = circle.cloneNode(true);
  clone.removeAttribute('class'); clone.removeAttribute('style');
  for (const key of ['stroke', 'stroke-width', 'stroke-dasharray', 'stroke-dashoffset', 'stroke-linecap', 'fill']) clone.setAttribute(key, c.getPropertyValue(key));
  // Serialize the original circle and its computed CSS transform into a standalone
  // SVG. This is a browser-rendered vector artifact, not a screenshot of the page.
  const markup = `<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="0 0 ${width} ${height}"><g transform="translate(${ox} ${oy}) ${s.transform === 'none' ? '' : s.transform} translate(${-ox} ${-oy})"><svg width="${width}" height="${height}" viewBox="${svg.getAttribute('viewBox')}">${clone.outerHTML}</svg></g></svg>`;
  const rasters = {};
  for (const scale of [1, 2]) { const image = new Image(); image.src = 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent(markup.replace(`width="${width}" height="${height}"`, `width="${width * scale}" height="${height * scale}"`)); await image.decode(); const canvas = document.createElement('canvas'); canvas.width = width * scale; canvas.height = height * scale; canvas.getContext('2d').drawImage(image, 0, 0); rasters[scale] = canvas.toDataURL('image/png').split(',')[1]; }
  const data = { milliseconds, width, height, viewBox: svg.getAttribute('viewBox'), cx: circle.getAttribute('cx'), cy: circle.getAttribute('cy'), radius: circle.getAttribute('r'), contourLength: circle.getTotalLength(), strokeWidth: c.strokeWidth, dashArray: c.strokeDasharray, dashOffset: c.strokeDashoffset, lineCap: c.strokeLinecap, stroke: c.stroke, transform: s.transform, transformOrigin: s.transformOrigin, animations: animations.map(animation => ({ name: animation.animationName, ...animation.effect.getTiming(), keyframes: animation.effect.getKeyframes() })), serializedSvg: markup, rasters };
  await fetch('/measure?id=' + encodeURIComponent('spinner-' + milliseconds), { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(data) });
  if (parent !== window) parent.postMessage({ type: 'wm-reference-measured' }, location.origin);
});
