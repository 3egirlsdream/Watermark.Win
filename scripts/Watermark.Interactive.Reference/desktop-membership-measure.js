async function measureDesktopMembership(phase) {
    const waitFor = async predicate => {
        const deadline = performance.now() + 6000;
        while (!predicate()) {
            if (performance.now() > deadline) throw new Error('The original membership state was not displayed.');
            await new Promise(requestAnimationFrame);
        }
    };
    await document.fonts.ready;
    await waitFor(() => {
        const dialog = document.querySelector('.m-dialog--active');
        if (!dialog) return false;
        const style = getComputedStyle(dialog);
        return style.opacity === '1' && (style.transform === 'none' || new DOMMatrixReadOnly(style.transform).isIdentity);
    });
    const dialog = document.querySelector('.m-dialog--active');
    const card = dialog.querySelector('.mac-vip-dialog');
    if (phase === 'selected') {
        card.querySelectorAll('.vip-plan')[1].click();
        await waitFor(() => card.querySelector('.vip-plan.active') === card.querySelectorAll('.vip-plan')[1]);
    } else if (phase === 'creating' || phase === 'pending') {
        card.querySelector('.vip-primary-button').click();
        await waitFor(() => phase === 'creating'
            ? card.querySelector('.checkout-placeholder').textContent.includes('正在创建')
            : card.querySelector('.checkout-placeholder.ready'));
    }
    if (phase === 'selected' || phase === 'creating' || phase === 'pending') {
        await new Promise(resolve => setTimeout(resolve, 300));
    }

    const nodes = {};
    const add = (name, node) => {
        if (!node) return;
        const { x, y, width, height } = node.getBoundingClientRect();
        const css = getComputedStyle(node);
        nodes[name] = {
            x, y, width, height, color: css.color, background: css.backgroundColor, borderColor: css.borderTopColor,
            borderRadius: css.borderRadius, padding: css.padding, fontSize: css.fontSize, fontWeight: css.fontWeight,
            lineHeight: css.lineHeight, opacity: css.opacity, shadow: css.boxShadow, disabled: !!node.disabled
        };
    };
    add('dialog', dialog);
    add('card', card);
    for (const [name, selector] of Object.entries({
        header: '.vip-header', eyebrow: '.vip-header .eyebrow', title: '.vip-header h2', description: '.vip-header p',
        close: '.vip-header button', closeIcon: '.vip-header button svg', plans: '.vip-plans', badge: '.vip-plan em',
        planName: '.vip-plan .plan-name', planPrice: '.vip-plan strong', planDescription: '.vip-plan small',
        payment: '.vip-pay-area', checkout: '.checkout-panel', checkoutIcon: '.checkout-placeholder > svg',
        checkoutLabel: '.checkout-placeholder > strong', checkoutHint: '.checkout-placeholder > span',
        spinner: '.checkout-placeholder .m-progress-circular',
        status: '.status-row strong', statusDot: '.status-dot', statusMessage: '.pay-info p', order: '.pay-info dl',
        orderId: '.pay-info dd', actions: '.vip-actions', reopen: '.vip-actions button:first-of-type',
        refresh: '.vip-actions button:nth-of-type(2)', primary: '.vip-primary-button', primaryIcon: '.vip-primary-button svg',
        reopenIcon: '.vip-actions button:first-of-type svg', refreshIcon: '.vip-actions button:nth-of-type(2) svg',
        agreement: '.membership-agreement-notice', agreementLink: '.membership-agreement-notice a'
    })) add(name, card.querySelector(selector));
    for (const [index, plan] of [...card.querySelectorAll('.vip-plan')].entries()) add('plan' + index, plan);
    window.chrome?.webview?.postMessage({ type: 'desktop-membership', width: innerWidth, height: innerHeight, nodes });
}
