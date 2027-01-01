// node render.mjs out.mp4 size samples step workers   -> renders in parallel chunks, then joins them
import { chromium } from 'playwright'; import fs from 'node:fs'; import os from 'node:os'; import path from 'node:path'; import { spawn, execFileSync } from 'node:child_process'; import { serve, GPU } from './server.mjs'; import { END, FPS } from './src/timeline.js';
const [, , out, size = 1080, N = 32, step = 1, workers = 4, crf = 12] = process.argv, total = Math.round(END * FPS), dir = fs.mkdtempSync(path.join(os.tmpdir(), 'hafuch-seg-')), enc = {};
const s = await serve((u, buf) => new Promise(r => enc[u].stdin.write(buf, r))), b = await chromium.launch(GPU), t0 = Date.now();
// many small chunks handed to a few workers, so no worker is left with all the slow shots
const chunk = 60, jobs = []; for (let a = 0; a < total; a += chunk) jobs.push([jobs.length, a, Math.min(total, a + chunk)]);
const queue = [...jobs]; await Promise.all(Array.from({ length: +workers }, async () => {
  const p = await b.newPage(); p.on('pageerror', e => { console.log('PAGEERROR', e.message); process.exit(1); });
  await p.goto(`http://127.0.0.1:${s.port}/?w=${size}&h=${size}`); await p.waitForFunction(() => window.ready, null, { timeout: 20000 });
  for (let j; j = queue.shift();) { const [i, a, z] = j, u = '/f' + i;
    const e = enc[u] = spawn('ffmpeg', ['-v', 'error', '-y', '-f', 'rawvideo', '-pix_fmt', 'rgba', '-s', `${size}x${size}`, '-r', String(FPS / step), '-i', '-', '-vf', 'scale=out_color_matrix=bt709:out_range=tv', '-colorspace', 'bt709', '-color_primaries', 'bt709', '-color_trc', 'bt709', '-c:v', 'libx264', '-preset', 'veryfast', '-crf', String(crf), '-pix_fmt', 'yuv444p', `${dir}/${String(i).padStart(3, '0')}.mp4`], { stdio: ['pipe', 'inherit', 'inherit'] });
    await p.evaluate(([a, z, st, N, u]) => range(a, z, st, N, u), [a, z, +step, +N, u]); e.stdin.end(); await new Promise(r => e.on('close', r)); }
}));
await b.close(); s.close();
fs.writeFileSync(`${dir}/list.txt`, jobs.map(([i]) => `file '${String(i).padStart(3, '0')}.mp4'`).join('\n'));
execFileSync('ffmpeg', ['-v', 'error', '-y', '-f', 'concat', '-safe', '0', '-i', `${dir}/list.txt`, '-c', 'copy', out]); console.log('rendered in', ((Date.now() - t0) / 1000).toFixed(1), 's');
