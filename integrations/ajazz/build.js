'use strict';
// Genera dist/com.mandanheat.streamdock.metricas.sdPlugin (carpeta) e instalador/MandanHeat-AJAZZ.zip (lo mismo, listo para descomprimir).
const fs = require('fs'), path = require('path'), { execFileSync } = require('child_process');
const ID = 'com.mandanheat.streamdock.metricas', out = path.join(__dirname, 'dist', `${ID}.sdPlugin`);
fs.rmSync(path.join(__dirname, 'dist'), { recursive: true, force: true });
fs.mkdirSync(path.join(out, 'plugin'), { recursive: true });

const A = [
    ['cpu', 'CPU: temperatura', 'CPU: temperature', 'limites'], ['gpu', 'Gráfica: temperatura', 'GPU: temperature', 'limites'],
    ['hotspot', 'Gráfica: punto caliente', 'GPU: hot spot', 'limites'], ['liquid', 'Refrigeración líquida', 'Liquid cooling', 'limites'],
    ['fps', 'FPS del juego', 'Game FPS'], ['cpuload', 'CPU: uso y potencia', 'CPU: usage and power'],
    ['gpuload', 'Gráfica: uso y potencia', 'GPU: usage and power'], ['ram', 'Memoria RAM', 'RAM'],
    ['disk', 'Disco: espacio y temperatura', 'Drive: space and temperature', 'disco'], ['disks', 'Discos (los dos juntos)', 'Drives (two in one)'], ['fans', 'Ventiladores y bomba', 'Fans and pump'],
];
const tip = { es: 'Al pulsar, abre u oculta MandanHeat', en: 'Press to show or hide MandanHeat' };
const manifest = {
    SDKVersion: 3, Author: 'braianrabanal', Name: 'MandanHeat', Description: 'Temperaturas, uso, ventiladores y FPS de MandanHeat',
    Category: 'MandanHeat', Icon: 'static/plugin.png', CategoryIcon: 'static/categoria.png', URL: 'https://github.com/braianrabanal/MandanHeat',
    Version: require('./package.json').version, CodePathWin: 'plugin/index.js',
    OS: [{ Platform: 'windows', MinimumVersion: '10' }], Software: { MinimumVersion: '3.10.188.226' }, Nodejs: { Version: '20' },
    Actions: A.map(([k, es, , pi]) => ({
        UUID: `${ID}.${k}`, Name: es, Tooltip: tip.es, Icon: `static/${k}.png`,
        ...(pi ? { PropertyInspectorPath: `propertyInspector/${pi}.html` } : {}),
        Controllers: ['Keypad', 'Information', 'SecondaryScreen'],
        DisableAutomaticStates: true, UserTitleEnabled: false, SupportedInMultiActions: false, Settings: {},
        States: [{ Image: `static/${k}_espera.png`, ShowTitle: false }],
    })),
};
const lang = l => ({ Name: 'MandanHeat', Description: l === 'es' ? manifest.Description : 'MandanHeat temperatures, usage, fans and FPS', Category: 'MandanHeat', ...Object.fromEntries(A.map(([k, es, en]) => [`${ID}.${k}`, { Name: l === 'es' ? es : en, Tooltip: tip[l] }])), Localization: {} });
const json = (f, o) => fs.writeFileSync(path.join(out, f), JSON.stringify(o, null, 2) + '\n');
json('manifest.json', manifest); json('es.json', lang('es')); json('en.json', lang('en'));
fs.mkdirSync(path.join(out, 'propertyInspector')); for (const f of fs.readdirSync(path.join(__dirname, 'pi'))) fs.copyFileSync(path.join(__dirname, 'pi', f), path.join(out, 'propertyInspector', f));
fs.cpSync(path.join(__dirname, 'static'), path.join(out, 'static'), { recursive: true });
execFileSync(path.join(__dirname, 'node_modules/.bin/esbuild'), ['src/index.js', '--bundle', '--platform=node', '--target=node20', '--charset=utf8', '--external:bufferutil', '--external:utf-8-validate', `--outfile=${path.join(out, 'plugin/index.js')}`, '--log-level=warning'], { cwd: __dirname, stdio: 'inherit' });

const { zipSync } = require('fflate');
const files = {};
(function add(dir) {
    for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
        const full = path.join(dir, e.name);
        if (e.isDirectory()) add(full);
        else files[path.relative(path.dirname(out), full).replaceAll('\\', '/')] = [new Uint8Array(fs.readFileSync(full)), { mtime: new Date(2026, 0, 1) }];
    }
})(out);
fs.mkdirSync(path.join(__dirname, 'instalador'), { recursive: true });
fs.writeFileSync(path.join(__dirname, 'instalador', 'MandanHeat-AJAZZ.zip'), zipSync(files, { level: 9 }));
