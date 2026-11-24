async function measureDesktopAdmin(state) {
    const waitFor = async predicate => {
        const deadline = performance.now() + 7000;
        while (!predicate()) {
            if (performance.now() >= deadline) throw new Error('The original dashboard state did not appear.');
            await new Promise(requestAnimationFrame);
        }
    };
    await document.fonts.ready;
    const first = {
        loading: '.loading-kpis', error: '.dashboard-error', denied: '.dashboard-denied'
    }[state] ?? '.kpi-grid';
    await waitFor(() => document.querySelector(first));
    const shell = document.querySelector('.dashboard-shell');
    const tab = { traffic: 1, content: 2, commerce: 3 }[state];
    if (tab !== undefined) {
        shell.querySelectorAll('.dashboard-tab')[tab].click();
        await waitFor(() => shell.querySelectorAll('.dashboard-tab')[tab].classList.contains('active'));
    } else if (state === 'refreshing') {
        shell.querySelector('.icon-action').click();
        await waitFor(() => shell.querySelector('.refresh-line'));
    } else if (state === 'scrolled') {
        shell.scrollTop = 340;
        await waitFor(() => shell.scrollTop > 0);
    }
    await new Promise(requestAnimationFrame);
    await new Promise(requestAnimationFrame);

    const nodes = {};
    const add = (name, node) => {
        if (!node) return;
        const { x, y, width, height } = node.getBoundingClientRect();
        const css = getComputedStyle(node);
        nodes[name] = {
            x, y, width, height, color: css.color, background: css.backgroundColor, padding: css.padding,
            fontSize: css.fontSize, lineHeight: css.lineHeight, fontFamily: css.fontFamily, shadow: css.boxShadow
        };
    };
    for (const [name, selector] of Object.entries({
        shell: '.dashboard-shell', header: '.dashboard-header', heading: '.dashboard-heading', kicker: '.heading-kicker',
        title: '.heading-title-row h1', chip: '.heading-title-row .m-chip', subtitle: '.dashboard-heading p',
        actions: '.dashboard-actions', updated: '.generated-at', refresh: '.icon-action', refreshIcon: '.icon-action svg',
        filter: '.dashboard-filterbar', presets: '.preset-group', preset: '.preset-button.active', range: '.custom-range',
        firstDate: '.custom-range label:first-child', firstInput: '.custom-range label:first-child input',
        lastDate: '.custom-range label:last-child', lastInput: '.custom-range label:last-child input',
        arrow: '.range-arrow', summary: '.range-summary', tabs: '.dashboard-tabs', body: '.dashboard-content',
        kpis: '.kpi-grid', kpiLabel: '.kpi-topline span', kpiIcon: '.kpi-topline svg', kpiValue: '.kpi-card strong',
        kpiNote: '.kpi-card small', charts: '.dashboard-grid', firstChart: '.data-card', chartPlot: '.data-card svg',
        metrics: '.metric-strip', commerce: '.commerce-hero', table: '.dashboard-table',
        skeletons: '.loading-kpis', loading: '.loading-panel', spinner: '.loading-panel .m-progress-circular',
        failure: '.dashboard-error', retry: '.dashboard-error button', denied: '.dashboard-denied', refreshLine: '.refresh-line'
    })) add(name, document.querySelector(selector));
    for (const [prefix, selector] of Object.entries({
        tab: '.dashboard-tab', tabIcon: '.dashboard-tab svg', card: '.kpi-card', chart: '.data-card', skeleton: '.skeleton-card'
    })) [...document.querySelectorAll(selector)].forEach((element, index) => add(prefix + index, element));
    window.chrome?.webview?.postMessage({
        type: 'desktop-admin', width: innerWidth, height: innerHeight, scroll: shell?.scrollTop ?? 0, nodes
    });
}
