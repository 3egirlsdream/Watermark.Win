window.measureTemplateLibrary = async function () {
    const page = document.querySelector('.desktop-library');
    const variant = new URLSearchParams(location.search).get('measure');
    if (!variant) return;
    if (!page.querySelector('.library-card')) await new Promise(resolve => {
        const observer = new MutationObserver(() => {
            if (!page.querySelector('.library-card')) return;
            observer.disconnect();
            resolve();
        });
        observer.observe(page, {childList: true, subtree: true});
    });
    const parts = {
        heading: '.library-heading', kicker: '.library-heading small', title: '.library-heading h1',
        subtitle: '.library-heading p', search: '.library-search', input: '.library-search input',
        searchIcon: '.library-search svg', refresh: '.secondary-command', create: '.primary-command',
        body: '.library-body', card: '.library-card', preview: '.library-preview', badge: '.library-preview>span',
        name: '.library-card-copy strong', description: '.library-card-copy small', actions: '.library-card-actions',
        upload: '.library-card-actions .upload', edit: '.library-card-actions .edit', delete: '.library-card-actions .delete'
    };
    const root = page.getBoundingClientRect();
    function measure(element) {
        const {x, y, width, height} = element.getBoundingClientRect();
        const style = getComputedStyle(element);
        const rect = {x: x - root.x, y: y - root.y, width, height};
        const keys = ['fontFamily', 'fontSize', 'fontWeight', 'lineHeight', 'letterSpacing', 'padding', 'gap', 'color',
            'backgroundColor', 'borderRadius', 'outlineColor', 'outlineWidth', 'outlineOffset', 'outlineStyle'];
        return {rect, ...Object.fromEntries(keys.map(key => [key, style[key]]))};
    }
    function snapshot() {
        return Object.fromEntries(Object.entries(parts).map(([key, selector]) => {
            const element = page.querySelector(selector);
            const icon = element.matches('button') ? element.querySelector('svg') : null;
            const label = element.matches('button') ? element.querySelector('span') : null;
            return [key, {...measure(element), icon: icon && measure(icon), label: label && measure(label)}];
        }));
    }
    await document.fonts.ready;
    const result = {width: root.width, viewportWidth: innerWidth, dpr: devicePixelRatio, initial: snapshot(), focused: {}};
    let pending = Promise.resolve();
    function publish() {
        const body = JSON.stringify(result);
        pending = pending.then(() => fetch('/template-library-measure/' + variant,
            {method: 'POST', headers: {'Content-Type': 'application/json'}, body}));
    }
    page.addEventListener('focusin', event => {
        const entry = Object.entries(parts).find(([, selector]) => event.target.matches(selector));
        if (entry) requestAnimationFrame(() => {
            result.focused[entry[0]] = { keyboard: event.target.matches(':focus-visible'), ...measure(event.target) };
            publish();
        });
    });
    publish();
};
