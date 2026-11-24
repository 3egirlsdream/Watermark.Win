window.measureResourceLibrary = async function () {
    const variant = new URLSearchParams(location.search).get('measure');
    if (!variant) return;
    const page = document.querySelector('.desktop-resources');
    const selectors = {
        heading: '.resources-heading', title: 'h1', subtitle: '.resources-heading p', import: '.import-command',
        importIcon: '.import-command svg', importText: '.import-command span', toolbar: '.resource-toolbar',
        summary: '.resource-toolbar>span', tabs: '.resource-toolbar nav', logos: 'nav button:first-child',
        logoIcon: 'nav button:first-child svg', logoText: 'nav button:first-child span', fonts: 'nav button:last-child',
        fontIcon: 'nav button:last-child svg', fontText: 'nav button:last-child span', refresh: '.refresh-command',
        refreshIcon: '.refresh-command svg', emptyIcon: '.resource-empty>svg', emptyTitle: '.resource-empty>strong',
        emptyText: '.resource-empty>span', preview: '.resource-preview', copy: '.resource-copy',
        remove: '.resource-action.delete', removeIcon: '.resource-action.delete svg', download: '.resource-action.download'
    };
    function measure(element) {
        if (!element) return null;
        const root = page.getBoundingClientRect();
        const {x, y, width, height} = element.getBoundingClientRect();
        const style = getComputedStyle(element);
        return {rect: {x: x - root.x, y: y - root.y, width, height}, color: style.color, background: style.backgroundColor,
            text: element.textContent.trim(), lineHeight: style.lineHeight, fontSize: style.fontSize, fontWeight: style.fontWeight,
            shadow: style.boxShadow, outline: style.outline};
    }
    await document.fonts.ready;
    const states = {};
    let pending = Promise.resolve();
    function sample() {
        if (page.querySelector('[role=progressbar]')) return;
        const kind = page.querySelector('.resource-toolbar nav button.is-active')?.textContent.trim() === '字体库' ? 'fonts' : 'logos';
        const elements = Object.fromEntries(Object.entries(selectors).map(([key, selector]) => [key, measure(page.querySelector(selector))]));
        const cards = [...page.querySelectorAll('.resource-card')].map(measure);
        states[kind] = {width: page.getBoundingClientRect().width, elements, cards};
        const body = JSON.stringify({viewportWidth: innerWidth, dpr: devicePixelRatio, states});
        pending = pending.then(() => fetch('/resource-library-measure/' + variant,
            {method: 'POST', headers: {'Content-Type': 'application/json'}, body}));
    }
    new MutationObserver(() => requestAnimationFrame(sample)).observe(page, {subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: ['class']});
    sample();
};
