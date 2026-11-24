async function measurePosterAssignment() {
    const selectors = {
        dialog: '.m-dialog--active',
        card: '.poster-assignment-dialog',
        header: '.poster-assignment-header',
        kicker: '.poster-assignment-header small',
        title: '.poster-assignment-header h3',
        description: '.poster-assignment-header p',
        close: '.poster-assignment-header button',
        list: '.poster-assignment-list',
        row: '.poster-assignment-item',
        secondRow: '.poster-assignment-item:nth-child(2)',
        emptyRow: '.poster-assignment-item.is-empty',
        grip: '.poster-assignment-grip svg',
        badge: '.poster-assignment-index',
        slotLabel: '.poster-assignment-copy strong',
        filename: '.poster-assignment-copy small',
        actions: '.poster-assignment-actions',
        up: '.poster-assignment-actions button:nth-child(1)',
        down: '.poster-assignment-actions button:nth-child(2)',
        downIcon: '.poster-assignment-actions button:nth-child(2) svg',
        replace: '.poster-assignment-actions button:nth-child(3)',
        footer: '.poster-assignment-footer',
        count: '.poster-assignment-footer span',
        cancel: '.poster-assignment-footer button:nth-of-type(1)',
        confirm: '.poster-assignment-footer button:nth-of-type(2)'
    };
    await document.fonts.ready;
    const deadline = performance.now() + 5000;
    await new Promise((resolve, reject) => {
        const waitForDialog = () => {
            const dialog = document.querySelector(selectors.dialog);
            if (dialog) {
                const style = getComputedStyle(dialog);
                const transform = new DOMMatrixReadOnly(style.transform === 'none' ? undefined : style.transform);
                if (style.opacity === '1' && transform.isIdentity) {
                    resolve();
                    return;
                }
            }
            if (performance.now() >= deadline) reject(new Error('The original dialog did not finish opening.'));
            else requestAnimationFrame(waitForDialog);
        };
        requestAnimationFrame(waitForDialog);
    });
    const nodes = {};
    for (const [name, selector] of Object.entries(selectors)) {
        const node = document.querySelector(selector);
        if (!node) continue;
        const { x, y, width, height } = node.getBoundingClientRect();
        const css = getComputedStyle(node);
        nodes[name] = {
            x, y, width, height,
            scrollHeight: node.scrollHeight,
            clientWidth: node.clientWidth,
            color: css.color,
            background: css.backgroundColor,
            borderColor: css.borderTopColor,
            borderRadius: css.borderRadius,
            fontFamily: css.fontFamily,
            fontSize: css.fontSize,
            lineHeight: css.lineHeight,
            opacity: css.opacity,
            padding: css.padding
        };
    }
    const result = { type: 'poster-assignment', width: innerWidth, height: innerHeight, dpr: devicePixelRatio, nodes };
    window.chrome?.webview?.postMessage(result);
}
