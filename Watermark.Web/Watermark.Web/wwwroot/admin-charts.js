// Self-hosted ECharts bridge (Canvas high-DPI renderer for fast interactive charts).
const instances = new Map();
let echartsLoadPromise = null;

function ensureEcharts() {
    if (window.echarts) return Promise.resolve(window.echarts);
    if (!echartsLoadPromise) {
        echartsLoadPromise = new Promise((resolve, reject) => {
            const script = document.createElement('script');
            script.src = '/lib/echarts.min.js';
            script.async = true;
            script.onload = () => resolve(window.echarts);
            script.onerror = (err) => reject(err);
            document.head.appendChild(script);
        });
    }
    return echartsLoadPromise;
}

export async function renderChart(element, optionJson) {
    if (!element) return;
    const echarts = await ensureEcharts();
    let entry = instances.get(element);
    if (!entry) {
        const chart = echarts.init(element, null, {
            renderer: 'canvas',
            devicePixelRatio: Math.min(window.devicePixelRatio || 2, 2)
        });
        const observer = new ResizeObserver(() => {
            if (!chart.isDisposed()) {
                chart.resize();
            }
        });
        observer.observe(element);
        entry = { chart, observer };
        instances.set(element, entry);
    }

    const option = JSON.parse(optionJson);
    entry.chart.setOption(option, { notMerge: true, lazyUpdate: false });
}

export function disposeChart(element) {
    const entry = instances.get(element);
    if (!entry) return;
    entry.observer.disconnect();
    if (!entry.chart.isDisposed()) {
        entry.chart.dispose();
    }
    instances.delete(element);
}
