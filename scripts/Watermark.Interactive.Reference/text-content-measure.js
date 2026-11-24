window.watermarkTextContentReference = { async capture(sourceText) {
    await document.fonts.ready;
    await new Promise(r => setTimeout(r, 600));
    const editor = document.querySelector('.text-content-editor');
    const name = new URLSearchParams(location.search).get('case');
    if (name === 'segment-states') {
        observeSegmentStates(editor, name);
        return;
    }
    if (name === 'responsive-library') {
        editor.querySelector('.composer-toolbar .is-accent').click();
        for (let i = 0; i < 100 && !editor.classList.contains('field-library-open'); i++)
            await new Promise(resolve => setTimeout(resolve, 25));
        if (!editor.classList.contains('field-library-open')) throw new Error('The original field library did not open.');
    }
    const rect = el => { const r = el.getBoundingClientRect(); return {x:r.x,y:r.y,width:r.width,height:r.height}; };
    const measure = selector => { const el = document.querySelector(selector); if(!el) throw new Error(selector); const s=getComputedStyle(el); return {rect:rect(el),fontSize:s.fontSize,lineHeight:s.lineHeight,fontWeight:s.fontWeight,padding:s.padding,borderRadius:s.borderRadius,background:s.background,color:s.color}; };
    const data = { name,viewport:{width:innerWidth,height:innerHeight},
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
    if (name?.startsWith('responsive-')) {
        const selectors = ['.header-command', '.header-title strong', '.header-title span', '.mobile-footer', '.mobile-footer button',
            '.composer-surface', '.literal-input', '.content-token', '.composer-toolbar', '.secondary-command',
            '.segment-settings', '.settings-grid', '.field-control input', '.mobile-segments', '.segment-row', '.segment-row-actions button',
            '.field-library-header', '.field-library-back', '.field-library-close', '.field-search', '.field-categories button', '.field-row', '.field-add'];
        data.responsive = Object.fromEntries(selectors.map(selector => [selector, Array.from(editor.querySelectorAll(selector), el => ({
            ...measureElement(el), text: el.textContent.trim(), visible: !!el.getClientRects().length
        }))]));
    }
    if (name === 'typography') {
        const context = document.createElement('canvas').getContext('2d');
        const selectors = ['.header-command:not(.is-primary)', '.header-command.is-primary', '.header-title strong', '.header-title span',
            '.section-heading h2', '.resolved-copy', '.preview-tag', '.field-library-header strong',
            '.field-categories button', '.field-main strong', '.field-main small', '.literal-input',
            '.field-control input', '.field-search input'];
        data.typography = Object.fromEntries(selectors.map(selector => [selector, measureText(editor.querySelector(selector))]));
        data.devicePixelRatio = devicePixelRatio;

        function measureText(element) {
            if (!element) return null;
            const input = element instanceof HTMLInputElement;
            const placeholder = input && !element.value;
            const style = getComputedStyle(element, placeholder ? '::placeholder' : null);
            const range = document.createRange();
            range.selectNodeContents(element);
            const bounds = range.getBoundingClientRect();
            context.font = `${style.fontWeight} ${style.fontSize} ${style.fontFamily}`;
            context.letterSpacing = style.letterSpacing === 'normal' ? '0px' : style.letterSpacing;
            const text = input ? element.value || element.placeholder : element.textContent.trim();
            const metrics = context.measureText(text);
            return { text, font: context.font, fontSize: style.fontSize, lineHeight: style.lineHeight,
                letterSpacing: context.letterSpacing, fontWeight: style.fontWeight, width: input ? rect(element).width : bounds.width,
                advance: metrics.width, ascent: metrics.actualBoundingBoxAscent, descent: metrics.actualBoundingBoxDescent };
        }
    }
    if (name?.startsWith('preview-')) {
        const copy = editor.querySelector('.resolved-copy');
        const style = getComputedStyle(copy);
        const range = document.createRange();
        range.selectNodeContents(copy);
        Object.assign(data, { sourceText, devicePixelRatio, copy: measure('.resolved-copy'),
            copyText: copy.textContent, whiteSpace: style.whiteSpace, overflowWrap: style.overflowWrap,
            lineRects: Array.from(range.getClientRects(), r => ({ x: r.x, y: r.y, width: r.width, height: r.height })) });
        delete data.fields;
    }
    await fetch('/text-content-measure/'+data.name,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)});
    parent.postMessage({type:'wm-text-content-measured'},location.origin);

    function measureElement(el) {
        const css = getComputedStyle(el);
        return { rect: rect(el), fontSize: css.fontSize, lineHeight: css.lineHeight, padding: css.padding, display: css.display };
    }
} };

function observeSegmentStates(editor, name) {
    const selectors = {
        composer: '.composer-surface', literal: '.literal-input',
        field: '.content-token:not(.is-break)', lineBreak: '.content-token.is-break',
        setting: '.field-control input', search: '.field-search input'
    };
    const trace = { name, devicePixelRatio, viewport: { width: innerWidth, height: innerHeight }, states: [] };
    let previous, pending;
    let write = Promise.resolve();
    function sample() {
        pending = undefined;
        const state = Object.fromEntries(Object.entries(selectors).map(([name, selector]) => {
            const element = editor.querySelector(selector);
            if (!element) return [name, null];
            const css = getComputedStyle(element);
            return [name, {
                hover: element.matches(':hover'), focused: element.matches(':focus'),
                focusWithin: element.matches(':focus-within'), focusVisible: element.matches(':focus-visible'),
                selected: element.classList.contains('is-selected'), background: css.backgroundColor,
                border: css.borderTopColor, shadow: css.boxShadow, outline: css.outlineStyle,
                outlineColor: css.outlineColor, outlineWidth: css.outlineWidth, outlineOffset: css.outlineOffset
            }];
        }));
        const fingerprint = JSON.stringify(state);
        if (fingerprint === previous) return;
        previous = fingerprint;
        trace.states.push(state);
        const body = JSON.stringify(trace);
        write = write.then(() => fetch('/text-content-measure/' + name,
            { method: 'POST', headers: { 'Content-Type': 'application/json' }, body }));
    }
    function schedule() {
        clearTimeout(pending);
        pending = setTimeout(sample, 120);
    }
    for (const event of ['focusin', 'focusout', 'pointerover', 'pointerout', 'keydown', 'click'])
        editor.addEventListener(event, schedule, true);
    new MutationObserver(schedule).observe(editor, { subtree: true, childList: true, attributes: true, attributeFilter: ['class'] });
    sample();
}
