/* ==========================================================================
   homepage.js — 轻影 Litograph 官网交互与客户端版本拉取
   ========================================================================== */
(function () {
    var apiBase = window.__LITOGRAPH_RELEASE_API__
        || (["127.0.0.1", "localhost"].includes(window.location.hostname)
            ? "http://127.0.0.1:4396"
            : "http://thankful.top:4396");

    var toastTimer = null;

    function showToast(text) {
        var toast = document.getElementById("wm-toast");
        if (!toast) return;
        toast.textContent = text;
        toast.hidden = false;
        if (toastTimer) clearTimeout(toastTimer);
        toastTimer = setTimeout(function () {
            toast.hidden = true;
        }, 2600);
    }

    function initHeroTabs() {
        var tabs = Array.from(document.querySelectorAll("[data-hero-tab]"));
        var img = document.getElementById("hero-stage-img");
        var caption = document.getElementById("hero-stage-caption");
        var zoomBtn = img ? img.closest(".wm-zoom-trigger") : null;
        if (!tabs.length || !img) return;

        tabs.forEach(function (tab) {
            if (tab.dataset.bound === "1") return;
            tab.dataset.bound = "1";
            tab.addEventListener("click", function () {
                var src = tab.dataset.heroSrc;
                var alt = tab.dataset.heroAlt || "";
                var cap = tab.dataset.heroCaption || "";
                if (!src) return;

                tabs.forEach(function (t) {
                    var active = t === tab;
                    t.classList.toggle("is-active", active);
                    t.setAttribute("aria-selected", active ? "true" : "false");
                });

                img.classList.add("is-swapping");
                setTimeout(function () {
                    img.src = src;
                    img.alt = alt;
                    if (caption) caption.textContent = cap;
                    if (zoomBtn) {
                        zoomBtn.dataset.lightboxSrc = src;
                        zoomBtn.dataset.lightboxCaption = cap;
                    }
                    img.classList.remove("is-swapping");
                }, 110);
            });
        });
    }

    function initSubTabs() {
        var buttons = Array.from(document.querySelectorAll("[data-swap-target]"));
        buttons.forEach(function (btn) {
            if (btn.dataset.bound === "1") return;
            btn.dataset.bound = "1";
            btn.addEventListener("click", function () {
                var targetId = btn.dataset.swapTarget;
                var img = targetId ? document.getElementById(targetId) : null;
                if (!img) return;

                var group = btn.parentElement;
                if (group) {
                    Array.from(group.querySelectorAll("[data-swap-target]")).forEach(function (sibling) {
                        var active = sibling === btn;
                        sibling.classList.toggle("is-active", active);
                        sibling.setAttribute("aria-selected", active ? "true" : "false");
                    });
                }

                var src = btn.dataset.swapSrc;
                var cap = btn.dataset.swapCaption || "";
                var captionEl = document.getElementById(targetId + "-caption");
                var zoomBtn = img.closest(".wm-zoom-trigger");

                img.classList.add("is-swapping");
                setTimeout(function () {
                    if (src) img.src = src;
                    if (captionEl) captionEl.textContent = cap;
                    if (zoomBtn) {
                        if (src) zoomBtn.dataset.lightboxSrc = src;
                        zoomBtn.dataset.lightboxCaption = cap;
                    }
                    img.classList.remove("is-swapping");
                }, 110);
            });
        });
    }

    function initLightbox() {
        var modal = document.getElementById("wm-lightbox");
        var img = document.getElementById("wm-lightbox-img");
        var caption = document.getElementById("wm-lightbox-caption");
        if (!modal || !img) return;

        function openLightbox(src, cap) {
            img.src = src;
            img.alt = cap || "";
            if (caption) caption.textContent = cap || "";
            modal.hidden = false;
            document.body.style.overflow = "hidden";
        }

        function closeLightbox() {
            modal.hidden = true;
            document.body.style.overflow = "";
        }

        document.querySelectorAll(".wm-zoom-trigger").forEach(function (trigger) {
            if (trigger.dataset.lbBound === "1") return;
            trigger.dataset.lbBound = "1";
            trigger.addEventListener("click", function () {
                var src = trigger.dataset.lightboxSrc || (trigger.querySelector("img") && trigger.querySelector("img").src);
                var cap = trigger.dataset.lightboxCaption || "";
                if (src) openLightbox(src, cap);
            });
        });

        modal.querySelectorAll("[data-lightbox-close]").forEach(function (el) {
            if (el.dataset.bound === "1") return;
            el.dataset.bound = "1";
            el.addEventListener("click", closeLightbox);
        });

        if (!window.__wmLightboxEscBound) {
            window.__wmLightboxEscBound = true;
            document.addEventListener("keydown", function (e) {
                if (e.key === "Escape" && !modal.hidden) closeLightbox();
            });
        }
    }

    function initHeaderAndDrawer() {
        var header = document.getElementById("site-header");
        var toggle = document.getElementById("mobile-menu-toggle");
        var drawer = document.getElementById("mobile-drawer");

        if (header && !window.__wmHeaderScrollBound) {
            window.__wmHeaderScrollBound = true;
            var onScroll = function () {
                header.classList.toggle("is-scrolled", window.scrollY > 12);
            };
            window.addEventListener("scroll", onScroll, { passive: true });
            onScroll();
        }

        if (toggle && drawer && toggle.dataset.bound !== "1") {
            toggle.dataset.bound = "1";
            toggle.addEventListener("click", function () {
                var willOpen = drawer.hidden;
                drawer.hidden = !willOpen;
                toggle.setAttribute("aria-expanded", willOpen ? "true" : "false");
            });
            drawer.querySelectorAll("a").forEach(function (link) {
                link.addEventListener("click", function () {
                    drawer.hidden = true;
                    toggle.setAttribute("aria-expanded", "false");
                });
            });
        }
    }

    function initCopyButtons() {
        document.querySelectorAll("[data-copy-text]").forEach(function (btn) {
            if (btn.dataset.bound === "1") return;
            btn.dataset.bound = "1";
            btn.addEventListener("click", async function () {
                var text = btn.dataset.copyText || "";
                try {
                    await navigator.clipboard.writeText(text);
                    showToast("已复制交流群号：" + text);
                } catch (_) {
                    showToast("交流群号：" + text);
                }
            });
        });
    }

    function initReveal() {
        var items = Array.from(document.querySelectorAll("[data-reveal]"));
        if (!items.length) return;
        if (!("IntersectionObserver" in window)) {
            items.forEach(function (el) { el.classList.add("is-visible"); });
            return;
        }
        document.documentElement.classList.add("wm-js-ready");
        var observer = new IntersectionObserver(function (entries) {
            entries.forEach(function (entry) {
                if (entry.isIntersecting) {
                    entry.target.classList.add("is-visible");
                    observer.unobserve(entry.target);
                }
            });
        }, { threshold: 0.08, rootMargin: "0px 0px -30px 0px" });

        items.forEach(function (el) {
            var rect = el.getBoundingClientRect();
            if (rect.top < window.innerHeight * 0.95) {
                el.classList.add("is-visible");
            } else {
                observer.observe(el);
            }
        });
    }

    async function refreshReleaseLinks() {
        var links = Array.from(document.querySelectorAll("[data-release-client]"));
        if (!links.length) return;

        var clients = Array.from(new Set(links.map(function (link) {
            return link.dataset.releaseClient;
        }).filter(Boolean)));

        await Promise.all(clients.map(async function (client) {
            try {
                var response = await fetch(
                    apiBase + "/api/CloudSync/GetVersion?Client=" + encodeURIComponent(client),
                    { cache: "no-store" });
                if (!response.ok) return;

                var payload = await response.json();
                var path = payload && payload.success && payload.data && payload.data.PATH;
                if (!path) return;

                var downloadUrl = new URL(path, window.location.href);
                if (downloadUrl.protocol !== "http:" && downloadUrl.protocol !== "https:") return;

                links.filter(function (link) {
                    return link.dataset.releaseClient === client;
                }).forEach(function (link) {
                    link.href = downloadUrl.href;
                });
            } catch (error) {
                console.debug("Latest release lookup failed", client, error);
            }
        }));
    }

    function boot() {
        initHeroTabs();
        initSubTabs();
        initLightbox();
        initHeaderAndDrawer();
        initCopyButtons();
        initReveal();
        void refreshReleaseLinks();
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", boot, { once: true });
    } else {
        boot();
    }

    if (window.Blazor && typeof window.Blazor.addEventListener === "function") {
        window.Blazor.addEventListener("enhancedload", boot);
    }
}());
