import * as THREE from 'three';
import * as opentype from 'opentype';

export const clamp = (x, a = 0, b = 1) => Math.min(b, Math.max(a, x));
export const seg = (t, a, b) => clamp((t - a) / (b - a));
export const mix = (a, b, k) => a + (b - a) * k;
export const ease = {
  inOut: k => k < .5 ? 8 * k ** 4 : 1 - (-2 * k + 2) ** 4 / 2,
  soft: k => k * k * (3 - 2 * k),
  out: k => 1 - (1 - k) ** 4,
  in: k => k ** 3,
  back: k => { const c = 1.5; return 1 + (c + 1) * (k - 1) ** 3 + c * (k - 1) ** 2; },
};

// ---- palette, all taken from the app icon's coffee browns. [dark world, light world]
const c = h => new THREE.Color(h);
export const P = {
  desk: [c('#2a170f'), c('#e6cfae')], wall: [c('#3d2419'), c('#f3e2c9')], body: [c('#1a0e09'), c('#d3b48b')],
  cap: [c('#5a392a'), c('#fbf0e0')], legend: [c('#fbeeda'), c('#4a2e21')],
  screen: [c('#1b0f0a'), c('#fffaf1')], bar: [c('#2b1a12'), c('#f6e8d2')], field: [c('#3a2419'), c('#f1e0c6')],
  inB: [c('#4a2e21'), c('#f0dec3')], outB: [c('#8a5529'), c('#eebd80')], ink: [c('#fdf3e3'), c('#3b2318')],
  dim: [c('#a98a70'), c('#9a7a5f')], sign: [c('#fdf0dc'), c('#2f1a10')],
  caramel: [c('#e0954a'), c('#c9772c')],
};

// ---- the wave that turns one world into the other
export const U = { uR: { value: 0 }, uO: { value: new THREE.Vector3() }, uFrom: { value: 0 }, uTo: { value: 1 } };
export const WAVE = /* glsl */`
uniform float uR, uFrom, uTo; uniform vec3 uO;
float waveD(vec3 p){
  float w = .55*sin(p.x*.9+p.z*.7)+.4*sin(p.x*1.7-p.y*1.1+p.z*1.3+2.)+.22*sin(p.y*2.3+p.x*3.1)+.16*sin(p.z*3.7-p.x*2.2+1.);
  float d = distance(p,uO); return d + w*smoothstep(.3,4.,d) - uR;
}
float theme(float d){ return mix(uTo,uFrom,smoothstep(-.02,.02,d)); }
float crema(float d){ return smoothstep(-.55,-.1,d)*(1.-smoothstep(-.02,.02,d))*step(.001,uR); }
`;

/** Patches a lit material so its colour lives in both worlds. */
export function duo(mat, [a, b], extra = {}) {
  mat.onBeforeCompile = s => {
    Object.assign(s.uniforms, U, { uA: { value: a }, uB: { value: b }, uCr: { value: P.caramel[0] }, uGlow: extra.glow ?? { value: 0 } });
    s.vertexShader = s.vertexShader.replace('#include <common>', '#include <common>\nvarying vec3 vWP;')
      .replace('#include <project_vertex>', '#include <project_vertex>\nvWP=(modelMatrix*vec4(transformed,1.)).xyz;');
    s.fragmentShader = s.fragmentShader.replace('#include <common>', `#include <common>\nvarying vec3 vWP; uniform vec3 uA,uB,uCr; uniform float uGlow;\n${WAVE}`)
      .replace('#include <map_fragment>', `float wd=waveD(vWP); float th=theme(wd); float cr=crema(wd); diffuseColor.rgb=mix(mix(uA,uB,th),uCr,cr*.85);`)
      .replace('#include <emissivemap_fragment>', `totalEmissiveRadiance += uCr*cr*.5 + diffuseColor.rgb*${(extra.lit ?? 0).toFixed(3)} + uCr*uGlow;`);
  };
  mat.customProgramCacheKey = () => 'duo' + (extra.lit ?? 0);
  return mat;
}

/** Self-lit flat material for everything on the display. */
export function flat([a, b], { map = null, clip = true, opacity = 1, round = null } = {}) {
  return new THREE.ShaderMaterial({
    transparent: true, depthWrite: false,
    uniforms: { ...U, uA: { value: a }, uB: { value: b }, uCr: { value: P.caramel[0] }, uMap: { value: map }, uOp: { value: opacity }, uSize: { value: new THREE.Vector2(1, 1) }, uRad: { value: round ?? 0 } },
    defines: { ...(map ? { MAP: 1 } : {}), ...(clip ? { CLIP: 1 } : {}), ...(round != null ? { ROUND: 1 } : {}) },
    vertexShader: 'varying vec3 vWP; varying vec2 vUv; void main(){ vUv=uv; vec4 w=modelMatrix*vec4(position,1.); vWP=w.xyz; gl_Position=projectionMatrix*viewMatrix*w; }',
    fragmentShader: `varying vec3 vWP; varying vec2 vUv; uniform vec3 uA,uB,uCr; uniform sampler2D uMap; uniform float uOp,uRad; uniform vec2 uSize; ${WAVE}
      void main(){
        #ifdef CLIP
          if(abs(vWP.x)>${(SCREEN.w / 2).toFixed(3)}) discard;
        #endif
        float a=uOp;
        #ifdef MAP
          a*=texture2D(uMap,vUv).r;
        #endif
        #ifdef ROUND
          vec2 q=abs((vUv-.5)*uSize)-uSize*.5+uRad; float sd=length(max(q,0.))+min(max(q.x,q.y),0.)-uRad; float aa=fwidth(sd); a*=1.-smoothstep(-aa,aa,sd);
        #endif
        if(a<.004) discard;
        float d=waveD(vWP); vec3 col=mix(mix(uA,uB,theme(d)),uCr,crema(d)*.9);
        gl_FragColor=vec4(col,a);
      }`,
  });
}
export const SCREEN = { w: 15, h: 9.6, y: 1.5, z: -6.5 };

// ---- type
export const fonts = {};
export async function loadFonts() {
  for (const [name, file] of [['he7', 'rubik-hebrew-700'], ['la7', 'rubik-latin-700'], ['he5', 'rubik-hebrew-500'], ['la5', 'rubik-latin-500'],
    ['heK', 'karantina-hebrew-700'], ['laK', 'karantina-latin-700'], ['heG', 'gveret-levin-hebrew-400'], ['laG', 'gveret-levin-latin-400']])
    fonts[name] = opentype.parse(await (await fetch(`/fonts/${file}.ttf`)).arrayBuffer());
  for (const [fam, f, w] of [['Rubik', 'rubik', 500], ['Rubik', 'rubik', 700], ['Karantina', 'karantina', 700], ['Gveret', 'gveret-levin', 400]])
    for (const [sub, r] of [['hebrew', 'U+0590-05FF'], ['latin', 'U+0000-024F,U+2000-22FF']]) {
      const ff = new FontFace(fam, `url(/fonts/${f}-${sub}-${w}.ttf)`, { weight: w, unicodeRange: r }); document.fonts.add(await ff.load());
    }
}
const isHe = ch => /[\u0590-\u05ff]/.test(ch);
function glyph(ch, face) {
  const order = isHe(ch) ? ['he', 'la'] : ['la', 'he'];
  for (const o of order) { const f = fonts[o + face], g = f.charToGlyph(ch); if (g.index) return { f, g }; }
  return { f: fonts['la' + face], g: fonts['la' + face].charToGlyph(' ') };
}
const geoCache = new Map();
/** One extruded letter, pivoting on the middle of its own width. 1 unit = 1 em. */
export function letterGeo(ch, face, depth) {
  const key = ch + face + depth;
  if (geoCache.has(key)) return geoCache.get(key);
  const { f, g } = glyph(ch, face), s = 1 / f.unitsPerEm, path = new THREE.ShapePath();
  for (const k of g.path.commands) {
    if (k.type === 'M') path.moveTo(k.x * s, k.y * s);
    else if (k.type === 'L') path.lineTo(k.x * s, k.y * s);
    else if (k.type === 'Q') path.quadraticCurveTo(k.x1 * s, k.y1 * s, k.x * s, k.y * s);
    else if (k.type === 'C') path.bezierCurveTo(k.x1 * s, k.y1 * s, k.x2 * s, k.y2 * s, k.x * s, k.y * s);
  }
  const geo = new THREE.ExtrudeGeometry(path.toShapes(), { depth, bevelEnabled: false, curveSegments: 10 });
  geo.translate(-g.advanceWidth * s / 2, 0, -depth / 2);
  geoCache.set(key, geo);
  return geo;
}
export const advance = (ch, face) => { const { f, g } = glyph(ch, face); return g.advanceWidth / f.unitsPerEm; };

/** Visual x-centres (in em, line starting at 0, growing right) for a line made of direction runs. Returned in logical order. */
export function layout(text, face, rtl) {
  // Runs: split into Hebrew / Latin stretches; neutrals join the base direction unless inside a Latin stretch.
  const chars = [...text], lv = chars.map(ch => isHe(ch) ? 1 : /[A-Za-z0-9]/.test(ch) ? 0 : null);
  for (let i = 0; i < chars.length; i++) if (lv[i] === null) {
    let p = i - 1, n = i + 1; while (p >= 0 && lv[p] === null) p--; while (n < chars.length && lv[n] === null) n++;
    lv[i] = p >= 0 && n < chars.length && lv[p] === lv[n] && lv[p] !== 2 ? lv[p] : (rtl ? 1 : 0);
  }
  const runs = []; chars.forEach((ch, i) => { const r = runs.at(-1); if (r && r.lv === lv[i]) r.idx.push(i); else runs.push({ lv: lv[i], idx: [i] }); });
  const visual = []; for (const r of rtl ? [...runs].reverse() : runs) visual.push(...(r.lv === 1 ? [...r.idx].reverse() : r.idx));
  const out = new Array(chars.length); let x = 0;
  for (const i of visual) { const a = advance(chars[i], face); out[i] = { ch: chars[i], x: x + a / 2, a }; x += a; }
  out.width = x;
  return out;
}

/** Flat texture with a line of text, for things that never move letter by letter. */
export function textPlane(text, size, pair, { weight = 700, family = 'Rubik', rtl = true, opts = {} } = {}) {
  const px = 150, cv = document.createElement('canvas'), g = cv.getContext('2d'), font = `${weight} ${px}px ${family}`;
  g.font = font; g.direction = rtl ? 'rtl' : 'ltr';
  const w = Math.ceil(g.measureText(text).width) + 24, h = Math.ceil(px * 1.5);
  cv.width = w; cv.height = h; g.fillStyle = '#000'; g.fillRect(0, 0, w, h);
  g.font = font; g.direction = rtl ? 'rtl' : 'ltr'; g.textAlign = 'center'; g.textBaseline = 'alphabetic'; g.fillStyle = '#fff'; g.fillText(text, w / 2, h * .68);
  const tex = new THREE.CanvasTexture(cv); tex.anisotropy = 16; tex.generateMipmaps = true; tex.minFilter = THREE.LinearMipmapLinearFilter;
  const m = new THREE.Mesh(new THREE.PlaneGeometry(w / px * size, h / px * size), flat(pair, { map: tex, ...opts }));
  m.userData.w = (w - 24) / px * size;
  return m;
}

/** Solid letters: theme-coloured faces, caramel edges that only show while they turn. */
export function letterMat([a, b], clip = false) {
  return new THREE.ShaderMaterial({
    transparent: true, uniforms: { ...U, uA: { value: a }, uB: { value: b }, uCr: { value: P.caramel[0] }, uOp: { value: 1 } }, defines: clip ? { CLIP: 1 } : {},
    vertexShader: 'varying vec3 vWP,vN,vW; void main(){ vN=normal; vW=normalize(mat3(modelMatrix)*normal); vec4 w=modelMatrix*vec4(position,1.); vWP=w.xyz; gl_Position=projectionMatrix*viewMatrix*w; }',
    fragmentShader: `varying vec3 vWP,vN,vW; uniform vec3 uA,uB,uCr; uniform float uOp; ${WAVE}
      void main(){
        #ifdef CLIP
          if(abs(vWP.x)>${(SCREEN.w / 2).toFixed(3)}) discard;
        #endif
        if(uOp<.01) discard;
        float d=waveD(vWP); vec3 face=mix(uA,uB,theme(d)); float f=step(.5,abs(vN.z));
        float l=.62+.38*max(dot(normalize(vW),normalize(vec3(-.35,.45,.82))),0.);
        vec3 col=mix(uCr*(.35+.65*l),face*mix(l,1.,smoothstep(.9,1.,abs(vW.z))),f);
        gl_FragColor=vec4(mix(col,uCr,crema(d)*.8*f),uOp);
      }` });
}
