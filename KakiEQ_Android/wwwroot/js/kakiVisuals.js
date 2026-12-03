window.kakiVisuals = (function () {
    const eqSmoothedSpectrum = new Float32Array(36);
    const nowSmoothedSpectrum = new Float32Array(36);
    let constState = {
        canvas: null,
        dotNetRef: null,
        nodes: [],
        routePaths: [],
        hoveredFile: null,
        isDragging: false,
        pointerX: 0,
        pointerY: 0,
        handlersAttached: false
    };

    function renderSpectrum(canvasId, rawBands) {
        const canvas = document.getElementById(canvasId);
        if (!canvas) return;
        const dpr = Math.min(window.devicePixelRatio || 1, 2);
        const w = canvas.clientWidth || 320;
        const h = canvas.clientHeight || 48;
        if (canvas.width !== Math.round(w * dpr) || canvas.height !== Math.round(h * dpr)) {
            canvas.width = Math.round(w * dpr);
            canvas.height = Math.round(h * dpr);
        }

        const ctx = canvas.getContext('2d');
        if (!ctx) return;
        ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
        ctx.clearRect(0, 0, w, h);

        if (!rawBands || rawBands.length === 0) return;

        const n = Math.min(36, rawBands.length);
        const gap = Math.max(2, w * 0.008);
        const barW = Math.max(2, (w - gap * (n - 1)) / n);

        const grad = ctx.createLinearGradient(0, h, 0, 0);
        grad.addColorStop(0, 'rgba(187, 134, 252, 0.35)');
        grad.addColorStop(0.65, 'rgba(187, 134, 252, 0.85)');
        grad.addColorStop(1, 'rgba(3, 218, 198, 0.95)');
        ctx.fillStyle = grad;

        for (let i = 0; i < n; i++) {
            const target = Math.max(0, Math.min(1, rawBands[i] || 0));
            nowSmoothedSpectrum[i] = target > nowSmoothedSpectrum[i]
                ? nowSmoothedSpectrum[i] * 0.35 + target * 0.65
                : nowSmoothedSpectrum[i] * 0.82 + target * 0.18;

            const barH = Math.max(2.5, nowSmoothedSpectrum[i] * (h - 4));
            const x = i * (barW + gap);
            const y = h - barH;
            ctx.beginPath();
            ctx.roundRect(x, y, barW, barH, [3, 3, 0, 0]);
            ctx.fill();
        }
    }

    function renderEqCanvas(canvasId, gains, rawBands, isEnabled) {
        const canvas = document.getElementById(canvasId);
        if (!canvas) return;
        const dpr = Math.min(window.devicePixelRatio || 1, 2);
        const w = canvas.clientWidth || 500;
        const h = canvas.clientHeight || 110;
        if (canvas.width !== Math.round(w * dpr) || canvas.height !== Math.round(h * dpr)) {
            canvas.width = Math.round(w * dpr);
            canvas.height = Math.round(h * dpr);
        }

        const ctx = canvas.getContext('2d');
        if (!ctx) return;
        ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
        ctx.clearRect(0, 0, w, h);

        // 1. Subtle 32-band FFT spectrum behind EQ curve
        if (rawBands && rawBands.length > 0) {
            const n = Math.min(32, rawBands.length);
            const barW = w / n;
            ctx.fillStyle = isEnabled ? 'rgba(3, 218, 198, 0.17)' : 'rgba(140, 140, 160, 0.10)';
            for (let i = 0; i < n; i++) {
                const v = Math.max(0, Math.min(1, rawBands[i] || 0));
                eqSmoothedSpectrum[i] = v > eqSmoothedSpectrum[i]
                    ? eqSmoothedSpectrum[i] * 0.4 + v * 0.6
                    : eqSmoothedSpectrum[i] * 0.85 + v * 0.15;
                const bh = eqSmoothedSpectrum[i] * (h * 0.78);
                ctx.fillRect(i * barW + 1, h - bh, Math.max(1, barW - 2), bh);
            }
        }

        // 2. Grid lines
        ctx.strokeStyle = 'rgba(255,255,255,0.07)';
        ctx.lineWidth = 1;
        [0.25, 0.5, 0.75].forEach(frac => {
            ctx.beginPath();
            ctx.setLineDash(frac === 0.5 ? [4, 4] : []);
            ctx.moveTo(0, h * frac);
            ctx.lineTo(w, h * frac);
            ctx.stroke();
        });
        ctx.setLineDash([]);

        if (!gains || gains.length < 2) return;

        // 3. Smooth response curve spline
        const pts = gains.map((g, idx) => ({
            x: (idx / (gains.length - 1)) * w,
            y: h * 0.5 - ((isEnabled ? g : 0) / 15.0) * (h * 0.42)
        }));

        ctx.beginPath();
        ctx.moveTo(pts[0].x, pts[0].y);
        for (let i = 0; i < pts.length - 1; i++) {
            const xm = (pts[i].x + pts[i + 1].x) * 0.5;
            const ym = (pts[i].y + pts[i + 1].y) * 0.5;
            ctx.quadraticCurveTo(pts[i].x, pts[i].y, xm, ym);
        }
        ctx.lineTo(pts[pts.length - 1].x, pts[pts.length - 1].y);

        ctx.strokeStyle = isEnabled ? '#BB86FC' : '#777788';
        ctx.lineWidth = 2.6;
        ctx.stroke();

        // Gradient fill under curve
        ctx.lineTo(w, h);
        ctx.lineTo(0, h);
        ctx.closePath();
        const gFill = ctx.createLinearGradient(0, 0, 0, h);
        gFill.addColorStop(0, isEnabled ? 'rgba(187,134,252,0.34)' : 'rgba(120,120,140,0.12)');
        gFill.addColorStop(1, 'rgba(187,134,252,0.0)');
        ctx.fillStyle = gFill;
        ctx.fill();

        // Band dots
        ctx.fillStyle = isEnabled ? '#03DAC6' : '#888899';
        pts.forEach(p => {
            ctx.beginPath();
            ctx.arc(p.x, p.y, 3.2, 0, Math.PI * 2);
            ctx.fill();
        });
    }

    function camelotColor(hour) {
        const map = {
            1: '#26D0CE', 2: '#38EF7D', 3: '#A8E063', 4: '#DCE35B',
            5: '#F7B733', 6: '#FC4A1A', 7: '#FF4B72', 8: '#EE4290',
            9: '#B56DFF', 10: '#8E78FF', 11: '#4FACFE', 12: '#00C9FF'
        };
        return map[hour] || '#BB86FC';
    }

    function isCompatible(a, b) {
        if (!a || !b) return false;
        if (a.camelotNumber === b.camelotNumber) return true;
        const diff = (b.camelotNumber - a.camelotNumber + 12) % 12;
        if (a.camelotLetter === b.camelotLetter && (diff === 1 || diff === 11 || diff === 2)) return true;
        return Math.abs(b.bpm - a.bpm) / Math.max(60, a.bpm) <= 0.05;
    }

    function findClosestStar(px, py, w, h, maxDistPx) {
        let best = null;
        let bestD2 = maxDistPx * maxDistPx;
        for (const node of constState.nodes) {
            const x = node.normX * w;
            const y = node.normY * h;
            const dx = px - x;
            const dy = py - y;
            const d2 = dx * dx + dy * dy;
            if (d2 <= bestD2) {
                bestD2 = d2;
                best = node;
            }
        }
        return best;
    }

    function attachConstellationEvents(canvas) {
        if (constState.handlersAttached && constState.canvas === canvas) return;
        constState.canvas = canvas;
        constState.handlersAttached = true;

        const getPos = (e) => {
            const rect = canvas.getBoundingClientRect();
            return { x: e.clientX - rect.left, y: e.clientY - rect.top, w: rect.width, h: rect.height };
        };

        canvas.addEventListener('pointerdown', (e) => {
            const pos = getPos(e);
            const hit = findClosestStar(pos.x, pos.y, pos.w, pos.h, 24);
            constState.isDragging = true;
            constState.pointerX = pos.x;
            constState.pointerY = pos.y;
            if (hit) {
                constState.hoveredFile = hit.filePath;
                if (constState.dotNetRef) {
                    constState.dotNetRef.invokeMethodAsync('OnConstellationStarSelected', hit.filePath);
                }
            }
            drawConstellationInternal();
        });

        canvas.addEventListener('pointermove', (e) => {
            const pos = getPos(e);
            constState.pointerX = pos.x;
            constState.pointerY = pos.y;
            const hit = findClosestStar(pos.x, pos.y, pos.w, pos.h, 22);
            const nextHover = hit ? hit.filePath : null;

            if (constState.isDragging && hit && !constState.routePaths.includes(hit.filePath)) {
                constState.routePaths.push(hit.filePath);
                if (constState.dotNetRef) {
                    constState.dotNetRef.invokeMethodAsync('OnConstellationDragAddStar', hit.filePath);
                }
            }

            if (nextHover !== constState.hoveredFile) {
                constState.hoveredFile = nextHover;
                if (constState.dotNetRef && hit) {
                    constState.dotNetRef.invokeMethodAsync('OnConstellationHoverStar', hit.filePath);
                }
            }
            drawConstellationInternal();
        });

        window.addEventListener('pointerup', () => {
            if (constState.isDragging) {
                constState.isDragging = false;
                drawConstellationInternal();
            }
        });
    }

    function updateConstellation(canvasId, dotNetRef, nodes, routePaths) {
        const canvas = document.getElementById(canvasId);
        if (!canvas) return;
        constState.dotNetRef = dotNetRef;
        constState.nodes = nodes || [];
        constState.routePaths = routePaths || [];
        attachConstellationEvents(canvas);
        drawConstellationInternal();
    }

    function drawConstellationInternal() {
        const canvas = constState.canvas;
        if (!canvas) return;
        const dpr = Math.min(window.devicePixelRatio || 1, 2);
        const w = canvas.clientWidth || 340;
        const h = canvas.clientHeight || 340;
        if (w < 60 || h < 60) return;

        if (canvas.width !== Math.round(w * dpr) || canvas.height !== Math.round(h * dpr)) {
            canvas.width = Math.round(w * dpr);
            canvas.height = Math.round(h * dpr);
        }

        const ctx = canvas.getContext('2d');
        if (!ctx) return;
        ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
        ctx.clearRect(0, 0, w, h);

        const cx = w * 0.50;
        const cy = h * 0.50;
        const maxR = Math.max(40, Math.min(w, h) * 0.415);
        const minR = maxR * 0.20;

        // 1. BPM guide rings
        const bpmGuides = [80, 100, 120, 140, 160];
        bpmGuides.forEach(bpm => {
            const t = Math.max(0, Math.min(1, (bpm - 68) / (172 - 68)));
            const r = minR + t * (maxR - minR);
            ctx.beginPath();
            ctx.arc(cx, cy, r, 0, Math.PI * 2);
            ctx.strokeStyle = bpm === 120 ? 'rgba(187, 134, 252, 0.26)' : 'rgba(255, 255, 255, 0.08)';
            ctx.lineWidth = bpm === 120 ? 1.2 : 0.85;
            ctx.stroke();

            ctx.fillStyle = 'rgba(255, 255, 255, 0.34)';
            ctx.font = '10px sans-serif';
            ctx.fillText(String(bpm), cx + 4, cy - r - 3);
        });

        // 2. 12 Camelot spokes + perimeter hour markers
        for (let hour = 1; hour <= 12; hour++) {
            const ang = ((hour % 12) * 30 - 90) * Math.PI / 180;
            const col = camelotColor(hour);
            ctx.beginPath();
            ctx.moveTo(cx + Math.cos(ang) * (minR * 0.65), cy + Math.sin(ang) * (minR * 0.65));
            ctx.lineTo(cx + Math.cos(ang) * maxR, cy + Math.sin(ang) * maxR);
            ctx.strokeStyle = col + '28';
            ctx.lineWidth = 1;
            ctx.stroke();

            const lx = cx + Math.cos(ang) * (maxR + 13);
            const ly = cy + Math.sin(ang) * (maxR + 13) + 4;
            ctx.fillStyle = col;
            ctx.font = 'bold 11px sans-serif';
            ctx.textAlign = 'center';
            ctx.fillText(String(hour), lx, ly);
        }
        ctx.textAlign = 'left';

        const nodeByPath = new Map();
        constState.nodes.forEach(n => nodeByPath.set(n.filePath, n));

        const currentNode = constState.nodes.find(n => n.isCurrent) || null;
        const tailPath = constState.routePaths.length > 0 ? constState.routePaths[constState.routePaths.length - 1] : null;
        const anchorNode = (constState.hoveredFile && nodeByPath.get(constState.hoveredFile))
            || (tailPath && nodeByPath.get(tailPath))
            || currentNode;

        // 3. Harmonic compatibility rays from anchor node
        if (anchorNode) {
            const ax = anchorNode.normX * w;
            const ay = anchorNode.normY * h;
            let count = 0;
            for (const target of constState.nodes) {
                if (count >= 24) break;
                if (target.filePath === anchorNode.filePath) continue;
                if (!isCompatible(anchorNode, target)) continue;
                count++;
                ctx.beginPath();
                ctx.moveTo(ax, ay);
                ctx.lineTo(target.normX * w, target.normY * h);
                ctx.strokeStyle = 'rgba(208, 188, 255, 0.24)';
                ctx.lineWidth = 1;
                ctx.stroke();
            }
        }

        // 4. DJ Route Polyline
        const routeNodes = [];
        if (currentNode && constState.routePaths.length > 0 && currentNode.filePath !== constState.routePaths[0]) {
            routeNodes.push(currentNode);
        }
        for (const fp of constState.routePaths) {
            const found = nodeByPath.get(fp);
            if (found) routeNodes.push(found);
        }

        if (routeNodes.length >= 2) {
            ctx.beginPath();
            routeNodes.forEach((rn, idx) => {
                const px = rn.normX * w;
                const py = rn.normY * h;
                if (idx === 0) ctx.moveTo(px, py);
                else ctx.lineTo(px, py);
            });
            ctx.strokeStyle = '#03DAC6';
            ctx.lineWidth = 2.6;
            ctx.lineJoin = 'round';
            ctx.stroke();
        }

        if (constState.isDragging && routeNodes.length >= 1) {
            const tail = routeNodes[routeNodes.length - 1];
            ctx.beginPath();
            ctx.setLineDash([4, 4]);
            ctx.moveTo(tail.normX * w, tail.normY * h);
            ctx.lineTo(constState.pointerX, constState.pointerY);
            ctx.strokeStyle = 'rgba(3, 218, 198, 0.65)';
            ctx.lineWidth = 1.8;
            ctx.stroke();
            ctx.setLineDash([]);
        }

        // 5. Current track glowing halo & all stars
        if (currentNode) {
            const gx = currentNode.normX * w;
            const gy = currentNode.normY * h;
            const haloR = currentNode.radius + 9;
            ctx.beginPath();
            ctx.arc(gx, gy, haloR, 0, Math.PI * 2);
            ctx.fillStyle = 'rgba(187, 134, 252, 0.20)';
            ctx.fill();
            ctx.strokeStyle = 'rgba(255, 255, 255, 0.85)';
            ctx.lineWidth = 1.5;
            ctx.stroke();
        }

        for (const node of constState.nodes) {
            const sx = node.normX * w;
            const sy = node.normY * h;
            const stepIdx = constState.routePaths.indexOf(node.filePath);
            const inRoute = stepIdx >= 0;
            const isHovered = node.filePath === constState.hoveredFile;
            const r = node.radius + (node.isCurrent ? 3.2 : (isHovered ? 2.5 : (inRoute ? 1.8 : 0)));

            ctx.beginPath();
            ctx.arc(sx, sy, r, 0, Math.PI * 2);
            ctx.fillStyle = node.fillHex || '#BB86FC';
            ctx.fill();
            ctx.strokeStyle = (isHovered || node.isCurrent) ? '#FFFFFF' : (inRoute ? '#03DAC6' : 'rgba(255,255,255,0.45)');
            ctx.lineWidth = (isHovered || node.isCurrent || inRoute) ? 2.0 : 0.9;
            ctx.stroke();

            if (inRoute) {
                const bx = sx + r + 5;
                const by = sy - r - 2;
                ctx.beginPath();
                ctx.roundRect(bx - 6, by - 7, 13, 14, 6);
                ctx.fillStyle = '#0D2828';
                ctx.fill();
                ctx.strokeStyle = '#03DAC6';
                ctx.lineWidth = 1;
                ctx.stroke();

                ctx.fillStyle = '#03DAC6';
                ctx.font = 'bold 9.5px sans-serif';
                ctx.textAlign = 'center';
                ctx.fillText(String(stepIdx + 1), bx + 0.5, by + 3);
                ctx.textAlign = 'left';
            }
        }
    }

    const observers = new Map();

    function observeInfiniteScroll(sentinelId, dotNetRef) {
        disconnectObserver(sentinelId);
        const el = document.getElementById(sentinelId);
        if (!el || !dotNetRef || typeof IntersectionObserver === 'undefined') return;

        const rootEl = document.querySelector('.kaki-main-content') || null;
        const obs = new IntersectionObserver((entries) => {
            for (const entry of entries) {
                if (entry.isIntersecting) {
                    try { dotNetRef.invokeMethodAsync('LoadMoreItems'); } catch { }
                }
            }
        }, { root: rootEl, rootMargin: '320px 0px' });

        obs.observe(el);
        observers.set(sentinelId, obs);
    }

    function disconnectObserver(sentinelId) {
        const prev = observers.get(sentinelId);
        if (prev) {
            try { prev.disconnect(); } catch { }
            observers.delete(sentinelId);
        }
    }

    return {
        renderSpectrum,
        renderEqCanvas,
        updateConstellation,
        observeInfiniteScroll,
        disconnectObserver
    };
})();
