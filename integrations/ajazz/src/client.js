'use strict';
// Pide las métricas a MandanHeat (solo dentro de este PC).
const http = require('http');
const fs = require('fs');
const path = require('path');

const DEFAULT_PORT = 28765;
const STALE_MS = 10000;

class Client {
    constructor({ settingsPath, now = Date.now } = {}) {
        this.settingsPath = settingsPath ?? path.join(process.env.APPDATA ?? '', 'MandanHeat', 'settings.json');
        this.now = now;
        this.agent = new http.Agent({ keepAlive: true, maxSockets: 2 });
        this.status = 'wait';
        this.data = null;
        this.shared = undefined;
        this.port = DEFAULT_PORT;
        this.readSettings();
    }

    /** Puerto y si la opción de compartir está activada, según los ajustes de MandanHeat. */
    readSettings() {
        try {
            const s = JSON.parse(fs.readFileSync(this.settingsPath, 'utf8').replace(/^\uFEFF/, ''));
            this.shared = s.ShareLiveData === true;
            this.port = Number.isInteger(s.LiveDataPort) && s.LiveDataPort > 0 && s.LiveDataPort < 65536 ? s.LiveDataPort : DEFAULT_PORT;
        } catch {
            this.shared = undefined;
        }
    }

    request(method, route) {
        return new Promise((resolve, reject) => {
            const req = http.request({
                host: '127.0.0.1', port: this.port, path: route, method, agent: this.agent, timeout: 2500,
                headers: method === 'POST' ? { 'X-MandanHeat': '1', 'Content-Length': '0' } : {},
            }, res => {
                let body = '';
                res.setEncoding('utf8');
                res.on('data', c => { body += c; if (body.length > 65536) req.destroy(new Error('respuesta demasiado grande')); });
                res.on('end', () => (res.statusCode === 200 ? resolve(body) : reject(new Error(`HTTP ${res.statusCode}`))));
                res.on('error', reject);
            });
            req.on('timeout', () => req.destroy(new Error('sin respuesta')));
            req.on('error', reject);
            req.end();
        });
    }

    async poll() {
        try {
            const data = JSON.parse(await this.request('GET', '/metrics'));
            const fresh = data.app === 'MandanHeat' && Math.abs(this.now() - data.time) < STALE_MS;
            this.data = fresh ? data : null;
            this.status = fresh ? 'ok' : 'wait';
        } catch {
            this.data = null;
            this.readSettings();
            this.status = this.shared === false ? 'off' : 'closed';
        }
        return this.status;
    }

    command(name) {
        return this.request('POST', `/${name}`);
    }
}

module.exports = { Client };
