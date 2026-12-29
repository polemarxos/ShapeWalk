import * as THREE from 'three';
import { OrbitControls } from 'three/examples/jsm/controls/OrbitControls.js';
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js';
import { SparkRenderer, SplatMesh } from '@sparkjsdev/spark';

const host = window.chrome && window.chrome.webview;
const send = m => host ? host.postMessage(m) : (window.sent = window.sent || []).push(m);
const hint = document.getElementById('hint'), size = document.getElementById('size');

const renderer = new THREE.WebGLRenderer({ antialias: true, preserveDrawingBuffer: false });
renderer.setPixelRatio(Math.min(2, window.devicePixelRatio));
document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(40, 1, 0.005, 60);
camera.position.set(1.3, 1.0, 1.9);
const orbit = new OrbitControls(camera, renderer.domElement);
orbit.enableDamping = true; orbit.dampingFactor = 0.12; orbit.target.set(0, 0.35, 0);
orbit.minDistance = 0.05; orbit.maxDistance = 20;

const sun = new THREE.DirectionalLight(0xffffff, 2.2), sky = new THREE.HemisphereLight(0xffffff, 0x8890a0, 1.4);
sun.position.set(2, 3, 2.5); scene.add(sky); camera.add(sun); scene.add(camera);
let grid = null, model = null, splat = null, spark = null, look = 'photo', dark = true, dirty = true;
const originals = new Map();
const clay = new THREE.MeshStandardMaterial({ color: 0xb9bec8, roughness: 0.85, side: THREE.DoubleSide });
const wire = new THREE.MeshStandardMaterial({ color: 0x9fc4ea, wireframe: true, side: THREE.DoubleSide });

function theme(d) {
  dark = d;
  scene.background = new THREE.Color(d ? 0x12151c : 0xf1f3f7);
  document.body.className = d ? '' : 'light';
  if (grid) { scene.remove(grid); grid.geometry.dispose(); grid.material.dispose(); }
  grid = new THREE.GridHelper(3, 30, d ? 0x3a4458 : 0xb4bccb, d ? 0x222936 : 0xd9dee7);
  grid.position.y = -0.0005;
  scene.add(grid); dirty = true;
}
theme(true);

function resize() {
  renderer.setSize(window.innerWidth, window.innerHeight);
  camera.aspect = window.innerWidth / Math.max(1, window.innerHeight);
  camera.updateProjectionMatrix(); dirty = true;
}
window.addEventListener('resize', resize); resize();
orbit.addEventListener('change', () => dirty = true);

function drop(o) {
  if (!o) return;
  scene.remove(o);
  o.traverse(n => {
    if (n.geometry) n.geometry.dispose();
    const m = originals.get(n);
    if (m) { if (m.map) m.map.dispose(); m.dispose(); originals.delete(n); }
  });
}

function applyLook() {
  const showSplat = look === 'splat' && splat;
  if (splat) splat.visible = !!showSplat;
  if (model) {
    model.visible = !showSplat;
    model.traverse(n => { if (n.isMesh) n.material = look === 'shape' ? clay : look === 'wire' ? wire : originals.get(n); });
  }
  if (grid) grid.visible = !showSplat;
  dirty = true;
}

function box() { return model ? new THREE.Box3().setFromObject(model) : new THREE.Box3(); }

function frame() {
  const b = box(); if (b.isEmpty()) return;
  const c = b.getCenter(new THREE.Vector3()), r = b.getSize(new THREE.Vector3()).length() / 2;
  const dir = camera.position.clone().sub(orbit.target).normalize();
  const fit = r / Math.sin(THREE.MathUtils.degToRad(camera.fov / 2)) / Math.min(1, camera.aspect);
  orbit.target.copy(c); camera.position.copy(c).addScaledVector(dir, fit * 1.02);
  orbit.update(); dirty = true;
}

async function load(url, keep) {
  const g = await new GLTFLoader().loadAsync(url);
  drop(model); model = g.scene; scene.add(model);
  model.traverse(n => {
    if (!n.isMesh) return;
    // the photos already have light and shadow in them, so they are shown as they are
    const m = n.material, plain = new THREE.MeshBasicMaterial({ map: m.map, color: m.color, vertexColors: m.vertexColors, side: THREE.DoubleSide });
    if (m.map) m.map.anisotropy = 8;
    originals.set(n, plain);
  });
  applyLook(); setMode('view');
  if (!keep) frame();
  send({ type: 'loaded' });
}

// the splats keep the engine's own place and size (z up); they are only turned upright and brought into view
async function loadSplat(url) {
  if (splat) { scene.remove(splat); splat.dispose(); splat = null; }
  if (!url) { applyLook(); return; }
  if (!spark) { spark = new SparkRenderer({ renderer }); scene.add(spark); }
  const s = new SplatMesh({ url });
  await s.initialized;
  const xs = [[], [], []], step = Math.max(1, Math.floor(s.numSplats / 20000));
  let i = 0;
  s.forEachSplat((_, c, _s, _q, o) => { if (i++ % step === 0 && o > 0.3) { xs[0].push(c.x); xs[1].push(c.z); xs[2].push(-c.y); } });
  if (xs[0].length) {
    const q = (a, t) => a.sort((x, y) => x - y)[Math.floor((a.length - 1) * t)];
    const lo = xs.map(a => q(a, 0.03)), hi = xs.map(a => q(a, 0.97)), k = 1 / Math.max(1e-9, hi[0] - lo[0], hi[1] - lo[1], hi[2] - lo[2]);
    s.scale.setScalar(k);
    s.position.set(-(lo[0] + hi[0]) / 2 * k, -lo[1] * k, -(lo[2] + hi[2]) / 2 * k);
  }
  s.rotation.x = -Math.PI / 2;
  splat = s; scene.add(s); applyLook();
  send({ type: 'splatLoaded', count: s.numSplats });
}

// ---- marks on the model ----
const marks = new THREE.Group(); scene.add(marks);
let mode = 'view', picks = [], needed = 0;
const ray = new THREE.Raycaster(), mouse = new THREE.Vector2();
const markMat = new THREE.MeshBasicMaterial({ color: 0xff4d6d, depthTest: false }), lineMat = new THREE.LineBasicMaterial({ color: 0xff4d6d, depthTest: false });
const handleMat = new THREE.MeshBasicMaterial({ color: 0x2f86d6, depthTest: false }), hotMat = new THREE.MeshBasicMaterial({ color: 0xffb020, depthTest: false });
const ball = new THREE.SphereGeometry(1, 16, 12);
let cut = null, handles = [], drag = null, frameLines = null;

function clearMarks() {
  while (marks.children.length) { const c = marks.children[0]; marks.remove(c); if (c.geometry !== ball && c.geometry) c.geometry.dispose(); }
  picks = []; handles = []; cut = null; drag = null; frameLines = null; dirty = true;
}
function setMode(m, text) {
  clearMarks(); mode = m; needed = m === 'floor' ? 3 : m === 'measure' ? 2 : 0;
  hint.textContent = text || ''; hint.style.display = text ? 'block' : 'none';
  renderer.domElement.style.cursor = needed ? 'crosshair' : 'default';
  if (m !== 'view' && look === 'splat') { look = 'photo'; applyLook(); send({ type: 'look', look }); }
  if (m === 'box') startBox();
}
function at(e) {
  const r = renderer.domElement.getBoundingClientRect();
  mouse.set((e.clientX - r.left) / r.width * 2 - 1, 1 - (e.clientY - r.top) / r.height * 2);
  ray.setFromCamera(mouse, camera);
}
function addPick(p) {
  const s = new THREE.Mesh(ball, markMat); s.position.copy(p); s.renderOrder = 9; s.userData.px = 6; marks.add(s); picks.push(p.clone());
  if (picks.length > 1) {
    const pts = needed === 3 && picks.length === 3 ? [...picks, picks[0]] : picks;
    const l = new THREE.Line(new THREE.BufferGeometry().setFromPoints(pts), lineMat); l.renderOrder = 8; marks.add(l);
  }
  dirty = true;
  if (picks.length === needed) { const t = mode; mode = 'done'; send({ type: 'picked', mode: t, points: picks.map(q => [q.x, q.y, q.z]) }); }
}

const axes = ['x', 'y', 'z'];
function startBox() {
  const b = box(); if (b.isEmpty()) return;
  b.expandByScalar(0.01); cut = b;
  for (const a of axes) for (const side of ['min', 'max']) {
    const h = new THREE.Mesh(ball, handleMat); h.userData = { a, side, px: 9 }; h.renderOrder = 9; marks.add(h); handles.push(h);
  }
  const g = new THREE.BufferGeometry().setAttribute('position', new THREE.BufferAttribute(new Float32Array(72), 3));
  frameLines = new THREE.LineSegments(g, new THREE.LineBasicMaterial({ color: 0x2f86d6, depthTest: false })); frameLines.renderOrder = 8; frameLines.frustumCulled = false; marks.add(frameLines);
  drawBox();
}
function drawBox() {
  const c = cut.getCenter(new THREE.Vector3());
  for (const h of handles) { h.position.copy(c); h.position[h.userData.a] = cut[h.userData.side][h.userData.a]; }
  const p = frameLines.geometry.attributes.position, { min: l, max: u } = cut; let n = 0;
  const seg = (a, b) => { p.setXYZ(n++, ...a); p.setXYZ(n++, ...b); };
  for (const y of [l.y, u.y]) { seg([l.x, y, l.z], [u.x, y, l.z]); seg([u.x, y, l.z], [u.x, y, u.z]); seg([u.x, y, u.z], [l.x, y, u.z]); seg([l.x, y, u.z], [l.x, y, l.z]); }
  for (const x of [l.x, u.x]) for (const z of [l.z, u.z]) seg([x, l.y, z], [x, u.y, z]);
  p.needsUpdate = true;
  // what will be cut away is hidden at once
  const planes = axes.flatMap(a => { const v = new THREE.Vector3(); v[a] = 1; return [new THREE.Plane(v.clone(), -cut.min[a]), new THREE.Plane(v.clone().negate(), cut.max[a])]; });
  renderer.clippingPlanes = []; renderer.localClippingEnabled = true;
  clipAll(planes); dirty = true;
}
function clipAll(planes) { for (const m of [...originals.values(), clay, wire]) { m.clippingPlanes = planes; } }

let down = null;
renderer.domElement.addEventListener('pointerdown', e => {
  down = [e.clientX, e.clientY];
  if (mode !== 'box' || e.button !== 0) return;
  at(e); const hit = ray.intersectObjects(handles)[0]; if (!hit) return;
  const h = hit.object, dir = new THREE.Vector3(); dir[h.userData.a] = 1;
  // the plane through the handle that faces the viewer best and contains the direction of the drag
  const look = camera.getWorldDirection(new THREE.Vector3()), n = look.addScaledVector(dir, -look.dot(dir)).normalize();
  const plane = new THREE.Plane().setFromNormalAndCoplanarPoint(n, h.position), p = ray.ray.intersectPlane(plane, new THREE.Vector3());
  if (!p) return;
  drag = { h, plane, off: h.position[h.userData.a] - p[h.userData.a] }; h.material = hotMat; orbit.enabled = false;
  renderer.domElement.setPointerCapture(e.pointerId); dirty = true;
}, true);
renderer.domElement.addEventListener('pointermove', e => {
  if (!drag) return;
  at(e); const p = ray.ray.intersectPlane(drag.plane, new THREE.Vector3()); if (!p) return;
  const { a, side } = drag.h.userData, v = p[a] + drag.off, gap = 0.005;
  if (side === 'min') cut.min[a] = Math.min(v, cut.max[a] - gap); else cut.max[a] = Math.max(v, cut.min[a] + gap);
  drawBox();
});
renderer.domElement.addEventListener('pointerup', e => {
  if (drag) { drag.h.material = handleMat; drag = null; orbit.enabled = true; dirty = true; return; }
  if (!needed || mode === 'done' || !model || e.button !== 0 || !down || Math.hypot(e.clientX - down[0], e.clientY - down[1]) > 4) return;
  at(e); const hit = ray.intersectObject(model, true)[0]; if (hit) addPick(hit.point);
});

// ---- spinning video: every picture goes to the app, which makes the file ----
async function spin(o) {
  const old = { p: camera.position.clone(), t: orbit.target.clone(), a: camera.aspect }, ratio = renderer.getPixelRatio();
  clearMarks(); grid.visible = false;
  const c = orbit.target.clone(), start = camera.position.clone().sub(c);
  renderer.setPixelRatio(1); renderer.setSize(o.width, o.height, false); camera.aspect = o.width / o.height; camera.updateProjectionMatrix();
  window.spinning = true;
  try {
    for (let i = 0; i < o.frames && window.spinning; i++) {
      camera.position.copy(c).add(start.clone().applyAxisAngle(new THREE.Vector3(0, 1, 0), i / o.frames * Math.PI * 2));
      camera.lookAt(c); camera.updateMatrixWorld();
      if (splat && splat.visible) { await spark.update({ scene, camera }); await new Promise(r => setTimeout(r, 30)); }
      renderer.render(scene, camera);
      const url = renderer.domElement.toDataURL('image/jpeg', 0.95);
      send({ type: 'frame', i, data: url.slice(url.indexOf(',') + 1) });
      await new Promise(r => setTimeout(r, 0));
    }
    send({ type: 'spun', done: !!window.spinning });
  } finally {
    window.spinning = false; renderer.setPixelRatio(ratio); camera.position.copy(old.p); orbit.target.copy(old.t); applyLook(); resize();
  }
}

const tmp = new THREE.Vector3();
renderer.setAnimationLoop(() => {
  if (window.spinning) return;
  if (orbit.update()) dirty = true;
  if (!dirty && !(splat && splat.visible)) return;
  dirty = false;
  for (const m of marks.children) if (m.userData.px) m.scale.setScalar(m.userData.px * 2 * Math.tan(THREE.MathUtils.degToRad(camera.fov / 2)) * tmp.copy(m.position).sub(camera.position).length() / window.innerHeight);
  renderer.render(scene, camera);
});

const commands = {
  load: m => load(m.url, m.keep), splat: m => loadSplat(m.url), theme: m => theme(m.dark), look: m => { look = m.look; applyLook(); },
  mode: m => { clipAll([]); setMode(m.mode, m.hint); }, frame, spin: m => spin(m), stopSpin: () => window.spinning = false,
  box: () => cut && send({ type: 'box', min: cut.min.toArray(), max: cut.max.toArray() }),
  size: m => size.textContent = m.text, clear: () => { drop(model); model = null; if (splat) { scene.remove(splat); splat.dispose(); splat = null; } setMode('view'); size.textContent = ''; dirty = true; }
};
window.command = async m => { try { await commands[m.cmd](m); } catch (e) { send({ type: 'error', cmd: m.cmd, text: String(e && e.message || e) }); } };
if (host) host.addEventListener('message', e => window.command(e.data));
send({ type: 'ready' });
