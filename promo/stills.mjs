// node stills.mjs out.png size samples t1 t2 ...   -> one contact sheet
import { chromium } from 'playwright'; import fs from 'node:fs'; import os from 'node:os'; import path from 'node:path'; import { execFileSync } from 'node:child_process'; import { serve, GPU } from './server.mjs';
const [, , out, size, N, ...ts] = process.argv, s = await serve(() => {}), b = await chromium.launch(GPU), p = await b.newPage();
p.on('console', m => { if (m.type() === 'error' || m.type() === 'warning') console.log(m.type(), m.text().slice(0, 1500)); }); p.on('pageerror', e => { console.log('PAGEERROR', e.message, e.stack?.slice(0, 600)); process.exit(1); }); p.on('requestfailed', r => console.log('FAILED', r.url())); p.on('response', r => { if (r.status() === 404 && !r.url().endsWith('favicon.ico')) { console.log('404', r.url()); process.exit(1); } });
await p.goto(`http://127.0.0.1:${s.port}/?w=${size}&h=${size}`); await p.waitForFunction(() => window.ready, null, { timeout: 12000 });
const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'hafuch-st-')), t0 = Date.now();
for (const [i, t] of ts.entries()) fs.writeFileSync(`${dir}/${String(i).padStart(3, '0')}.png`, Buffer.from((await p.evaluate(([t, N]) => still(t, N), [+t, +N])).split(',')[1], 'base64'));
console.log('ms/still', (Date.now() - t0) / ts.length, JSON.stringify(await p.evaluate(() => info())));
await b.close(); s.close(); const cols = Math.min(ts.length, +(process.env.COLS ?? 4));
execFileSync('ffmpeg', ['-v', 'error', '-y', '-i', `${dir}/%03d.png`, '-vf', `tile=${cols}x${Math.ceil(ts.length / cols)}:padding=6`, '-frames:v', '1', out]);
