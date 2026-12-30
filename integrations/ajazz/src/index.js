'use strict';
// Plugin de Stream Dock (AJAZZ / Mirabox) que muestra las métricas de MandanHeat.
const fs = require('fs');
const path = require('path');
const WebSocket = require('ws');
const { render, LABELS } = require('./render');
const { Client } = require('./client');

const POLL_OK = 1000, POLL_FAIL = 3000;

// Solo se guarda el último error: el registro no crece nunca.
const fail = error => { try { fs.writeFileSync(path.join(__dirname, 'ultimo-error.txt'), `${new Date().toISOString()} ${error?.stack ?? error}\n`); } catch { } };
process.on('uncaughtException', fail);
process.on('unhandledRejection', fail);

const arg = name => { const i = process.argv.indexOf(name); return i >= 0 ? process.argv[i + 1] : undefined; };
const port = arg('-port') ?? process.argv[3];
const uuid = arg('-pluginUUID') ?? process.argv[5];
const registerEvent = arg('-registerEvent') ?? process.argv[7];

const keys = new Map(); // context → { widget, settings, last }
const client = new Client();
let timer = null, polling = false;

const ws = new WebSocket(`ws://127.0.0.1:${port}`);
const send = message => { if (ws.readyState === WebSocket.OPEN) ws.send(JSON.stringify(message)); };

function draw(context, key) {
    const image = 'data:image/svg+xml;charset=utf8,' + encodeURIComponent(render(key.widget, client.status, client.data, key.settings));
    if (image === key.last) return; // nada nuevo que enviar al aparato
    key.last = image;
    send({ event: 'setImage', context, payload: { target: 0, image } });
}

async function tick() {
    if (polling) return;
    clearTimeout(timer);
    timer = null;
    if (!keys.size) return; // sin widgets a la vista no se pide nada y MandanHeat deja de leer sensores
    polling = true;
    try {
        await client.poll();
        for (const [context, key] of keys) draw(context, key);
    } catch (error) {
        fail(error);
    } finally {
        polling = false;
        if (keys.size) timer = setTimeout(tick, client.status === 'ok' || client.status === 'wait' ? POLL_OK : POLL_FAIL);
    }
}

async function press(context) {
    try {
        await client.command('window/toggle');
    } catch {
        send({ event: 'showAlert', context });
    }
}

ws.on('open', () => send({ event: registerEvent, uuid }));
ws.on('close', () => process.exit(0));
ws.on('error', fail);
ws.on('message', raw => {
    const { event, action, context, payload } = JSON.parse(raw.toString());
    const widget = action?.split('.').pop();
    if (event === 'willAppear' && widget in LABELS) {
        const key = { widget, settings: payload?.settings ?? {}, last: null };
        keys.set(context, key);
        draw(context, key);
        tick();
    } else if (event === 'willDisappear') {
        keys.delete(context);
    } else if (event === 'didReceiveSettings' && keys.has(context)) {
        const key = keys.get(context);
        key.settings = payload?.settings ?? {};
        draw(context, key);
    } else if (event === 'keyUp' && keys.has(context)) {
        press(context);
    }
});
