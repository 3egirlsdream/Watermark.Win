window.measureTemplateMarket = async function () {
    const variant = new URLSearchParams(location.search).get('measure');
    if (!variant) return;
    await document.fonts.ready;
    const page = document.querySelector('.desktop-market');
    if (variant === 'motion') {
        await measureTemplateMarketMotion(page);
        return;
    }
    const selectors = {
        toolbar: '.market-controls', tabs: '.market-controls nav', category: '.market-controls nav button',
        field: '.market-search', input: '.market-search input', searchIcon: '.market-search>svg', clear: '.market-search-clear',
        clearIcon: '.market-search-clear svg', submit: '.market-search-command', refresh: '.market-refresh-command',
        refreshIcon: '.market-refresh-command svg', refreshText: '.market-refresh-command span', results: '.market-results',
        card: '.market-card', preview: '.template-preview', placeholder: '.template-skeleton svg', badge: '.template-badge',
        downloaded: '.template-downloaded', download: '.card-download', recommend: '.card-recommend',
        copy: '.template-meta', name: '.template-meta>strong', creator: '.creator-line small', seal: '.creator-verified',
        count: '.download-count', countIcon: '.download-count svg', finish: '.market-end',
        empty: '.market-empty', emptyIcon: '.market-empty>svg', emptyTitle: '.market-empty>strong', emptyText: '.market-empty>span',
    };
    let pending = Promise.resolve();
    function sample() {
        if (page.querySelector('.market-results')?.getAttribute('aria-busy') === 'true') return;
        const root = page.getBoundingClientRect();
        function measure(element) {
            const {x, y, width, height} = element.getBoundingClientRect();
            const style = getComputedStyle(element);
            return {x: x - root.x, y: y - root.y, width, height, text: element.textContent.trim(),
                color: style.color, background: style.backgroundColor, lineHeight: style.lineHeight,
                fontSize: style.fontSize, fontWeight: style.fontWeight, opacity: style.opacity};
        }
        const body = JSON.stringify({width: root.width, height: root.height, viewport: innerWidth, dpr: devicePixelRatio,
            resultsClientWidth: page.querySelector('.market-results').clientWidth,
            elements: Object.fromEntries(Object.entries(selectors).map(([name, selector]) => [name, [...page.querySelectorAll(selector)].map(measure)]))});
        pending = pending.then(() => fetch('/template-market-measure/' + variant,
            {method: 'POST', headers: {'Content-Type': 'application/json'}, body})).then(response => {
                if (response.ok && parent !== window) parent.postMessage('market-measured', location.origin);
            });
    }
    new MutationObserver(() => requestAnimationFrame(sample)).observe(page,
        {subtree: true, childList: true, attributes: true, attributeFilter: ['aria-busy', 'class']});
    requestAnimationFrame(sample);
};

async function measureTemplateMarketMotion(page) {
    const card = page.querySelector('.market-card');
    const download = card.querySelector('.card-download');
    const recommend = card.querySelector('.card-recommend');
    const image = card.querySelector('img');
    await image.decode();
    const frame = () => new Promise(resolve => requestAnimationFrame(resolve));
    await frame();
    const read = (element) => {
        const style = getComputedStyle(element);
        const {x, y, width, height} = element.getBoundingClientRect();
        return {x, y, width, height, translateY: new DOMMatrixReadOnly(style.transform === 'none' ? undefined : style.transform).m42,
            opacity: Number(style.opacity), border: style.borderTopColor, shadow: style.boxShadow, background: style.backgroundColor,
            color: style.color, borderRadius: style.borderTopLeftRadius, filter: style.backdropFilter,
            transition: style.transition};
    };
    const sample = () => ({card: read(card), download: read(download), recommend: read(recommend)});
    const report = {viewport: innerWidth, dpr: devicePixelRatio, image: read(image), idle: sample(), enter: [], leave: []};
    async function capture(direction) {
        await frame();
        // Read the changed pseudo-class style so Chromium has created its CSSTransitions.
        sample();
        const transitions = card.getAnimations({subtree: true}).filter(animation => animation instanceof CSSTransition);
        for (const transition of transitions) transition.pause();
        for (const time of [0, 35, 70, 105, 140]) {
            for (const transition of transitions) transition.currentTime = time;
            report[direction].push({time, ...sample()});
        }
        for (const transition of transitions) transition.finish();
        const names = transitions.map(animation => animation.transitionProperty).sort();
        report[direction + 'Properties'] = names;
        if (names.length === 0) return;
        const result = await fetch('/template-market-measure/motion',
            {method: 'POST', headers: {'Content-Type': 'application/json'}, body: JSON.stringify(report)});
        if (result.ok) window.chrome?.webview?.postMessage({type: 'market-motion', direction});
    }
    card.addEventListener('pointerenter', () => capture('enter'), {once: true});
    card.addEventListener('pointerleave', () => capture('leave'), {once: true});
}
