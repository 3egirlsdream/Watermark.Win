async function measureDesktopAccount() {
    await document.fonts.ready;
    const deadline = performance.now() + 5000;
    let dialog;
    while (performance.now() < deadline) {
        dialog = document.querySelector('.m-dialog--active');
        if (dialog) {
            const style = getComputedStyle(dialog);
            if (style.opacity === '1' && (style.transform === 'none' || new DOMMatrixReadOnly(style.transform).isIdentity)) break;
        }
        await new Promise(requestAnimationFrame);
    }
    const card = dialog?.querySelector('.desktop-account-dialog');
    if (!card) throw new Error('The original account dialog did not open.');

    const nodes = {};
    const add = (name, node) => {
        if (!node) return;
        const { x, y, width, height } = node.getBoundingClientRect();
        const css = getComputedStyle(node);
        nodes[name] = {
            x, y, width, height, color: css.color, background: css.backgroundColor, borderColor: css.borderTopColor,
            borderRadius: css.borderRadius, padding: css.padding, fontSize: css.fontSize, fontWeight: css.fontWeight,
            lineHeight: css.lineHeight, shadow: css.boxShadow
        };
    };
    add('dialog', dialog);
    add('card', card);
    for (const [name, selector] of Object.entries({
        header: 'header', kicker: 'header small', title: 'header h2', description: 'header p',
        symbol: '.account-symbol', symbolIcon: '.account-symbol svg', close: '.close-command',
        closeIcon: '.close-command svg', form: 'form', codeButton: '.code-row button',
        agreement: '.agreement', checkbox: '.agreement input', danger: '.danger-note',
        submit: '.submit-command', footer: 'footer', footerLeft: 'footer button:first-of-type',
        footerRight: 'footer button:nth-of-type(2)', backIcon: 'footer button svg'
    })) add(name, card.querySelector(selector));
    for (const [index, label] of [...card.querySelectorAll('form > label:not(.agreement)')].entries()) {
        add('label' + index, label.firstElementChild);
        add('input' + index, label.querySelector('input'));
    }

    const email = card.querySelector('input[type=email]');
    email.focus({ preventScroll: true });
    add('emailFocused', email);
    email.blur();
    window.chrome?.webview?.postMessage({ type: 'desktop-account', width: innerWidth, height: innerHeight, nodes });
}
