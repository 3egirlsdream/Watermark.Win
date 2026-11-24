window.measureTemplateMarket = async function () {
    const variant = new URLSearchParams(location.search).get('measure');
    if (!variant) return;
    await document.fonts.ready;
    const page = document.querySelector('.desktop-market');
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
