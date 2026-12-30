'use strict';
// Dibuja cada widget como SVG (solo lo que admite SVG Tiny 1.2). Funciones puras: datos → texto.

const C = {
    bg: 'rgb(15,15,20)', track: 'rgb(38,38,48)', text: 'rgb(243,243,246)', muted: 'rgb(150,154,168)',
    good: 'rgb(61,255,162)', warn: 'rgb(255,179,0)', hot: 'rgb(255,70,90)', info: 'rgb(79,195,255)',
};

// Límites de color por defecto. El punto caliente va más alto: en esta zona es normal pasar de 80 °C jugando.
const LIMITS = {
    cpu: { warn: 65, hot: 85 },
    gpu: { warn: 65, hot: 85 },
    hotspot: { warn: 85, hot: 100 },
    liquid: { warn: 40, hot: 50 },
    disk: { warn: 60, hot: 75 },
};

const has = v => typeof v === 'number' && Number.isFinite(v);
const int = v => (has(v) ? String(Math.round(v)) : '—');
const dec = v => (has(v) ? (Math.round(v * 10) / 10).toFixed(1).replace('.', ',') : '—');
const esc = s => String(s).replace(/[&<>"']/g, c => `&#${c.charCodeAt(0)};`);
const cut = (s, n) => (s.length > n ? s.slice(0, n - 1).trimEnd() + '…' : s);
const join = (...parts) => parts.filter(Boolean).join(' · ');

const text = (x, y, size, fill, value, { anchor = 'middle', bold = false } = {}) =>
    `<text x="${x}" y="${y}" font-family="Segoe UI" font-size="${size}" font-weight="${bold ? 'bold' : 'normal'}" fill="${fill}" text-anchor="${anchor}">${esc(value)}</text>`;
const rect = (x, y, w, h, fill, r = 0) => `<rect x="${x}" y="${y}" width="${w}" height="${h}"${r ? ` rx="${r}" ry="${r}"` : ''} fill="${fill}"/>`;
const bar = (x, y, w, h, percent, fill) => {
    if (!has(percent)) return '';
    const p = Math.max(0, Math.min(100, percent));
    const width = Math.round((w * p) / 100);
    return rect(x, y, w, h, C.track, h / 2) + (width >= h ? rect(x, y, width, h, fill, h / 2) : '');
};
const svg = (body, bg = C.bg) =>
    `<svg xmlns="http://www.w3.org/2000/svg" width="144" height="144" viewBox="0 0 144 144">${rect(0, 0, 144, 144, bg)}${body}</svg>`;

/** Límites del botón: los que haya puesto el usuario o los de fábrica. */
function limits(kind, settings = {}) {
    const d = LIMITS[kind];
    const n = (v, def) => (v !== '' && v != null && has(Number(v)) && Number(v) > 0 ? Number(v) : def);
    return { warn: n(settings.warn, d.warn), hot: n(settings.hot, d.hot) };
}

function heat(value, { warn, hot }) {
    if (!has(value)) return C.muted;
    return value >= hot ? C.hot : value >= warn ? C.warn : C.good;
}

/** Número grande con etiqueta arriba, detalle debajo y barra. */
function tile({ label, value, color, sub = '', percent, barColor }) {
    const size = value.length <= 3 ? 60 : value.length === 4 ? 50 : 40;
    return svg(
        text(72, 29, label.length > 9 ? 17 : 21, C.muted, label, { bold: true }) +
        text(72, 87, size, color, value, { bold: true }) +
        (sub ? text(72, 115, sub.length > 12 ? 18 : 20, C.text, sub) : '') +
        bar(14, 126, 116, 8, percent, barColor ?? color));
}

/** Aviso a dos líneas cuando no hay datos. */
function notice(label, line1, line2) {
    return svg(
        text(72, 29, label.length > 9 ? 17 : 21, C.muted, label, { bold: true }) +
        text(72, 78, 21, C.muted, line1) + text(72, 104, 21, C.muted, line2));
}

/** «WD_BLACK SN850X 1000GB» → «SN850X». */
function diskName(name) {
    const parts = String(name).split(/[\s_]+/).filter(p => p && !/^\d+([.,]\d+)?(GB|TB)$/i.test(p));
    return cut([...parts].reverse().find(p => /\d/.test(p)) ?? parts[parts.length - 1] ?? 'Disco', 8);
}

const deg = v => (has(v) ? `${Math.round(v)}°` : '—');
const pct = v => (has(v) ? `${Math.round(v)} %` : '');
const watts = v => (has(v) ? `${Math.round(v)} W` : '');
const rpm = v => (has(v) ? `${Math.round(v)} rpm` : '');
const diskLabel = s => cut(String(s?.label ?? '').trim().toUpperCase() || LABELS.disk, 11);
const average = list => (list?.length ? list.reduce((a, b) => a + b, 0) / list.length : undefined);

const LABELS = {
    cpu: 'CPU', gpu: 'GPU', liquid: 'LÍQUIDO', hotspot: 'PTO. CALIENTE', fps: 'FPS', cpuload: 'USO CPU',
    gpuload: 'USO GPU', ram: 'RAM', disks: 'DISCOS', disk: 'DISCO', fans: 'VENTILADORES',
};

const WIDGETS = {
    cpu: (d, s) => tile({
        label: LABELS.cpu, value: deg(d.cpu?.temp), color: heat(d.cpu?.temp, limits('cpu', s)),
        sub: join(pct(d.cpu?.load), watts(d.cpu?.power)), percent: d.cpu?.load, barColor: C.info,
    }),
    gpu: (d, s) => tile({
        label: LABELS.gpu, value: deg(d.gpu?.temp), color: heat(d.gpu?.temp, limits('gpu', s)),
        sub: join(pct(d.gpu?.load), watts(d.gpu?.power)), percent: d.gpu?.load, barColor: C.info,
    }),
    hotspot: (d, s) => tile({
        label: LABELS.hotspot, value: deg(d.gpu?.hotSpot), color: heat(d.gpu?.hotSpot, limits('hotspot', s)),
        sub: has(d.gpu?.temp) ? `Borde ${deg(d.gpu.temp)}` : '',
        percent: has(d.gpu?.hotSpot) ? (d.gpu.hotSpot / 110) * 100 : undefined,
    }),
    liquid: (d, s) => tile({
        label: LABELS.liquid, value: deg(d.liquid?.temp), color: heat(d.liquid?.temp, limits('liquid', s)),
        sub: rpm(average(d.liquid?.radiatorFans)) || rpm(d.liquid?.pump),
        percent: has(d.liquid?.temp) ? ((d.liquid.temp - 20) / 40) * 100 : undefined,
    }),
    fps: d => {
        const f = d.fps;
        if (!f) return tile({ label: LABELS.fps, value: '—', color: C.muted, sub: 'Sin juego' });
        return tile({
            label: LABELS.fps, value: int(f.value), color: f.value >= 60 ? C.good : f.value >= 30 ? C.warn : C.hot,
            sub: has(f.low1) ? `1 % low ${int(f.low1)}` : cut(f.game ?? '', 13),
        });
    },
    cpuload: d => tile({ label: LABELS.cpuload, value: has(d.cpu?.load) ? `${int(d.cpu.load)}%` : '—', color: C.text, sub: watts(d.cpu?.power), percent: d.cpu?.load, barColor: C.info }),
    gpuload: d => tile({ label: LABELS.gpuload, value: has(d.gpu?.load) ? `${int(d.gpu.load)}%` : '—', color: C.text, sub: watts(d.gpu?.power), percent: d.gpu?.load, barColor: C.info }),
    ram: d => {
        const l = d.ram?.load;
        const color = !has(l) ? C.muted : l >= 90 ? C.hot : l >= 80 ? C.warn : C.text;
        return tile({
            label: LABELS.ram, value: has(l) ? `${int(l)}%` : '—', color,
            sub: has(d.ram?.usedGb) && has(d.ram?.totalGb) ? `${dec(d.ram.usedGb)} / ${int(d.ram.totalGb)} GB` : '',
            percent: l, barColor: l >= 80 ? color : C.info,
        });
    },
    // Un disco: settings.match es una parte de su nombre («SN850X») y settings.label, el título.
    disk: (d, s) => {
        const list = d.disks ?? [], wanted = String(s?.match ?? '').trim().toLowerCase();
        const x = wanted ? list.find(e => String(e.name).toLowerCase().includes(wanted)) : list[0];
        const label = diskLabel(s);
        if (!x) return tile({ label, value: '—', color: C.muted, sub: 'No aparece' });
        const color = x.used >= 95 ? C.hot : x.used >= 85 ? C.warn : C.text;
        return tile({
            label, value: has(x.used) ? `${int(x.used)}%` : deg(x.temp), color: has(x.used) ? color : heat(x.temp, LIMITS.disk),
            sub: join(diskName(x.name), has(x.used) ? deg(x.temp).replace('—', '') : ''), percent: x.used, barColor: color === C.text ? C.info : color,
        });
    },
    disks: d => {
        const list = (d.disks ?? []).slice(0, 2);
        if (!list.length) return tile({ label: LABELS.disks, value: '—', color: C.muted });
        return svg(text(72, 27, 19, C.muted, LABELS.disks, { bold: true }) + list.map((x, i) => {
            const y = 60 + i * 48;
            const right = has(x.temp) ? `${int(x.temp)}°` : has(x.used) ? `${int(x.used)}%` : '—';
            return text(12, y, 20, C.text, diskName(x.name), { anchor: 'start' }) +
                text(132, y, 24, has(x.temp) ? heat(x.temp, LIMITS.disk) : C.text, right, { anchor: 'end', bold: true }) +
                bar(12, y + 10, 120, 8, x.used, x.used >= 90 ? C.hot : C.info);
        }).join(''));
    },
    fans: d => {
        const rows = [['Radiador', average(d.liquid?.radiatorFans)], ['Bomba', d.liquid?.pump], ['Gráfica', d.gpu?.fan]].filter(r => has(r[1]));
        if (!rows.length) return tile({ label: LABELS.fans, value: '—', color: C.muted });
        return svg(text(72, 27, 17, C.muted, LABELS.fans, { bold: true }) + rows.map(([name, v], i) =>
            text(10, 62 + i * 33, 19, C.muted, name, { anchor: 'start' }) +
            text(134, 62 + i * 33, 23, C.text, int(v), { anchor: 'end', bold: true })).join(''));
    },
};

/** status: 'ok' | 'wait' (arrancando) | 'closed' (MandanHeat no responde) | 'off' (falta activar la opción). */
function render(widget, status, data, settings) {
    const label = widget === 'disk' ? diskLabel(settings) : LABELS[widget];
    if (status === 'closed') return notice(label, 'Abre', 'MandanHeat');
    if (status === 'off') return notice(label, 'Activa', 'compartir');
    if (status !== 'ok' || !data?.cpu) return notice(label, 'Leyendo…', '');
    return WIDGETS[widget](data, settings);
}

module.exports = { render, limits, diskName, WIDGETS, LABELS, LIMITS };
