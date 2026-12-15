(() => {
    const form = document.getElementById('admin-login-form');
    if (!form) return;

    const userInput = document.getElementById('admin-user');
    const pwdInput = document.getElementById('admin-password');
    const submitBtn = document.getElementById('admin-submit');
    const statusEl = document.getElementById('admin-login-status');

    function setStatus(message, isError) {
        if (!statusEl) return;
        statusEl.textContent = message || '';
        statusEl.className = 'wm-admin-login-status' + (message ? (isError ? ' is-error' : ' is-info') : '');
    }

    form.addEventListener('submit', async (event) => {
        event.preventDefault();
        const user = (userInput?.value || '').trim();
        const password = pwdInput?.value || '';
        if (!user || !password) {
            setStatus('请输入管理员账号和密码。', true);
            return;
        }

        if (submitBtn) {
            submitBtn.disabled = true;
            submitBtn.textContent = '正在验证…';
        }
        setStatus('正在验证管理员权限…', false);

        try {
            const resp = await fetch('/admin/auth/login', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                credentials: 'same-origin',
                body: JSON.stringify({ user, password })
            });

            if (resp.ok) {
                const data = await resp.json().catch(() => ({}));
                window.location.href = data.redirect || '/admin';
                return;
            }

            const err = await resp.json().catch(() => ({}));
            setStatus(err.message || `登录失败 (${resp.status})`, true);
        } catch {
            setStatus('网络请求失败，请检查服务是否正常运行。', true);
        } finally {
            if (submitBtn) {
                submitBtn.disabled = false;
                submitBtn.textContent = '登录后台';
            }
        }
    });
})();
