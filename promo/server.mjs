import http from 'node:http'; import fs from 'node:fs'; import path from 'node:path';
const root = import.meta.dirname, types = { '.js': 'text/javascript', '.mjs': 'text/javascript', '.html': 'text/html', '.ttf': 'font/ttf' };
export function serve(onFrame) {
  return new Promise(res => { const s = http.createServer((q, r) => {
    const u = new URL(q.url, 'http://x');
    if (q.method === 'POST') { const c = []; q.on('data', d => c.push(d)).on('end', async () => { await onFrame(u.pathname, Buffer.concat(c)); r.end('ok'); }); return; }
    const f = path.join(root, decodeURIComponent(u.pathname === '/' ? '/index.html' : u.pathname)); if (!f.startsWith(root) || !fs.existsSync(f)) { r.statusCode = 404; return r.end(); }
    r.setHeader('content-type', types[path.extname(f)] ?? 'application/octet-stream'); fs.createReadStream(f).pipe(r);
  }).listen(0, '127.0.0.1', () => res({ port: s.address().port, close: () => s.close() })); });
}
export const GPU = { args: ['--use-angle=metal', '--enable-gpu', '--ignore-gpu-blocklist'] };
