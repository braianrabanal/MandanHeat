'use strict';
const test = require('node:test'), assert = require('node:assert'), http = require('http'), fs = require('fs'), os = require('os'), path = require('path');
const { render, diskName, limits, WIDGETS } = require('../src/render'), { Client } = require('../src/client'), { data } = require('./sample');

test('todos los widgets aguantan datos vacíos sin escribir NaN ni undefined', () => {
    const empty = { app: 'MandanHeat', cpu: {}, gpu: {}, liquid: { radiatorFans: [] }, ram: {}, disks: [], fps: null, log: {} };
    const nulls = { cpu: { temp: null, load: null, power: null }, gpu: { temp: null, hotSpot: null, load: null, power: null, fan: null }, liquid: { temp: null, pump: null, radiatorFans: [] }, ram: { load: null, usedGb: null, totalGb: null }, disks: [{ name: '', temp: null, used: null }], fps: { value: 0, low1: null, game: null }, log: { active: true } };
    for (const w of Object.keys(WIDGETS)) for (const d of [empty, nulls, data]) for (const s of [undefined, {}, { warn: 'x', hot: null }])
        assert.doesNotMatch(render(w, 'ok', d, s), /NaN|undefined|null|Infinity/, w);
});
test('los límites del usuario cambian el color', () => {
    assert.match(render('cpu', 'ok', data, {}), /rgb\(61,255,162\)/);
    assert.match(render('cpu', 'ok', data, { warn: 50 }), /rgb\(255,179,0\)/);
    assert.match(render('cpu', 'ok', data, { warn: '40', hot: '52' }), /rgb\(255,70,90\)/);
    assert.deepStrictEqual(limits('hotspot', { warn: '' }), { warn: 85, hot: 100 });
});
test('nombres de disco', () => {
    assert.equal(diskName('WD_BLACK SN850X 1000GB'), 'SN850X'); assert.equal(diskName('Force MP400'), 'MP400'); assert.equal(diskName('Samsung SSD 990 PRO 2TB'), '990'); assert.equal(diskName(''), 'Disco');
});
test('cada botón de disco muestra el suyo y su título', () => {
    const one = render('disk', 'ok', data, { match: 'sn850x', label: 'Principal' }), two = render('disk', 'ok', data, { match: 'MP400', label: 'Secundario' });
    assert.match(one, />PRINCIPAL<.*>71%<.*SN850X · 44°/); assert.match(two, />SECUNDARIO<.*>38%<.*MP400 · 39°/);
    assert.match(render('disk', 'ok', data, {}), />DISCO<.*>71%</); assert.match(render('disk', 'ok', data, { match: 'otro' }), /No aparece/);
    assert.match(render('disk', 'closed', null, { label: 'Principal' }), />PRINCIPAL</);
});
test('el nombre del juego no puede romper el SVG', () => assert.doesNotMatch(render('fps', 'ok', { ...data, fps: { value: 60, game: '<a&"b' } }), /<a&/));
test('cliente: datos, dato viejo, opción apagada y programa cerrado', async t => {
    const cfg = path.join(fs.mkdtempSync(path.join(os.tmpdir(), 'mh-')), 'settings.json');
    let time = Date.now(); const seen = [];
    const server = http.createServer((q, r) => { seen.push([q.method, q.url, q.headers['x-mandanheat'], q.headers.host]); r.end(q.method === 'GET' ? JSON.stringify({ ...data, time }) : '{"ok":true}'); });
    await new Promise(r => server.listen(0, '127.0.0.1', r));
    const port = server.address().port;
    fs.writeFileSync(cfg, '\uFEFF' + JSON.stringify({ ShareLiveData: true, LiveDataPort: port }));
    const c = new Client({ settingsPath: cfg }); t.after(() => c.agent.destroy());
    assert.equal(await c.poll(), 'ok');
    time -= 60000; assert.equal(await c.poll(), 'wait'); assert.equal(c.data, null);
    await c.command('window/toggle'); assert.deepStrictEqual(seen.at(-1), ['POST', '/window/toggle', '1', `127.0.0.1:${port}`]);
    server.closeAllConnections(); await new Promise(r => server.close(r));
    assert.equal(await c.poll(), 'closed');
    fs.writeFileSync(cfg, JSON.stringify({ ShareLiveData: false, LiveDataPort: port })); assert.equal(await c.poll(), 'off');
    fs.rmSync(cfg); assert.equal(await c.poll(), 'closed');
});
