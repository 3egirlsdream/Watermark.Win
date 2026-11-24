async function measureDesktopSettings() {
    const selectors = {
        page: '.desktop-settings', heading: '.settings-heading', kicker: '.settings-heading small',
        title: '.settings-heading h1', description: '.settings-heading p', scroll: '.settings-scroll',
        grid: '.settings-grid', account: '.account-card', processing: '.processing-card',
        storage: '.resource-card', version: '.update-card', cardHeader: '.processing-card > header',
        cardIcon: '.processing-card .card-icon', cardGlyph: '.processing-card .card-icon svg',
        cardName: '.processing-card h2', signedOut: '.account-empty', signedIn: '.account-summary',
        avatar: '.account-avatar', accountAction: '.account-card > button:first-of-type',
        switchRow: '.switch-row', checkbox: '.switch-row input', checkboxTitle: '.switch-row strong',
        checkboxDescription: '.switch-row small', rangeRow: '.range-row', rangeOutput: '.range-row output',
        slider: '.range-row input', save: '.save-command', saveIcon: '.save-command svg',
        saveLabel: '.save-command span', temp: '.resource-card > button:nth-of-type(2)',
        tempSize: '.resource-card > button:nth-of-type(2) small', tempIcon: '.resource-card > button:nth-of-type(2) svg',
        versionRow: '.version-row', versionTitle: '.version-row strong', versionMessage: '.version-row small',
        checkUpdate: '.version-row button', updateAction: '.update-card .primary-row',
        protocol: '.update-card button:has(span):not(.primary-row):nth-last-of-type(4)',
        privacy: '.update-card button.danger'
    };
    const deadline = performance.now() + 5000;
    await document.fonts.ready;
    while (!document.querySelector(selectors.grid) && performance.now() < deadline)
        await new Promise(requestAnimationFrame);
    const nodes = {};
    for (const [name, selector] of Object.entries(selectors)) {
        const node = document.querySelector(selector);
        if (!node) continue;
        const { x, y, width, height } = node.getBoundingClientRect();
        const css = getComputedStyle(node);
        nodes[name] = {
            x, y, width, height, clientWidth: node.clientWidth, clientHeight: node.clientHeight,
            scrollHeight: node.scrollHeight, color: css.color, background: css.backgroundColor,
            fontSize: css.fontSize, fontWeight: css.fontWeight, padding: css.padding, margin: css.margin,
            borderWidth: css.borderBottomWidth, borderRadius: css.borderRadius
        };
    }
    const focus = {};
    for (const name of ['save', 'checkUpdate', 'accountAction', 'checkbox', 'slider']) {
        const node = document.querySelector(selectors[name]);
        if (!node) continue;
        node.focus({ preventScroll: true });
        const css = getComputedStyle(node);
        const { x, y, width, height } = node.getBoundingClientRect();
        focus[name] = {
            outline: css.outline, outlineOffset: css.outlineOffset, focusVisible: node.matches(':focus-visible'),
            rect: [x, y, width, height]
        };
        node.blur();
    }
    const report = { type: 'desktop-settings', width: innerWidth, height: innerHeight, dpr: devicePixelRatio, nodes, focus };
    window.chrome?.webview?.postMessage(report);
}
