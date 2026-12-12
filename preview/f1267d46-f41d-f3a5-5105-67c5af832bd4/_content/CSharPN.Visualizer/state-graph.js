// Pan and zoom of the state graph canvas, as on the net canvas: drag the background to
// pan, scroll to zoom about the pointer. The view lives here, in the
// SVG's viewBox, so it survives the re-rendering that follows every expansion.

const views = new Map();   // svg id → { x, y, scale, dispose }

function apply(svg, v) {
    const w = svg.clientWidth / v.scale, h = svg.clientHeight / v.scale;
    svg.setAttribute('viewBox', `${v.x} ${v.y} ${w} ${h}`);
}

export function init(svgId, dotNetRef) {
    const svg = document.getElementById(svgId);
    if (!svg) return 1;
    const old = views.get(svgId);
    if (old && old.svg === svg) { apply(svg, old); return old.scale; }
    if (old) old.dispose();

    const v = { svg, x: 0, y: 0, scale: 1, dispose: () => {} };
    let drag = null;          // { px, py, x, y, moved }
    let suppressClick = false;

    function onDown(e) {
        if (e.button !== 0) return;
        drag = { px: e.clientX, py: e.clientY, x: v.x, y: v.y, moved: false };
    }
    function onMove(e) {
        if (!drag) return;
        const dx = e.clientX - drag.px, dy = e.clientY - drag.py;
        if (!drag.moved && Math.hypot(dx, dy) < 4) return;
        if (!drag.moved) { drag.moved = true; svg.classList.add('sg-panning'); }
        v.x = drag.x - dx / v.scale;
        v.y = drag.y - dy / v.scale;
        apply(svg, v);
    }
    function onUp() {
        if (drag && drag.moved) { suppressClick = true; setTimeout(() => suppressClick = false, 0); }
        drag = null;
        svg.classList.remove('sg-panning');
    }
    // A drag that ends on a node must not count as a click on it.
    function onClick(e) {
        if (suppressClick) { e.stopPropagation(); e.preventDefault(); }
    }
    let wheelTimer = null;
    function onWheel(e) {
        e.preventDefault();
        const r = svg.getBoundingClientRect();
        zoomAt(v, svg, Math.exp(-e.deltaY * 0.0015), e.clientX - r.left, e.clientY - r.top);
        clearTimeout(wheelTimer);
        wheelTimer = setTimeout(() => dotNetRef?.invokeMethodAsync('OnScaleChanged', v.scale).catch(() => {}), 150);
    }
    const resize = new ResizeObserver(() => apply(svg, v));

    svg.addEventListener('pointerdown', onDown);
    window.addEventListener('pointermove', onMove);
    window.addEventListener('pointerup', onUp);
    svg.addEventListener('click', onClick, true);
    svg.addEventListener('wheel', onWheel, { passive: false });
    resize.observe(svg);
    v.dispose = () => {
        clearTimeout(wheelTimer);
        svg.removeEventListener('pointerdown', onDown);
        window.removeEventListener('pointermove', onMove);
        window.removeEventListener('pointerup', onUp);
        svg.removeEventListener('click', onClick, true);
        svg.removeEventListener('wheel', onWheel);
        resize.disconnect();
    };
    views.set(svgId, v);
    apply(svg, v);
    return v.scale;
}

function zoomAt(v, svg, factor, sx, sy) {
    const scale = Math.min(4, Math.max(0.2, v.scale * factor));
    // Keep the point under (sx, sy) where it is.
    v.x += sx / v.scale - sx / scale;
    v.y += sy / v.scale - sy / scale;
    v.scale = scale;
    apply(svg, v);
}

/** Zooms about the centre of the canvas; returns the new scale. */
export function zoom(svgId, factor) {
    const v = views.get(svgId);
    if (!v) return 1;
    zoomAt(v, v.svg, factor, v.svg.clientWidth / 2, v.svg.clientHeight / 2);
    return v.scale;
}

/** Back to natural size with the top-left corner of the drawing in view. */
export function reset(svgId) {
    const v = views.get(svgId);
    if (!v) return 1;
    v.x = 0; v.y = 0; v.scale = 1;
    apply(v.svg, v);
    return 1;
}

/** Moves the view by (dx, dy) in drawing units: used to keep a node where it was when the layout changes. */
export function panBy(svgId, dx, dy) {
    const v = views.get(svgId);
    if (!v) return;
    v.x += dx; v.y += dy;
    apply(v.svg, v);
}

export function scaleOf(svgId) {
    return views.get(svgId)?.scale ?? 1;
}

export function dispose(svgId) {
    const v = views.get(svgId);
    if (v) { v.dispose(); views.delete(svgId); }
}
