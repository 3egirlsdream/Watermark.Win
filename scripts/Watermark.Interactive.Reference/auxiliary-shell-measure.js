window.measureAuxiliaryShell = async function () {
    const name = new URLSearchParams(location.search).get('measure');
    if (!name) return;
    const parts = {
        toolbar: '.aux-toolbar', back: '.aux-back', title: '.aux-title', titleText: '.aux-title strong',
        subtitle: '.aux-title small', account: '.aux-account', aside: '.aux-sidebar',
        heading: '.aux-sidebar-heading', kicker: '.aux-sidebar-heading small', menuTitle: '.aux-sidebar-heading strong',
        note: '.aux-session-note', dot: '.aux-session-note>span', noteText: '.aux-session-note>small', main: '.aux-main',
        libraryHeading: '.library-heading', librarySearch: '.library-search'
    };
    function measure(element) {
        if (!element) return null;
        const {x, y, width, height} = element.getBoundingClientRect();
        const style = getComputedStyle(element);
        return {rect: {x, y, width, height}, color: style.color, background: style.backgroundColor,
            padding: style.padding, fontSize: style.fontSize, lineHeight: style.lineHeight, weight: style.fontWeight,
            outline: style.outline, offset: style.outlineOffset};
    }
    await document.fonts.ready;
    const captures = [];
    let pending = Promise.resolve();
    function capture() {
        const elements = Object.fromEntries(Object.entries(parts).map(([key, selector]) => [key, measure(document.querySelector(selector))]));
        const nav = [...document.querySelectorAll('.aux-nav-button')].map(button => ({label: button.textContent.trim(),
            active: button.classList.contains('is-active'), ...measure(button), icon: measure(button.querySelector('svg')),
            text: measure(button.querySelector('span'))}));
        const next = {elements, nav};
        if (JSON.stringify(next) === JSON.stringify(captures.at(-1))) return;
        captures.push(next);
        const body = JSON.stringify({width: innerWidth, height: innerHeight, dpr: devicePixelRatio, captures});
        pending = pending.then(() => fetch('/auxiliary-shell-measure/' + name,
            {method: 'POST', headers: {'Content-Type': 'application/json'}, body}));
    }
    const schedule = () => requestAnimationFrame(capture);
    const host = document.querySelector('.mac-workspace-viewport').parentElement;
    new MutationObserver(schedule).observe(host, {subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: ['class']});
    host.addEventListener('focusin', schedule);
    capture();
};
