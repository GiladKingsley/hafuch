import * as THREE from 'three';
import { RoundedBoxGeometry } from 'three/addons/geometries/RoundedBoxGeometry.js';
import { RectAreaLightUniformsLib } from 'three/addons/lights/RectAreaLightUniformsLib.js';
import { T, LINES, FPS, END } from './timeline.js';
import { clamp, seg, mix, ease, P, U, duo, flat, SCREEN, loadFonts, letterGeo, letterMat, layout, textPlane, advance } from './lib.js';

const q = new URLSearchParams(location.search);
const W = +(q.get('w') ?? 1080), H = +(q.get('h') ?? 1080);
const renderer = new THREE.WebGLRenderer({ antialias: false, preserveDrawingBuffer: true, powerPreference: 'high-performance' });
renderer.setSize(W, H, false); document.body.append(renderer.domElement);
renderer.shadowMap.enabled = true; renderer.shadowMap.type = THREE.PCFShadowMap;
renderer.toneMapping = THREE.NoToneMapping;
await loadFonts();
RectAreaLightUniformsLib.init();

const scene = new THREE.Scene(); scene.background = P.wall[0].clone();
const cam = new THREE.PerspectiveCamera(30, W / H, .5, 120);
const add = (o, parent = scene) => (parent.add(o), o);

// ---- light
{
  const env = new THREE.Scene(), box = (x, y, z, w, h, col, k) => { const m = new THREE.Mesh(new THREE.PlaneGeometry(w, h), new THREE.MeshBasicMaterial({ color: new THREE.Color(col).multiplyScalar(k), side: 2 })); m.position.set(x, y, z); m.lookAt(0, 0, 0); env.add(m); };
  env.add(new THREE.Mesh(new THREE.SphereGeometry(50), new THREE.MeshBasicMaterial({ color: new THREE.Color('#8a7263').multiplyScalar(.55), side: 1 })));
  box(-14, 16, 6, 16, 10, '#ffe6c8', 7); box(16, 12, -8, 10, 14, '#ffd0a0', 4); box(0, 20, -14, 24, 6, '#fff4e6', 4);
  const pm = new THREE.PMREMGenerator(renderer); scene.environment = pm.fromScene(env, .04).texture;
}
scene.environmentIntensity = .5;
const key = add(new THREE.SpotLight('#fff0dc', 2600, 0, .86, .8, 2)); key.castShadow = true;
key.shadow.mapSize.set(2048, 2048); key.shadow.camera.near = 8; key.shadow.camera.far = 60; key.shadow.normalBias = .06; key.shadow.radius = 2;
add(key.target); const KEY = new THREE.Vector3(-13, 24, 13);
const glow = add(new THREE.RectAreaLight('#ffe9cf', 1, SCREEN.w, SCREEN.h)); glow.position.set(0, SCREEN.y + SCREEN.h / 2, SCREEN.z + .1); glow.lookAt(0, 2, 20);

// ---- room
const lit = (pair, rough, extra, o = {}) => duo(new THREE.MeshPhysicalMaterial({ roughness: rough, ...o }), pair, extra);
const desk = add(new THREE.Mesh(new THREE.PlaneGeometry(90, 60, 1, 1), lit(P.desk, .55))); desk.rotation.x = -Math.PI / 2; desk.receiveShadow = true; desk.position.z = 15;
const wall = add(new THREE.Mesh(new THREE.PlaneGeometry(90, 50), lit(P.wall, .9))); wall.position.set(0, 25, -9.2); wall.receiveShadow = true;

// ---- keyboard
const ROWS = [
  [[';', '`', 1, '`'], ['1', '', 1], ['2', '', 1], ['3', '', 1], ['4', '', 1], ['5', '', 1], ['6', '', 1], ['7', '', 1], ['8', '', 1], ['9', '', 1], ['0', '', 1], ['-', '', 1], ['=', '', 1], ['delete', null, 2]],
  [['tab', null, 1.5], ['Q', '/', 1], ['W', '׳', 1], ['E', 'ק', 1], ['R', 'ר', 1], ['T', 'א', 1], ['Y', 'ט', 1], ['U', 'ו', 1], ['I', 'ן', 1], ['O', 'ם', 1], ['P', 'פ', 1], ['[', ']', 1], [']', '[', 1], ['\\', '', 1.5]],
  [['caps', null, 1.75], ['A', 'ש', 1], ['S', 'ד', 1], ['D', 'ג', 1], ['F', 'כ', 1], ['G', 'ע', 1], ['H', 'י', 1], ['J', 'ח', 1], ['K', 'ל', 1], ['L', 'ך', 1], [';', 'ף', 1], ["'", ',', 1], ['return', null, 2.25]],
  [['shift', null, 2.25, 'lshift'], ['Z', 'ז', 1], ['X', 'ס', 1], ['C', 'ב', 1], ['V', 'ה', 1], ['B', 'נ', 1], ['N', 'מ', 1], ['M', 'צ', 1], [',', 'ת', 1], ['.', 'ץ', 1], ['/', '.', 1], ['shift', null, 2.75, 'rshift']],
  [['fn', null, 1.25], ['⌃', null, 1.25], ['⌥', null, 1.25], ['⌘', null, 1.5], ['', null, 5.25, ' '], ['⌘', null, 1.25, 'rcmd'], ['⌥', null, 1.25, 'ropt'], ['⌃', null, 1, 'rctl'], ['fn', null, 1, 'rfn']],
];
const CAP_H = .62, GAP = .09, BASE = .42, keys = {};
const dish = (x, z, w, d) => -.05 * (1 - Math.min(1, (x / (w / 2)) ** 2)) * (1 - .3 * (z / (d / 2)) ** 2);
const taper = y => 1 - .15 * clamp((y + CAP_H / 2) / CAP_H);
function capGeo(w, d) {
  const g = new RoundedBoxGeometry(w, CAP_H, d, 7, .11), p = g.attributes.position;
  // Extra rows across the top would be needed for a deep dish; a shallow one reads through the decal's shading.
  for (let i = 0; i < p.count; i++) { const k = taper(p.getY(i)); p.setX(i, p.getX(i) > 0 ? p.getX(i) - (1 - k) * .5 : p.getX(i) + (1 - k) * .5); p.setZ(i, p.getZ(i) * k); }
  g.computeVertexNormals(); return g;
}
function legendTex(main, he, w) {
  const S = 256, cv = document.createElement('canvas'); cv.width = S * w; cv.height = S; const g = cv.getContext('2d');
  g.fillStyle = '#000'; g.fillRect(0, 0, cv.width, S); g.globalCompositeOperation = 'lighter'; g.textBaseline = 'alphabetic';
  if (he === null) {
    const wide = main === 'shift';
    g.fillStyle = '#f00'; g.font = `700 ${wide ? 74 : 58}px Rubik`; const left = !(main === 'return' || main === 'delete');
    if (/[⌃⌥⌘]/.test(main)) { g.font = '600 84px -apple-system'; g.textAlign = 'center'; g.fillText(main, cv.width / 2, S * .62); }
    else if (wide) {
      g.textAlign = 'left'; g.fillText('shift', 44, S - 52);
      // the ⇧ arrow, drawn so it matches the legend weight
      const x = cv.width - 120, y = 56; g.strokeStyle = '#f00'; g.lineWidth = 13; g.lineJoin = 'round'; g.beginPath();
      [[0, 0], [52, 56], [25, 56], [25, 104], [-25, 104], [-25, 56], [-52, 56]].forEach(([a, b], i) => g[i ? 'lineTo' : 'moveTo'](x + a, y + b)); g.closePath(); g.stroke();
    } else { g.textAlign = left ? 'left' : 'right'; g.fillText(main, left ? 40 : cv.width - 40, S - 52); }
  } else if (he === '') { g.fillStyle = '#f00'; g.font = '700 100px Rubik'; g.textAlign = 'center'; g.fillText(main, cv.width / 2, S * .63); }
  else {
    g.fillStyle = '#f00'; g.font = '700 92px Rubik'; g.textAlign = 'left'; g.fillText(main, 40, 112);
    g.fillStyle = '#0f0'; g.font = '700 104px Rubik'; g.textAlign = 'right'; g.fillText(he, S - 38, S - 44);
  }
  const t = new THREE.CanvasTexture(cv); t.anisotropy = 16; t.colorSpace = THREE.NoColorSpace; return t;
}
function legendMat(map, press) {
  const m = duo(new THREE.MeshPhysicalMaterial({ roughness: .6, transparent: true, polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2, depthWrite: false }), P.legend);
  const base = m.onBeforeCompile;
  m.onBeforeCompile = s => {
    base(s); s.uniforms.uLeg = { value: map }; s.uniforms.uPress = press;
    s.vertexShader = s.vertexShader.replace('varying vec3 vWP;', 'varying vec3 vWP; varying vec2 vU2;').replace('#include <begin_vertex>', '#include <begin_vertex>\nvU2=uv;');
    s.fragmentShader = s.fragmentShader.replace('varying vec3 vWP;', 'varying vec3 vWP; varying vec2 vU2; uniform sampler2D uLeg; uniform float uPress;')
      .replace('float wd=waveD(vWP);', 'vec2 lg=texture2D(uLeg,vU2).rg; float wd=waveD(vWP);')
      .replace('#include <alphatest_fragment>', 'diffuseColor.a=max(lg.r*(1.-.55*uPress),lg.g); diffuseColor.rgb=mix(diffuseColor.rgb,uCr,lg.g*uPress); if(diffuseColor.a<.01) discard;')
      .replace('diffuseColor.rgb*0.000', 'diffuseColor.rgb*.12+uCr*lg.g*uPress*2.2');
  };
  m.customProgramCacheKey = () => 'legend'; return m;
}
const board = add(new THREE.Group());
{
  const body = add(new THREE.Mesh(new RoundedBoxGeometry(15.7, .55, 5.75, 6, .24), lit(P.body, .5)), board); body.position.y = .275; body.castShadow = body.receiveShadow = true;
  ROWS.forEach((row, r) => {
    let x = -7.5;
    for (const [main, he, w, id] of row) {
      const isShift = id === 'lshift', k = add(new THREE.Group(), board), gw = w - GAP, gd = 1 - GAP;
      const cap = add(new THREE.Mesh(capGeo(gw, gd), lit(isShift ? P.caramel : P.cap, .5, {}, { clearcoat: .25, clearcoatRoughness: .45 })), k); cap.castShadow = cap.receiveShadow = true;
      const top = new THREE.PlaneGeometry(gw - .2, gd - .2); top.rotateX(-Math.PI / 2); top.translate(0, CAP_H / 2 + .004, 0);
      const press = { value: 0 };
      if (main) { const lg = add(new THREE.Mesh(top, legendMat(legendTex(main, he, w), press)), k); lg.receiveShadow = true; if (isShift) lg.material.onBeforeCompile = (o => s => { o(s); s.uniforms.uA.value = s.uniforms.uB.value = new THREE.Color('#3a1f10'); })(lg.material.onBeforeCompile), lg.material.customProgramCacheKey = () => 'legendS'; }
      k.position.set(x + w / 2, BASE + CAP_H / 2, r - 2); k.userData = { y: k.position.y, press, hits: [] };
      keys[id ?? main.toLowerCase()] ??= k; x += w;
    }
  });
}
const hit = (id, t) => keys[id].userData.hits.push(t);
for (const { key: k, t } of [...T.type1, ...T.type2, ...T.type3]) hit(k, t);
for (const t of [...T.tap1, ...T.tap2]) hit('lshift', t);
hit('return', T.send);

// ---- display
const disp = add(new THREE.Group());
{
  const { w, h, y, z } = SCREEN;
  const slab = add(new THREE.Mesh(new RoundedBoxGeometry(w + .5, h + .5, .5, 6, .24), lit([new THREE.Color('#140c08'), new THREE.Color('#c9a983')], .4)), disp); slab.position.set(0, y + h / 2, z - .29); slab.castShadow = true;
  const foot = add(new THREE.Mesh(new THREE.BoxGeometry(3, 1.6, .3), lit(P.body, .4)), disp); foot.position.set(0, .7, z - .4); foot.castShadow = true;
  const base = add(new THREE.Mesh(new RoundedBoxGeometry(6, .18, 2.2, 4, .08), lit(P.body, .4)), disp); base.position.set(0, .09, z - .5); base.castShadow = base.receiveShadow = true;
}
let order = 0;
const X = x => x, Y = y => SCREEN.y + y, Z = SCREEN.z;
function rect(pair, cx, cy, w, h, r, parent, clip = true) {
  const m = add(new THREE.Mesh(new THREE.PlaneGeometry(1, 1), flat(pair, { round: r, clip })), parent); m.scale.set(w, h, 1); m.material.uniforms.uSize.value.set(w, h); m.position.set(cx, Y(cy), Z + .002 * ++order); m.renderOrder = order; return m;
}
function label(text, size, pair, cx, cy, parent, o = {}) {
  const m = add(textPlane(text, size, pair, o), parent); const w = m.userData.w;
  m.position.set(o.right ? cx - w / 2 : o.left ? cx + w / 2 : cx, Y(cy), Z + .002 * ++order); m.renderOrder = order; return m;
}
const ui = add(new THREE.Group());
rect(P.screen, 0, SCREEN.h / 2, SCREEN.w, SCREEN.h, .12, ui, false);

/** A chat thread; slides sideways as one piece. */
function thread(title, initial, bubbles) {
  const g = add(new THREE.Group(), ui);
  rect(P.bar, 0, SCREEN.h - .72, SCREEN.w, 1.44, .0, g);
  rect(P.caramel, 6.45, SCREEN.h - .72, .98, .98, .49, g); label(initial, .58, [new THREE.Color('#fff6e6'), new THREE.Color('#fff6e6')], 6.45, SCREEN.h - .72 - .02, g);
  label(title, .66, P.ink, 5.7, SCREEN.h - .72, g, { right: true });
  const made = bubbles.map(([text, y, t, o = {}]) => {
    const b = add(new THREE.Group(), g), size = o.size ?? .74, tx = label(text, size, P.ink, 0, 0, b, { weight: 500, ...o }), w = tx.userData.w + .95, h = size * 1.72;
    const back = rect(P.inB, 0, 0, w, h, .5, b); [back.renderOrder, tx.renderOrder] = [tx.renderOrder, back.renderOrder];
    back.position.set(-w / 2, 0, 0); tx.position.set(-w / 2, -.0, .004); b.position.set(6.95, Y(y), Z + .002 * ++order); b.userData = { t }; return b;
  });
  return { g, made };
}
const mom = thread('אמא', 'א', [['נו, מתי מגיעים?', 7.3, -1], ['האוכל מתקרר', 5.95, T.ding1], [LINES.reply, 3.1, T.ding2, { size: .92, rtl: false, weight: 700 }]]);
const dev = thread('צוות פיתוח', 'פ', [['מה המצב?', 7.25, -1]]);
// typing dots
const dots = add(new THREE.Group(), mom.g); { const b = rect(P.inB, -1, 0, 2, 1.15, .5, dots); b.position.set(-1, 0, 0); for (let i = 0; i < 3; i++) { const d = rect(P.dim, 0, 0, .24, .24, .12, dots); d.position.set(-1 + (i - 1) * .42, 0, .004); } dots.position.set(6.95, Y(3.1), Z + .002 * ++order); }

// composers
const FIELD = { x: -.72, w: 12.7 };
function composer(g, h) {
  const bar = rect(P.screen, 0, h / 2 + .35, SCREEN.w, h + .7, 0, g), f = rect(P.field, FIELD.x + .0, h / 2 + .42, FIELD.w, h, .62, g);
  const b = rect(P.caramel, 6.45, 1.17, 1.16, 1.16, .58, g); label('↑', .8, [new THREE.Color('#fff6e6'), new THREE.Color('#fff6e6')], 6.45, 1.15, g, { family: '-apple-system', rtl: false, weight: 700 });
  return { f, b };
}
composer(mom.g, 1.5); composer(dev.g, 2.9);

// ---- letters typed into the composers
const EM = 1.12, DEPTH = .2, INSET = .55;
const inkMat = letterMat(P.ink, true);
class Line {
  /** Each letter is one key: what it printed on the front, what was meant on the back. */
  constructor(parent, front, back, y, { frontRtl, backRtl, right, left }) {
    this.g = add(new THREE.Group(), parent); this.y = y; this.L = left; this.R = right; this.n = front.length;
    this.fl = layout(front, '5', frontRtl); this.bl = layout(back, '5', backRtl); this.frontRtl = frontRtl; this.backRtl = backRtl;
    this.u = [...front].map((ch, i) => {
      const o = add(new THREE.Group(), this.g), mk = (c, back) => { const m = add(new THREE.Mesh(letterGeo(c, '5', DEPTH), inkMat), o); m.rotation.y = back ? Math.PI : 0; m.renderOrder = 900; return m; };
      return { o, a: mk(ch, false), b: mk([...back][i], true) };
    });
  }
  xs(l, rtl, shown, size) { // Live x-centres when only `shown` letters are there yet.
    const w = l.slice(0, shown).reduce((s, c) => s + c.a, 0);
    return l.map((c, i) => rtl ? this.R - (l.width - c.x) * size : this.L + c.x * size);
  }
  /** shown: how many letters exist, birth: times they appeared, turn: 0..1 progress of the whole flip. */
  pose(t, birth, turn, { lift = 1, dir = 1 } = {}) {
    const fx = this.xs(this.fl, this.frontRtl, 0, EM), bx = this.xs(this.bl, this.backRtl, 0, EM);
    const axis = (Math.min(...fx) + Math.max(...fx) + Math.min(...bx) + Math.max(...bx)) / 4, span = 7;
    this.u.forEach(({ o, a, b }, i) => {
      const born = t - birth[i]; o.visible = born >= 0; if (!o.visible) return;
      const from = clamp((fx[i] + 7) / 14), k = ease.soft(clamp((turn - from * .42) / .58)), th = k * Math.PI;
      const rf = fx[i] - axis, rb = -(bx[i] - axis), r = mix(rf, rb, k), c = Math.cos(th), s = Math.sin(th);
      const wob = Math.sin((i / this.n) * 9) * .25;
      o.position.set(axis + r * c, Y(this.y) + s * (1.15 + wob) * lift * dir, Z + .13 + s * (1.5 + Math.abs(r) * .5) * lift);
      o.rotation.set(0, r < 0 ? -th : th, 0);
      a.visible = c >= 0; b.visible = c < 0;
      const pop = ease.back(clamp(born / .11)), z = EM * (1 + s * .35 * lift) * mix(.55, 1, pop); o.scale.set(z, z, EM);
    });
    return { fx, bx };
  }
}
const Lx = FIELD.x - FIELD.w / 2 + INSET, Rx = FIELD.x + FIELD.w / 2 - INSET;
const L1 = new Line(mom.g, LINES.mom.typed, LINES.mom.fixed, .84, { frontRtl: false, backRtl: true, left: Lx, right: Rx });
const M1 = new Line(mom.g, LINES.mom.more, LINES.mom.more, .84, { frontRtl: true, backRtl: true, left: Lx, right: Rx - L1.bl.width * EM });
const keepText = LINES.dev.keep.join(' ');
const K2 = new Line(dev.g, keepText, keepText, 2.18, { frontRtl: true, backRtl: true, left: Lx, right: Rx });
const L2 = new Line(dev.g, LINES.dev.typed, LINES.dev.fixed, .84, { frontRtl: true, backRtl: true, left: Lx, right: Rx });
const caret = rect(P.caramel, 0, 0, .1, 1.15, .05, ui); caret.renderOrder = 950;
const sent = rect(P.outB, 0, 0, 1, 1, .5, mom.g); sent.renderOrder = 800; // our bubble, grows behind the letters on send

// ---- signs on the wall
const signMat = duo(new THREE.MeshPhysicalMaterial({ roughness: .6 }), P.sign, { lit: .42 });
const deskSign = duo(new THREE.MeshPhysicalMaterial({ roughness: .7 }), P.sign, { lit: .02 }); deskSign.envMapIntensity = .5;
class Sign {
  constructor(text, size, { at, out, pos, flatOn = 'wall', rtl = true, tint = {}, face = 'K', depth = .1, mat = signMat, step = .016, parent = scene, fit }) {
    this.g = add(new THREE.Group(), parent); this.at = at; this.out = out ?? 1e9; this.step = step;
    const l = layout(text, face, rtl), n = l.length; this.size = size = Math.min(size, (fit ?? 14.1) / l.width);
    this.u = l.map((c, i) => { const o = add(new THREE.Group(), this.g), m = add(new THREE.Mesh(letterGeo(c.ch, face, depth), tint[i] ?? mat), o); m.castShadow = true; o.position.x = (c.x - l.width / 2) * size; return { o, m, i }; });
    this.g.position.set(...pos); if (flatOn === 'desk') this.g.rotation.x = -Math.PI / 2;
    this.width = l.width * size;
  }
  pose(t) {
    this.g.visible = t > this.at - .05 && t < this.out + .6; if (!this.g.visible) return;
    for (const { o, i } of this.u) {
      const a = clamp((t - this.at - i * this.step) / .42), b = clamp((t - this.out - i * this.step * .6) / .26);
      o.visible = a > 0 && b < 1; const s = Math.max(.001, this.size);
      o.rotation.y = (1 - ease.out(a)) * Math.PI * .5 * 1.0 - ease.in(b) * Math.PI * .5; o.scale.set(s, s, s);
    }
  }
}
const WY = 12.35, WZ = -8.9;
const signs = [
  new Sign('המקשים נכונים.', 3.5, { at: T.cap1[0], out: T.cap1[1], pos: [0, WY, WZ] }),
  new Sign('השפה לא.', 4.0, { at: T.cap2[0], out: T.cap2[1], pos: [0, WY - .1, WZ] }),
  new Sign('והמקלדת כבר בעברית.', 2.75, { at: T.cap3[0], out: T.cap3[1], pos: [0, WY + .25, WZ] }),
  new Sign('רק מה שהפוך מתהפך.', 2.85, { at: T.cap4[0], out: T.cap4[1], pos: [0, WY + .2, WZ] }),
  new Sign('להתקין גם לאמא.', 3.3, { at: T.cap5[0], out: T.cap5[1] + .5, pos: [0, WY, WZ] }),
  new Sign('פעמיים Shift', 2.0, { at: T.tapCap[0], out: T.tapCap[1], pos: [-4.75, .06, 4.7], flatOn: 'desk', fit: 6.1, mat: deskSign }),
];
const CUP = new THREE.Vector3(19, 0, 1.2);
const tag = new Sign('יצא הפוך? קחו הפוך.', 2.9, { at: T.tag, pos: [CUP.x, .06, CUP.z + 6.35], flatOn: 'desk', step: .03, fit: 12.0, depth: .04, mat: deskSign });
const sub = new Sign('אפליקציה קטנה למק', .84, { at: T.sub, pos: [CUP.x, .04, CUP.z + 7.95], flatOn: 'desk', face: '5', depth: .05, step: .012, mat: duo(new THREE.MeshPhysicalMaterial({ roughness: .6 }), P.dim, { lit: .5 }) });
signs.push(tag, sub);

// ---- what the typist thinks they are writing: letters that rise off the keys like steam
const thought = (() => {
  const text = LINES.mom.fixed, l = layout(text, '7', true), size = 1.02, g = add(new THREE.Group());
  const mat = letterMat([new THREE.Color('#ffb468'), new THREE.Color('#ffb468')]);
  g.userData.mat = mat;
  const u = l.map((c, i) => { const m = add(new THREE.Mesh(letterGeo(c.ch, '7', .08), mat), g); m.castShadow = false; return { m, x: (c.x - l.width / 2) * size, from: keys[T.type1[i].key].position, t: T.type1[i].t }; });
  return { g, u, size };
})();

// ---- the cup
const cup = add(new THREE.Group()); cup.position.copy(CUP);
const foamU = { uT: { value: 0 }, uFoam: { value: null }, uSpin: { value: 0 } };
{
  const china = lit([new THREE.Color('#f6e7d0'), new THREE.Color('#f6e7d0')], .22, {}, { clearcoat: 1, clearcoatRoughness: .12, side: 2 });
  const lathe = pts => new THREE.LatheGeometry(new THREE.SplineCurve(pts.map(p => new THREE.Vector2(...p))).getPoints(90), 160);
  const saucer = add(new THREE.Mesh(lathe([[0, .1], [1.5, .1], [1.9, .16], [3, .42], [3.75, .72], [3.85, .74], [3.84, .64], [3.1, .3], [1.9, .02], [0, .0]]), china), cup);
  const mug = add(new THREE.Mesh(lathe([[0, .2], [1.15, .2], [1.45, .34], [2.05, 1.0], [2.5, 2.0], [2.68, 2.85], [2.72, 2.95], [2.64, 2.97], [2.56, 2.85], [2.36, 2.0], [1.9, 1.1], [1.2, .5], [0, .45]]), china), cup);
  const handle = add(new THREE.Mesh(new THREE.TorusGeometry(.72, .17, 20, 60, Math.PI * 1.25), china), cup); handle.position.set(2.98, 1.85, 0); handle.rotation.z = -Math.PI * .62; 
  for (const m of [saucer, mug, handle]) m.castShadow = m.receiveShadow = true;
  // הפוך, written by hand in the foam
  const S = 1400, cv = document.createElement('canvas'); cv.width = cv.height = S; const g = cv.getContext('2d'); g.fillStyle = '#000'; g.fillRect(0, 0, S, S);
  g.fillStyle = '#fff'; g.font = '400 640px Gveret'; g.textAlign = 'center'; g.direction = 'rtl'; g.strokeStyle = '#fff'; g.lineWidth = 20; g.lineJoin = 'round'; g.fillText('הפוך', S * .5, S * .64); g.strokeText('הפוך', S * .5, S * .64);
  const soft = document.createElement('canvas'); soft.width = soft.height = S; const sg = soft.getContext('2d'); sg.filter = 'blur(13px)'; sg.drawImage(cv, 0, 0);
  foamU.uFoam.value = new THREE.CanvasTexture(soft); foamU.uFoam.value.anisotropy = 16; foamU.uFoam.value.colorSpace = THREE.NoColorSpace;
  const cm = new THREE.MeshPhysicalMaterial({ roughness: .38, clearcoat: .5, clearcoatRoughness: .3 });
  cm.onBeforeCompile = s => {
    Object.assign(s.uniforms, foamU);
    s.vertexShader = s.vertexShader.replace('#include <common>', '#include <common>\nvarying vec2 vC;').replace('#include <begin_vertex>', '#include <begin_vertex>\nvC=uv;');
    s.fragmentShader = s.fragmentShader.replace('#include <common>', `#include <common>
      varying vec2 vC; uniform float uT,uSpin; uniform sampler2D uFoam;
      float h2(vec2 p){ return fract(sin(dot(p,vec2(41.3,289.1)))*43758.5453); }
      float n2(vec2 p){ vec2 i=floor(p),f=fract(p); f=f*f*(3.-2.*f); return mix(mix(h2(i),h2(i+vec2(1,0)),f.x),mix(h2(i+vec2(0,1)),h2(i+vec2(1,1)),f.x),f.y); }
      float fb(vec2 p){ float a=.5,s=0.; for(int i=0;i<5;i++){ s+=a*n2(p); p=p*2.03+7.1; a*=.5; } return s; }
      float foamAt(vec2 uv){
        vec2 p=uv*2.-1.; float r=length(p), an=atan(p.y,p.x);
        float rim=smoothstep(.90,.985,r+.05*(fb(vec2(an*2.,r*5.))-.5)+.02*sin(an*3.+1.));
        vec2 w=uv+(vec2(fb(uv*9.),fb(uv*9.+31.))-.5)*.012;
        float pen=smoothstep(0.,.16,(1.-uT*1.24)+.0<uv.x? 1.: 1.-((1.-uT*1.24)-uv.x)/.05);
        float ink=smoothstep(.30,.62,texture2D(uFoam,w).r)*pen;
        return max(rim,ink);
      }`)
      .replace('#include <map_fragment>', `
        float fo=foamAt(vC); vec2 pc=vC*2.-1.; float rr=length(pc); float a0=uSpin+rr*2.2; vec2 sw=mat2(cos(a0),-sin(a0),sin(a0),cos(a0))*pc;
        float st=fb(sw*vec2(3.,7.)+3.); vec3 dark=vec3(.040,.014,.005), mid=vec3(.17,.062,.019);
        vec3 brew=mix(dark,mid,smoothstep(.25,.75,st)*.75+.25*rr);
        vec3 milk=vec3(.90,.80,.66)*(.93+.1*fb(vC*60.));
        float edge=smoothstep(.02,.5,fo)*(1.-smoothstep(.5,.98,fo));
        diffuseColor.rgb=mix(brew,milk,smoothstep(.15,.85,fo)); diffuseColor.rgb=mix(diffuseColor.rgb,vec3(.55,.27,.10),edge*.55);`)
      .replace('#include <normal_fragment_maps>', `
        { float e=.0035; float gx=foamAt(vC+vec2(e,0.))-foamAt(vC-vec2(e,0.)), gy=foamAt(vC+vec2(0.,e))-foamAt(vC-vec2(0.,e));
          vec3 bump=vec3(-gx,0.,gy)*.55; normal=normalize(normal+(viewMatrix*vec4(bump,0.)).xyz); }`);
  };
  const disc = new THREE.CircleGeometry(2.55, 128); disc.rotateX(-Math.PI / 2);
  const coffee = add(new THREE.Mesh(disc, cm), cup); coffee.position.y = 2.62; coffee.receiveShadow = true;
}

// ---- camera: shots drift a little, and moves blend one drifting shot into the next
const v = (x, y, z) => new THREE.Vector3(x, y, z);
const MID = SCREEN.y + SCREEN.h / 2;
const SHOTS = [
  { a: 0, b: 1.95, p: [v(2.6, 8.2, 15.6), v(2.1, 8.0, 14.4)], l: [v(1.75, 7.75, -6.5), v(1.75, 7.6, -6.5)], ap: .1 },
  { a: 2.4, b: 4.45, move: 1.72, p: [v(-2.4, 14.6, 9.0), v(-1.3, 14.0, 8.6)], l: [v(-.75, .9, -.75), v(-.75, .9, -.8)], ap: .08 },
  { a: 4.95, b: 5.35, move: 4.42, p: [v(-2.9, 4.5, 11.8), v(-2.8, 4.5, 12.1)], l: [v(-2.7, 3.6, -6.5), v(-2.7, 3.6, -6.5)], ap: .1 },
  { a: 5.95, b: 7.45, move: 5.3, p: [v(0, 7.9, 23.6), v(0, 7.8, 22.8)], l: [v(0, 8.05, -6.5), v(0, 7.95, -6.5)], ap: .12 },
  { a: 8.0, b: 8.84, move: 7.42, p: [v(-6.9, 12.6, 11.6), v(-6.6, 12.0, 11.2)], l: [v(-4.6, .8, 2.9), v(-4.6, .8, 2.8)], ap: .07 },
  { a: 9.55, b: 9.75, move: 8.86, p: [v(-3.6, 5.6, 15.2), v(-3.5, 5.55, 15.1)], l: [v(-1.9, 4.1, -6.5), v(-1.8, 4.1, -6.5)], ap: .12 },
  { a: 10.75, b: 10.95, move: 9.75, soft: true, p: [v(2.7, 5.5, 14.9), v(2.35, 5.6, 15.25)], l: [v(1.2, 4.1, -6.5), v(1.1, 4.16, -6.5)], ap: .12 },
  { a: 11.6, b: 14.0, move: 10.95, p: [v(.9, 8.1, 23.4), v(-.2, 8.0, 22.8)], l: [v(0, 8.0, -6.5), v(0, 7.95, -6.5)], ap: .12 },
  { a: 14.7, b: T.cutIn, move: 14.0, p: [v(1.8, 5.9, 18.0), v(1.3, 5.8, 17.2)], l: [v(.95, 4.9, -6.5), v(.95, 4.8, -6.5)], ap: .12 },
  { a: T.cutIn, b: T.cutOut, cut: true, p: [v(-5.2, 8.6, 9.2), v(-5.4, 8.2, 8.7)], l: [v(-5.9, .8, .9), v(-5.9, .8, .85)], ap: .07 },
  { a: T.cutOut, b: 18.45, cut: true, p: [v(-1.0, 5.6, 16.8), v(2.2, 5.6, 16.4)], l: [v(.8, 4.5, -6.5), v(.95, 4.5, -6.5)], ap: .12 },
  { a: 19.0, b: 20.25, move: 18.4, p: [v(.8, 8.1, 23.4), v(.2, 8.0, 23.0)], l: [v(0, 8.0, -6.5), v(0, 7.95, -6.5)], ap: .12 },
  { a: 20.9, b: 22.25, move: 20.25, p: [v(-.4, 6.4, 22.0), v(.5, 6.2, 21.0)], l: [v(0, 5.7, -6.5), v(0, 5.6, -6.5)], ap: .1 },
  { a: 22.95, b: T.cup[0], move: 22.2, p: [v(.5, 8.0, 23.3), v(.7, 7.9, 22.9)], l: [v(0, 7.95, -6.5), v(0, 7.95, -6.5)], ap: .12 },
  { a: T.cup[1], b: END, move: T.cup[0], p: [v(CUP.x, 26.4, CUP.z + 6.4), v(CUP.x, 25.2, CUP.z + 5.9)], l: [v(CUP.x, 1.0, CUP.z + 2.1), v(CUP.x, .2, CUP.z + 2.1)], ap: .015 },
];
const at = (s, t) => { const k = (t - s.a) / (s.b - s.a); return { p: s.p[0].clone().lerp(s.p[1], k), l: s.l[0].clone().lerp(s.l[1], k), ap: s.ap }; };
function camera(t) {
  let i = SHOTS.length - 1; while (i > 0 && t < (SHOTS[i].cut ? SHOTS[i].a : SHOTS[i].move)) i--;
  const s = SHOTS[i], here = at(s, t); if (s.cut || !s.move || t >= s.a) return here;
  const k = (s.soft ? ease.soft : ease.inOut)(seg(t, s.move, s.a)), prev = at(SHOTS[i - 1], t);
  return { p: prev.p.lerp(here.p, k), l: prev.l.lerp(here.l, k), ap: mix(prev.ap, here.ap, k) };
}

// ---- everything as a pure function of time
const birth = list => list.map(k => k.t + .03);
const b1 = birth(T.type1), bm = birth(T.type2), b3 = birth(T.type3), old = [...keepText].map(() => -1);
const shiftPos = keys.lshift.position;
function update(t) {
  // wave
  U.uO.value.set(shiftPos.x, 1, shiftPos.z);
  const second = t >= T.wave2, w0 = second ? T.wave2 : T.wave1, k = clamp((t - w0) / 1.25); U.uR.value = t < w0 ? 0 : .2 + 46 * (.35 * k + .65 * k * k);
  U.uFrom.value = second ? 1 : 0; U.uTo.value = second ? 0 : 1; if (t < T.wave1) U.uTo.value = 0;
  const light = second ? 1 - ease.soft(clamp(k * 1.5)) : ease.soft(clamp((t - T.wave1) / .8));
  scene.environmentIntensity = mix(.6, .62, light); key.intensity = mix(3300, 1750, light); glow.intensity = mix(.5, .9, light); gradeOut.uniforms.uVig.value = gradeView.uniforms.uVig.value = mix(.5, .16, light); glow.color.set(light > .5 ? '#fff3e0' : '#ffcf9a');

  // keys
  for (const k of Object.values(keys)) {
    let d = 0, g = 0; for (const h of k.userData.hits) { const s = t - h; if (s > -.045 && s < .5) { d = Math.max(d, s < 0 ? ease.soft(1 + s / .045) : 1 - ease.out(clamp((s - .035) / .11))); g = Math.max(g, s < 0 ? 1 + s / .045 : 1 - clamp((s - .12) / .35)); } }
    k.position.y = k.userData.y - .24 * d; k.userData.press.value = k === keys.lshift ? 0 : t < T.wave1 ? g : g * .8;
  }

  // threads
  const s1 = ease.inOut(seg(t, ...T.swipe1)), s2 = ease.inOut(seg(t, ...T.swipe2));
  mom.g.position.x = (s1 - s2) * 16; dev.g.position.x = (s1 - 1) * 16 - s2 * 16;
  mom.g.visible = Math.abs(mom.g.position.x) < 15.9; dev.g.visible = Math.abs(dev.g.position.x) < 15.9;
  for (const b of [...mom.made, ...dev.made]) { const s = clamp((t - b.userData.t) / .3); b.visible = s > 0; b.scale.setScalar(Math.max(.001, mix(.4, 1, ease.back(s)))); }
  dots.visible = t > T.dots[0] && t < T.dots[1]; dots.scale.setScalar(mix(.4, 1, ease.back(clamp((t - T.dots[0]) / .25))));
  for (let i = 0; i < 3; i++) dots.children[i + 1].position.y = .13 * Math.max(0, Math.sin((t - T.dots[0]) * 9 - i * .9));

  // first message
  const f1 = seg(t, ...T.flip1); L1.pose(t, b1, f1); M1.pose(t, bm, 0);
  const go = ease.inOut(seg(t, T.send + .03, T.send + .45)), W1 = (L1.bl.width + M1.bl.width) * EM, sc = mix(1, .72, go);
  for (const L of [L1, M1]) { L.g.scale.set(sc, sc, 1); const px = Rx - W1, tx = -6.95 + .5; L.g.position.set(mix(0, tx - px * .72, go), mix(0, Y(4.3) - Y(.84) * .72, go), 0); }
  const sw = W1 * .72 + 1, sx = -6.95 + sw / 2; sent.visible = go > .02; sent.scale.set(mix(sw * .9, sw, go), mix(1.0, 1.32, go), 1); sent.material.uniforms.uSize.value.set(sent.scale.x, sent.scale.y); sent.material.uniforms.uOp.value = ease.soft(clamp(go * 1.6));
  sent.position.set(mix(Rx - W1 / 2, sx, go), mix(Y(1.15), Y(4.55), go), Z + .05);

  // second message
  const f2 = seg(t, ...T.flip2); K2.pose(t, old, 0); L2.pose(t, b3, f2, { dir: -.75 });

  // caret
  const typing = [...T.type1, ...T.type2, ...T.type3].some(k => t > k.t - .05 && t < k.t + .3), on = typing || (t * 1.0) % 1.06 < .6; let cx, cy = .84, base = mom.g.position.x;
  const n = l => l.filter(b => t >= b).length, adv = (l, c) => l.slice(0, c).reduce((s, g) => s + g.a, 0) * EM;
  if (t < T.swipe1[0] + .3 || t > T.swipe2[0] + .3) {
    if (t < T.flip1[0]) cx = Lx + adv(L1.fl, n(b1)) + .08; else if (t < T.send) { cx = Rx - adv(L1.bl, L1.n) - adv(M1.bl, n(bm)) - .08; } else cx = Rx - .05;
  } else { base = dev.g.position.x; cx = f2 <= 0 ? Rx - adv(L2.fl, n(b3)) - .08 : Rx - L2.bl.width * EM - .08; if (f2 >= 1) cx = Rx + .09; }
  const flipping = (f1 > 0 && f1 < 1) || (f2 > 0 && f2 < 1);
  caret.visible = on && !flipping && !(t > T.send && t < T.send + .5); caret.position.set(base + cx, Y(cy + .37), Z + .12);

  // thoughts rising off the keys
  thought.g.visible = t > 2.3 && t < 5.2;
  if (thought.g.visible) for (const { m, x, from, t: born } of thought.u) {
    const a = clamp((t - born) / .42), e = ease.out(a), gone = ease.soft(seg(t, 4.5, 4.95)); m.visible = a > 0 && gone < 1;
    m.position.set(mix(from.x + .2, x - .75, e), mix(1.25, 2.5, e) + gone * 1.2, mix(from.z + .2, -2.75, e)); m.rotation.x = -.85; const s = thought.size * mix(.3, 1, ease.back(a)) * (1 - gone * .15); m.scale.setScalar(s); thought.g.userData.mat.uniforms.uOp.value = 1 - gone;
  }
  for (const s of signs) s.pose(t);
  cup.visible = true; foamU.uT.value = ease.soft(seg(t, ...T.foam)); foamU.uSpin.value = t * .12;
}

// ---- accumulation renderer: every sample moves the camera lens, the lamp and the clock a little
const rt = new THREE.WebGLRenderTarget(W, H, { type: THREE.HalfFloatType, samples: 0 });
const acc = new THREE.WebGLRenderTarget(W, H, { type: THREE.FloatType, minFilter: THREE.NearestFilter, magFilter: THREE.NearestFilter, depthBuffer: false });
const out = new THREE.WebGLRenderTarget(W, H, { type: THREE.UnsignedByteType, depthBuffer: false });
renderer.getContext().getExtension('EXT_float_blend');
const quadCam = new THREE.OrthographicCamera(-1, 1, 1, -1, 0, 1), quadS = new THREE.Scene(), quad = new THREE.Mesh(new THREE.PlaneGeometry(2, 2)); quadS.add(quad); quad.frustumCulled = false;
const vs = 'varying vec2 vUv; void main(){ vUv=uv; gl_Position=vec4(position.xy,0.,1.); }';
const addMat = new THREE.ShaderMaterial({ uniforms: { m: { value: rt.texture }, k: { value: 1 } }, vertexShader: vs, fragmentShader: 'varying vec2 vUv; uniform sampler2D m; uniform float k; void main(){ gl_FragColor=vec4(min(texture2D(m,vUv).rgb,vec3(6.))*k,1.); }', blending: THREE.CustomBlending, blendSrc: THREE.OneFactor, blendDst: THREE.OneFactor, blendEquation: THREE.AddEquation, depthTest: false, depthWrite: false });
const gradeFS = flip => `varying vec2 vUv; uniform sampler2D m; uniform float uSeed,uVig;
  float h(vec2 p){ return fract(sin(dot(p,vec2(12.9898,78.233))+uSeed)*43758.5453); }
  vec3 shoulder(vec3 x){ return mix(x, .8+.2*(1.-exp(-(x-.8)/.13)), step(.8,x)); }
  vec3 srgb(vec3 c){ return mix(c*12.92, 1.055*pow(c,vec3(1./2.4))-.055, step(.0031308,c)); }
  void main(){ vec2 u=vUv; ${flip ? 'u.y=1.-u.y;' : ''} vec3 c=texture2D(m,u).rgb; vec2 q=vUv-.5; c*=1.-uVig*smoothstep(.35,.85,length(q)); c=srgb(clamp(shoulder(c),0.,1.)); c+=(h(gl_FragCoord.xy)-.5)/255.*1.6; gl_FragColor=vec4(c,1.); }`;
const grade = f => new THREE.ShaderMaterial({ uniforms: { m: { value: acc.texture }, uSeed: { value: 0 }, uVig: { value: .4 } }, vertexShader: vs, fragmentShader: gradeFS(f), depthTest: false, depthWrite: false });
const gradeOut = grade(true), gradeView = grade(false);
const r2 = (i, d) => { const g = [.7548776662, .5698402910, .8191725134, .6710436067, .5497004779, .4501][d]; return (.5 + g * (i + 1)) % 1; };
const disk = (a, b) => { const r = Math.sqrt(a), p = b * Math.PI * 2; return [r * Math.cos(p), r * Math.sin(p)]; };
const right = new THREE.Vector3(), up = new THREE.Vector3();
function renderFrame(t, N, view = false) {
  renderer.setRenderTarget(acc); renderer.setClearColor(0, 0); renderer.clear();
  for (let i = 0; i < N; i++) {
    const ts = t + (i + .5) / N * .5 / FPS; update(ts); const c = camera(ts);
    cam.position.copy(c.p); cam.lookAt(c.l); cam.updateMatrixWorld(); right.setFromMatrixColumn(cam.matrixWorld, 0); up.setFromMatrixColumn(cam.matrixWorld, 1);
    const [a, b] = disk(r2(i, 0), r2(i, 1)); cam.position.addScaledVector(right, a * c.ap).addScaledVector(up, b * c.ap); cam.lookAt(c.l);
    cam.setViewOffset(W, H, r2(i, 2) - .5, r2(i, 3) - .5, W, H);
    const [lx, ly] = disk(r2(i, 4), r2(i, 5)); const focus = c.l.x > 9 ? CUP.x : 0;
    key.position.set(KEY.x + focus + lx * 2.6, KEY.y, KEY.z + ly * 2.6); key.target.position.set(focus, 2, focus ? 3 : -2); key.target.updateMatrixWorld();
    renderer.setRenderTarget(rt); renderer.setClearColor(P.wall[0], 1); renderer.clear(); renderer.render(scene, cam);
    addMat.uniforms.k.value = 1 / N; quad.material = addMat; renderer.setRenderTarget(acc); renderer.autoClear = false; renderer.render(quadS, quadCam); renderer.autoClear = true;
  }
  const g = view ? gradeView : gradeOut; g.uniforms.uSeed.value = (t * 60) % 97; quad.material = g; renderer.setRenderTarget(view ? null : out); renderer.render(quadS, quadCam);
}
const buf = new Uint8Array(W * H * 4);
window.still = (t, N = 24) => { renderFrame(t, N, true); return renderer.domElement.toDataURL('image/png'); };
window.range = async (from, to, step, N, url) => {
  for (let f = from; f < to; f += step) { renderFrame(f / FPS, N); renderer.readRenderTargetPixels(out, 0, 0, W, H, buf); await fetch(url, { method: 'POST', body: buf }); }
};
window.info = () => renderer.info.render;
window.ready = true;
