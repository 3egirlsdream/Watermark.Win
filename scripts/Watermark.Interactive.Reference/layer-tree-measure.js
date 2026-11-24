window.captureOriginalLayerTree = function () {
    const tree = document.querySelector('.mac-layer-tree');
    const trace = { devicePixelRatio, states: [] };
    let previous;
    let write = Promise.resolve();

    function bounds(element) {
        const {x, y, width, height} = element.getBoundingClientRect();
        return {x, y, width, height};
    }

    function sample() {
        const nodes = Array.from(tree.querySelectorAll('[data-layer-control-id]'), element => {
            const row = element.querySelector('.layer-row');
            const style = getComputedStyle(row);
            return { id: element.dataset.layerControlId, parent: element.dataset.layerParentId,
                index: Number(element.dataset.layerIndex), bounds: bounds(row), background: style.backgroundColor,
                shadow: style.boxShadow, grip: bounds(element.querySelector('.drag-handle')),
                target: Array.from(element.classList).find(name => name.startsWith('pointer-drop-')) ?? null };
        });
        const slots = Array.from(tree.querySelectorAll('[data-layer-drop-slot]'), element => {
            const line = element.firstElementChild;
            return { parent: element.dataset.layerParentId, index: Number(element.dataset.layerIndex),
                bounds: bounds(element), line: bounds(line), color: getComputedStyle(line).backgroundColor };
        });
        const data = { dragging: tree.classList.contains('pointer-dragging'), nodes, slots };
        const key = JSON.stringify(data);
        if (key === previous) return;
        previous = key;
        trace.states.push(data);
        const body = JSON.stringify(trace);
        write = write.then(() => fetch('/layer-tree-measure', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body }));
    }

    new MutationObserver(sample).observe(tree, { subtree: true, childList: true, attributes: true, attributeFilter: ['class', 'data-layer-parent-id', 'data-layer-index'] });
    document.fonts.ready.then(sample);
};
