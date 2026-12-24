// Lighthouse in a storm at dusk. One signal buoy per channel: bigger ring and lamp = more messages, red lamp = that channel has failures.
// Everything here is generated (no downloaded model or picture).
import {
  AdditiveBlending, BackSide, BufferAttribute, BufferGeometry, Color, ConeGeometry, CylinderGeometry, DataTexture, DataUtils, DoubleSide, Group, HalfFloatType, IcosahedronGeometry, InstancedMesh, LatheGeometry, LinearFilter, LinearMipmapLinearFilter, 
  Mesh, MeshBasicMaterial, MeshStandardMaterial, Object3D, PlaneGeometry, PointLight, RedFormat, RepeatWrapping, ShaderMaterial, SphereGeometry, TorusGeometry, Vector2, Vector3,
} from 'three';
import { mergeGeometries } from 'three/examples/jsm/utils/BufferGeometryUtils.js';
import { box, clamp, dirt, noise, normalsOf, paint, pixels, rnd, tint } from './stage.js';

const GLSL = `uniform sampler2D nz; float fbm(vec2 p){ return .74*texture2D(nz,p*.0909).r+.26*texture2D(nz,p*.37+.41).r; } float vn(vec2 p){ return texture2D(nz,p*.31).r; }
  vec3 skyAt(vec3 v,float t,float flash){ float y=max(v.y,0.); float west=pow(max(dot(normalize(v.xz+1e-4),normalize(vec2(-.55,-1.))),0.),3.);
    vec3 c=mix(vec3(.05,.115,.13),vec3(.008,.024,.034),smoothstep(0.,.55,y)); c+=mix(vec3(.05,.10,.10),vec3(.80,.33,.12),west)*exp(-y*15.)*.55;
    vec2 p=v.xz/(y+.16); float w=fbm(p*.85+vec2(t*.021,t*.012)+fbm(p*.5-t*.008)*1.5); float d=smoothstep(.36,.72,w)*smoothstep(0.,.10,y);
    vec3 cl=mix(vec3(.075,.12,.135),vec3(.012,.022,.028),smoothstep(.42,.80,w)); cl+=vec3(.80,.30,.11)*west*exp(-y*5.5)*(1.-smoothstep(.40,.66,w))*.55; cl+=vec3(.55,.75,.82)*flash*smoothstep(.80,.45,w);
    return mix(c,cl,d*.94); }
  vec3 skyLow(vec3 v){ float y=max(v.y,0.); float west=pow(max(dot(normalize(v.xz+1e-4),normalize(vec2(-.55,-1.))),0.),3.); return mix(vec3(.05,.105,.12),vec3(.014,.030,.038),smoothstep(0.,.5,y))+mix(vec3(.05,.10,.10),vec3(.80,.33,.12),west)*exp(-y*12.)*.5; }`; // skyLow: same sky without cloud texture, for reflections
const OUT = '\n#include <tonemapping_fragment>\n#include <colorspace_fragment>\n';
const WAVES = [[0.92, 0.39, 9.5, 0.27], [-0.45, 0.89, 6.1, 0.17], [0.30, 0.95, 3.4, 0.085], [0.8, -0.6, 2.1, 0.04]]; // direction x z, length, height
const swell = (x, z, t) => WAVES.reduce((y, [dx, dz, l, a]) => { const k = 6.2832 / l; return y + a * Math.sin(k * (dx * x + dz * z) - Math.sqrt(9.8 * k) * t * 0.55); }, 0);
const wavesGlsl = WAVES.map(([dx, dz, l, a]) => { const k = 6.2832 / l; return `{ float f=${k.toFixed(4)}*(${dx.toFixed(3)}*p.x+${dz.toFixed(3)}*p.z)-${(Math.sqrt(9.8 * k) * 0.55).toFixed(4)}*t; y+=${a.toFixed(4)}*sin(f); }`; }).join('\n');

function rockGeometry(r, squash, rough) {
  let g = new IcosahedronGeometry(r, 5); const p = g.attributes.position; const a = [rnd() * 9, rnd() * 9, rnd() * 9]; const v = new Vector3();
  const n3 = (x, y, z) => Math.sin(x * 1.7 + a[0]) * Math.cos(y * 2.1 + a[1]) * Math.sin(z * 1.9 + a[2]);
  for (let i = 0; i < p.count; i++) {
    v.fromBufferAttribute(p, i); const u = v.clone().multiplyScalar(1 / r); const cut = Math.round((u.y * 3 + n3(u.x * 2, u.y, u.z * 2)) * 2.2) / 2.2 / 3;
    const k = 1 + rough * (n3(u.x * 1.6, u.y * 1.6, u.z * 1.6) * 0.5 + Math.abs(n3(u.x * 4, u.y * 5, u.z * 4)) * 0.38 + Math.abs(n3(u.z * 11, u.x * 9, u.y * 10)) * 0.16);
    p.setXYZ(i, v.x * k, (v.y * 0.6 + cut * r * 0.4) * k * squash, v.z * k);
  }
  if (g.index) g = g.toNonIndexed(); g.computeVertexNormals(); const q = g.attributes.position; const uv = g.attributes.uv; for (let i = 0; i < q.count; i++) uv.setXY(i, (q.getX(i) + q.getZ(i) * 0.6) / 3.2, (q.getY(i) + q.getZ(i) * 0.35) / 3.2);
  return g;
}

export function build({ scene, camera, key, lamp, redraw }) {
  scene.children.filter((o) => o.material?.type === 'ShadowMaterial').forEach((o) => { o.visible = false; }); // the sea is the floor here
  scene.environmentIntensity = 0.2; key.color.set('#ffb27a'); key.intensity = 1.25; key.position.set(-14, 7, -7); scene.children.filter((o) => o.isHemisphereLight).forEach((o) => { o.color.set('#6f9fae'); o.groundColor.set('#0d1a1c'); o.intensity = 0.5; });
  const fill = new PointLight('#8fc4cc', 42, 60, 1.6); fill.position.set(6, 9, 17); scene.add(fill);
  // one tileable noise texture instead of noise maths per pixel: the sea costs a fifth of the GPU time
  const nz = { value: null }; { const n = noise(512, 8, 6); let lo = 1; let hi = 0; for (const v of n) { lo = Math.min(lo, v); hi = Math.max(hi, v); } const t = new DataTexture(Uint16Array.from(n, (v) => DataUtils.toHalfFloat(((v - lo) / (hi - lo)) * 0.86 + 0.07)), 512, 512, RedFormat, HalfFloatType); t.wrapS = t.wrapT = RepeatWrapping; t.magFilter = LinearFilter; t.minFilter = LinearMipmapLinearFilter; t.generateMipmaps = true; t.anisotropy = 2; t.needsUpdate = true; nz.value = t; }
  const time = { value: 0 }; const flash = { value: 0 }; const beam = { value: new Vector2(1, 0) }; const beamOn = { value: 1 }; const soft = { value: 1 };

  const sky = new Mesh(new SphereGeometry(180, 40, 24), new ShaderMaterial({ side: BackSide, depthWrite: false, uniforms: { nz, t: time, fl: flash }, vertexShader: 'varying vec3 d; void main(){ d=position; gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.); }', fragmentShader: `varying vec3 d; uniform float t; uniform float fl; ${GLSL} void main(){ gl_FragColor=vec4(skyAt(normalize(d),t,fl),1.); ${OUT} }` })); sky.renderOrder = -2; scene.add(sky);

  // sea: real swell in the vertices, small ripples and foam in the pixels, lit by the sky, the sunset and the sweeping beam
  const island = [-2.7, -3.2]; const buoys = [[0.4, 5.4], [5.2, 3.2], [8.2, -3], [3.9, 8.8], [-4.6, 6.6], [9.4, 1.6], [-7.6, 1], [1.6, 10.2]];
  const uBuoy = { value: buoys.map(() => new Vector3(0, 0, 0)) }; const uTint = { value: buoys.map(() => new Color()) };
  const g = new PlaneGeometry(150, 150, 110, 110).rotateX(-Math.PI / 2); { const p = g.attributes.position; for (let i = 0; i < p.count; i++) { const x = p.getX(i) / 75; const z = p.getZ(i) / 75; p.setXYZ(i, Math.sign(x) * Math.pow(Math.abs(x), 1.9) * 120, 0, Math.sign(z) * Math.pow(Math.abs(z), 1.9) * 120); } }
  const sea = new Mesh(g, new ShaderMaterial({
    uniforms: { nz, t: time, fl: flash, beam, beamOn, isl: { value: new Vector2(...island) }, buoy: uBuoy, tone: uTint },
    vertexShader: `varying vec3 w; uniform float t; void main(){ vec3 p=(modelMatrix*vec4(position,1.)).xyz; float y=0.; ${wavesGlsl} p.y+=y; w=p; gl_Position=projectionMatrix*viewMatrix*vec4(p,1.); }`,
    fragmentShader: `varying vec3 w; uniform float t,fl,beamOn; uniform vec2 beam,isl; uniform vec3 buoy[8],tone[8]; ${GLSL}
      float rip(vec2 p){ return fbm(p*.62+vec2(t*.22,-t*.13))*.75+fbm(p*1.55-vec2(t*.27,t*.18))*.42+vn(p*7.+t*.8)*.05; }
      void main(){ float dist=length(cameraPosition-w); vec2 e=vec2(.05+dist*.0016,0.); float a=rip(w.xz);
        vec3 swn=normalize(cross(dFdx(w),dFdy(w))); if(swn.y<0.) swn=-swn; float q=1.25/(1.+dist*.018); vec3 n=normalize(vec3(swn.x-(rip(w.xz+e.xy)-a)/e.x*q*.55,1.,swn.z-(rip(w.xz+e.yx)-a)/e.x*q*.55));
        vec3 v=normalize(w-cameraPosition); vec3 r=reflect(v,n); r.y=abs(r.y); float fr=.03+.97*pow(1.-max(dot(-v,n),0.),5.);
        vec3 c=mix(vec3(.006,.040,.043),vec3(.018,.110,.105),smoothstep(-.35,.5,w.y+a*.4-.2)); c=mix(c,skyLow(r)*1.15,clamp(fr,0.,.85));
        vec3 sun=normalize(vec3(-.48,.075,-.87)); c+=vec3(1.,.50,.20)*(pow(max(dot(r,sun),0.),90.)*2.2+pow(max(dot(r,sun),0.),14.)*.16);
        vec2 d=w.xz-isl; float rr=length(d); float ang=dot(d/rr,beam); float hit=(smoothstep(.988,.9995,ang)+.6*smoothstep(.988,.9995,-ang))*beamOn; c+=vec3(1.,.90,.62)*hit*(.05+.55*pow(max(n.x*d.x+n.z*d.y,0.)/rr*2.2,1.5)+.35*a)*exp(-rr*.018)*smoothstep(3.,7.,rr);
        float crest=smoothstep(.36,.66,w.y+(a-.58)*1.1); float lace=smoothstep(.50,.66,fbm(w.xz*2.6+a*2.+t*.05)); float foam=crest*lace;
        float shore=smoothstep(1.5,0.,rr-4.65-sin(atan(d.y,d.x)*5.+1.)*.45-sin(atan(d.y,d.x)*11.)*.2-sin(t*.9+a*7.)*.35); foam=max(foam,shore*smoothstep(.36,.62,fbm(w.xz*2.1+vec2(t*.15,-t*.1))));
        vec3 glow=vec3(0.); for(int i=0;i<8;i++){ if(buoy[i].z<=0.) continue; float b=length(w.xz-buoy[i].xy); if(b>4.6) continue; float R=1.1+buoy[i].z*2.6; float ph=0.; for(int k=0;k<3;k++){ float q1=fract(t*.17+float(k)/3.+float(i)*.21); float ring=exp(-pow((b-q1*R-.25)*(9.-q1*4.),2.)); ph+=ring*(1.-q1)*(1.-q1*.3); } glow+=tone[i]*(ph*1.25+exp(-b*2.4)*.55)*(.75+.5*a); foam=max(foam,smoothstep(.75,.3,b)*.7*lace); }
        c=mix(c,vec3(.34,.44,.45)*(.45+.6*a)+vec3(.20,.09,.03)*.5,clamp(foam,0.,1.)*.86); c+=glow;
        c=mix(c,skyLow(vec3(v.x,.012,v.z)),smoothstep(26.,100.,dist)*.93); gl_FragColor=vec4(c,1.); ${OUT} }`,
  })); scene.add(sea);

  // rock and tower
  const rockH = noise(256, 6, 6); const rockTex = pixels(256, (i) => { const k = 40 + rockH[i] * 105 + (rnd() - 0.5) * 22; return [k * 1.02, k * 0.97, k * 0.88]; }, { repeat: [1, 1] }); const rockN = normalsOf(rockH, 256, 9, { repeat: [1, 1] });
  const rockMat = new MeshStandardMaterial({ map: rockTex, normalMap: rockN, roughness: 0.78, metalness: 0.05 });
  rockMat.onBeforeCompile = (s) => { // wet and weedy near the water line
    s.vertexShader = s.vertexShader.replace('#include <common>', '#include <common>\nvarying float vH;').replace('#include <begin_vertex>', '#include <begin_vertex>\nvec4 hw=vec4(position,1.);\n#ifdef USE_INSTANCING\nhw=instanceMatrix*hw;\n#endif\nvH=(modelMatrix*hw).y;');
    s.fragmentShader = s.fragmentShader.replace('#include <common>', '#include <common>\nvarying float vH;').replace('#include <map_fragment>', '#include <map_fragment>\nfloat wet=smoothstep(1.15,.25,vH+diffuseColor.r*.7); diffuseColor.rgb*=mix(vec3(1.),vec3(.26,.36,.27),wet);').replace('#include <roughnessmap_fragment>', '#include <roughnessmap_fragment>\nroughnessFactor=mix(roughnessFactor,.22,wet);');
  };
  const isle = new Group(); isle.position.set(island[0], 0, island[1]); scene.add(isle);
  const rocks = [[0, -0.55, 0, 3.9, 0.62], [2.6, -0.5, 1.5, 2.0, 0.7], [-2.9, -0.6, 1.0, 2.2, 0.75], [0.9, -0.5, 3.0, 1.5, 0.7], [-1.4, -0.4, 3.3, 1.2, 0.9], [3.9, -0.4, -0.4, 1.3, 0.85], [-4.4, -0.35, -0.7, 1.1, 0.8]].map(([x, y, z, r, s]) => rockGeometry(r, s, 0.5).rotateY(rnd() * 6).translate(x, y, z));
  const rock = new Mesh(mergeGeometries(rocks), rockMat); rock.castShadow = rock.receiveShadow = true; isle.add(rock);
  const small = new InstancedMesh(rockGeometry(0.42, 0.75, 0.7), rockMat, 42); { const o = new Object3D(); for (let i = 0; i < 42; i++) { const a = rnd() * 6.28; const r = 3.7 + rnd() * 1.9; o.position.set(Math.cos(a) * r, -0.05 + rnd() * 0.22, Math.sin(a) * r); o.rotation.set(rnd() * 3, rnd() * 6, rnd() * 3); o.scale.setScalar(0.4 + rnd() * 1.1); o.updateMatrix(); small.setMatrixAt(i, o.matrix); } } small.castShadow = small.receiveShadow = true; isle.add(small);

  const T = 7.4; const base = 1.55;
  const wall = paint(1024, 1024, (c, w, h) => {
    const bands = 5; for (let i = 0; i < bands; i++) { c.fillStyle = i % 2 ? '#0a625c' : '#e9e3d4'; c.fillRect(0, (i * h) / bands, w, h / bands + 1); }
    c.strokeStyle = 'rgba(20,28,28,.24)'; c.lineWidth = 2; const row = 25.6; for (let r = 0; r < 40; r++) { c.beginPath(); c.moveTo(0, r * row); c.lineTo(w, r * row); c.stroke(); for (let x = (r % 2) * 26; x < w; x += 52) { c.beginPath(); c.moveTo(x, r * row); c.lineTo(x, (r + 1) * row); c.stroke(); if (rnd() > 0.72) { c.fillStyle = `rgba(${rnd() > 0.5 ? '255,250,235' : '10,20,20'},${rnd() * 0.12})`; c.fillRect(x, r * row, 52, row); } } }
    for (let i = 0; i < 60; i++) { c.fillStyle = `rgba(120,108,90,${0.25 + rnd() * 0.4})`; c.beginPath(); c.ellipse(rnd() * w, rnd() * h, 4 + rnd() * 20, 3 + rnd() * 11, rnd() * 3, 0, 7); c.fill(); } dirt(c, w, h, 1.5);
  });
  const prof = [[1.28, 0], [1.3, 0.12], [1.2, 0.2], [1.12, 0.9], [0.98, 2.8], [0.86, 5], [0.79, T]].map(([r, y]) => new Vector2(r, y)); const tower = new Mesh(new LatheGeometry(prof, 48), new MeshStandardMaterial({ map: wall, roughness: 0.72, bumpMap: wall, bumpScale: 0.6 })); tower.position.y = base; { const uv = tower.geometry.attributes.uv; const p = tower.geometry.attributes.position; for (let i = 0; i < uv.count; i++) uv.setY(i, p.getY(i) / T); } isle.add(tower);
  const iron = []; const Y = base + T; const add = (hex, geo) => iron.push(tint(geo.index ? geo.toNonIndexed() : geo, hex));
  add('#1d2a2b', new CylinderGeometry(1.32, 0.95, 0.34, 32).translate(0, Y + 0.1, 0)); add('#2c3b3b', new CylinderGeometry(1.36, 1.36, 0.09, 32).translate(0, Y + 0.31, 0));
  for (let i = 0; i < 24; i++) { const a = (i / 24) * 6.2832; add('#d8d2c2', new CylinderGeometry(0.018, 0.018, 0.62, 5).translate(Math.cos(a) * 1.28, Y + 0.64, Math.sin(a) * 1.28)); } for (const y of [0.55, 0.75, 0.95]) add('#d8d2c2', new TorusGeometry(1.28, 0.02, 5, 48).rotateX(Math.PI / 2).translate(0, Y + y, 0));
  add('#0a4f4a', new CylinderGeometry(0.72, 0.74, 0.42, 24).translate(0, Y + 0.55, 0)); for (let i = 0; i < 12; i++) { const a = (i / 12) * 6.2832; add('#20302f', new CylinderGeometry(0.022, 0.022, 1.16, 5).translate(Math.cos(a) * 0.68, Y + 1.32, Math.sin(a) * 0.68)); } add('#20302f', new TorusGeometry(0.68, 0.025, 5, 32).rotateX(Math.PI / 2).translate(0, Y + 1.32, 0));
  add('#0a4f4a', new ConeGeometry(0.92, 0.72, 24, 4).translate(0, Y + 2.26, 0)); add('#123b38', new CylinderGeometry(0.9, 0.9, 0.09, 24).translate(0, Y + 1.92, 0)); add('#c9a24a', new SphereGeometry(0.13, 14, 10).translate(0, Y + 2.68, 0)); add('#20302f', new CylinderGeometry(0.014, 0.014, 1, 5).translate(0, Y + 3.2, 0));
  for (let i = 0; i < 4; i++) for (const [w, h, d, hex, z] of [[0.42, 0.62, 0.12, '#cfc7b4', 0], [0.5, 0.07, 0.2, '#b9b09c', 0.02]]) { const y = base + 1.1 + i * 1.55; const r = 1.12 - ((y - base) / T) * 0.35; add(hex, box(w, h, d, 0, y - (h < 0.1 ? 0.33 : 0), r + z - 0.03).rotateY(-0.35 + i * 0.5)); }
  add('#5a4632', box(0.62, 1.15, 0.12, 0, base + 0.62, 1.12).rotateY(0.55)); for (let i = 0; i < 9; i++) add('#8b8576', box(1.1 - i * 0.03, 0.13, 0.34, 0, base - 0.08 - i * 0.14, 1.45 + i * 0.27).rotateY(0.55));
  // keeper's house
  const HX = -2.35; add('#cdc6b6', box(1.9, 1.05, 1.3, HX, base + 0.12, 0.7)); { const f = new BufferGeometry(); const a = [[-1.08, 0, 0.8], [1.08, 0, 0.8], [1.08, 0.72, 0], [-1.08, 0.72, 0], [-1.08, 0, -0.8], [1.08, 0, -0.8]]; const t = [0, 1, 2, 0, 2, 3, 5, 4, 3, 5, 3, 2, 1, 5, 2, 4, 0, 3]; f.setAttribute('position', new BufferAttribute(new Float32Array(t.flatMap((i) => a[i])), 3)); f.setAttribute('uv', new BufferAttribute(new Float32Array(t.length * 2), 2)); f.computeVertexNormals(); add('#0b3d3a', f.translate(HX, base + 0.62, 0.7)); }
  for (let i = 0; i < 7; i++) add('#082c2a', box(0.03, 0.03, 1.02, HX - 0.95 + i * 0.32, base + 1.0, 1.13, 0, 0.73)); add('#7a4a35', box(0.28, 0.7, 0.28, HX + 0.55, base + 1.3, 0.55)); add('#3b2b20', box(0.36, 0.72, 0.06, HX + 0.05, base - 0.03, 1.36));
  for (let i = 0; i < 9; i++) add('#6a6153', box(0.06, 0.55, 0.06, 1.6 + i * 0.27, base - 0.25 - i * 0.05, 1.3 - i * 0.24)); add('#8d8370', box(2.4, 0.04, 0.04, 2.7, base - 0.28, 0.35).rotateY(0));
  const metal = new Mesh(mergeGeometries(iron), new MeshStandardMaterial({ vertexColors: true, roughness: 0.6, metalness: 0.15 })); metal.castShadow = metal.receiveShadow = true; isle.add(metal);
  const winGeo = [0, 1, 2, 3].map((i) => { const y = base + 1.1 + i * 1.55; const r = 1.12 - ((y - base) / T) * 0.35; return box(0.28, 0.46, 0.05, 0, y, r + 0.05).rotateY(-0.35 + i * 0.5); }); winGeo.push(box(0.36, 0.36, 0.05, HX - 0.55, base + 0.2, 1.36), box(0.36, 0.36, 0.05, HX + 0.6, base + 0.2, 1.36)); isle.add(new Mesh(mergeGeometries(winGeo), new MeshBasicMaterial({ color: '#ffc56e' }))); for (const x of [-0.55, 0.6]) lamp(HX + x, base + 0.2, 1.5, 0.8, '#c9782a', isle); const porch = new PointLight('#ffae58', 9, 7, 1.8); porch.position.set(HX, base + 0.6, 2.4); isle.add(porch);
  const glass = new Mesh(new CylinderGeometry(0.66, 0.66, 1.12, 24, 1, true), new MeshStandardMaterial({ color: '#dff5ee', emissive: '#ffe2a0', emissiveIntensity: 0.55, transparent: true, opacity: 0.32, roughness: 0.05, side: DoubleSide })); glass.position.y = Y + 1.32; isle.add(glass);
  const lens = new Group(); lens.position.y = Y + 1.32; isle.add(lens); lens.add(new Mesh(new SphereGeometry(0.26, 20, 14), new MeshBasicMaterial({ color: '#fff6d8' }))); for (const r of [0.2, 0.3, 0.4]) for (const x of [0.36, -0.36]) { const ring = new Mesh(new TorusGeometry(r, 0.03, 6, 26).rotateY(Math.PI / 2), new MeshStandardMaterial({ color: '#fff0c4', emissive: '#ffdf94', emissiveIntensity: 1.2, roughness: 0.1 })); ring.position.x = x; lens.add(ring); }
  const flare = lamp(0, Y + 1.32, 0, 5.2, '#ffd88a', isle); const lampLight = new PointLight('#ffdc9a', 16, 12, 1.7); lampLight.position.set(0, Y + 1.5, 1.6); isle.add(lampLight);
  const beamMat = new ShaderMaterial({ transparent: true, depthWrite: false, side: DoubleSide, blending: AdditiveBlending, uniforms: { nz, t: time, on: beamOn, face: soft }, vertexShader: 'varying vec3 o; varying vec3 n; varying vec3 e; void main(){ o=position; vec4 m=modelViewMatrix*vec4(position,1.); e=-m.xyz; n=normalMatrix*normal; gl_Position=projectionMatrix*m; }', fragmentShader: `varying vec3 o,n,e; uniform float t,on,face; ${GLSL} void main(){ float d=abs(o.x); float edge=pow(abs(dot(normalize(n),normalize(e))),1.6); float mist=.45+.9*fbm(vec2(d*.35-t*.35,o.y*1.1+o.z+t*.12)); gl_FragColor=vec4(vec3(1.,.88,.60)*edge*mist*exp(-d*.10)*.34*on*face,1.); ${OUT} }` });
  for (const s of [1, -1]) { const c = new CylinderGeometry(0.3, 2.1, 36, 40, 12, true).rotateZ(-Math.PI / 2).translate(-18.2, 0, 0); if (s < 0) c.rotateY(Math.PI); const m = new Mesh(c, beamMat); m.renderOrder = 4; lens.add(m); }

  // buoys: cage, lamp, painted number plate; the group is the hover target
  const TONES = ['#57d6c0', '#ffd166', '#6fb8ff', '#ff9d6e', '#c9a5ff', '#9ee37d', '#f7a8c4', '#d7e3e0'];
  const hot = buoys.map(([x, z], i) => {
    const o = new Group(); o.position.set(x, 0, z); o.userData = { i }; const p = []; const q = (hex, geo) => p.push(tint(geo.index ? geo.toNonIndexed() : geo, hex));
    q('#12302f', new CylinderGeometry(0.62, 0.5, 0.42, 20).translate(0, 0.02, 0)); q('#e6dfcf', new CylinderGeometry(0.63, 0.63, 0.1, 20).translate(0, 0.2, 0)); q('#14201f', new TorusGeometry(0.62, 0.07, 8, 26).rotateX(Math.PI / 2).translate(0, 0.02, 0));
    for (let k = 0; k < 4; k++) { const a = k * 1.5708 + 0.78; q('#c8c2b2', new CylinderGeometry(0.025, 0.03, 1.5, 5).rotateZ(Math.cos(a) * 0.24).rotateX(-Math.sin(a) * 0.24).translate(Math.cos(a) * 0.32, 0.95, Math.sin(a) * 0.32)); } for (const y of [0.62, 1.02, 1.42]) q('#c8c2b2', new TorusGeometry(0.46 - y * 0.2, 0.02, 5, 20).rotateX(Math.PI / 2).translate(0, y, 0)); q('#20302f', new CylinderGeometry(0.17, 0.2, 0.12, 14).translate(0, 1.68, 0)); q('#20302f', new ConeGeometry(0.17, 0.14, 14).translate(0, 2.06, 0));
    const body = new Mesh(mergeGeometries(p), new MeshStandardMaterial({ vertexColors: true, roughness: 0.5, metalness: 0.2 })); body.castShadow = true; o.add(body);
    const band = new Mesh(new CylinderGeometry(0.645, 0.6, 0.17, 24, 1, true), new MeshStandardMaterial({ color: TONES[i], roughness: 0.5, emissive: TONES[i], emissiveIntensity: 0.25 })); band.position.y = 0.06; o.add(band);
    const bulb = new Mesh(new CylinderGeometry(0.12, 0.12, 0.26, 12), new MeshBasicMaterial({ color: TONES[i] })); bulb.position.y = 1.87; o.add(bulb); const halo = lamp(0, 1.87, 0, 1, TONES[i], o);
    const zone = new Mesh(new CylinderGeometry(1.35, 1.35, 3.2, 10), new MeshBasicMaterial({ visible: false })); zone.position.y = 1; o.add(zone); o.visible = false; Object.assign(o.userData, { bulb, halo, zone, v: 0, up: 0 }); scene.add(o); return o;
  });

  // rain, gulls, distant ships
  const N = 1900; const rp = new Float32Array(N * 12); const drops = Array.from({ length: N }, () => [(rnd() - 0.5) * 36, rnd() * 17, (rnd() - 0.4) * 26, 0.7 + rnd() * 0.6]); const rg = new BufferGeometry(); rg.setAttribute('position', new BufferAttribute(rp, 3)); rg.setIndex(Array.from({ length: N }, (_, i) => [0, 1, 2, 2, 1, 3].map((k) => i * 4 + k)).flat()); const rain = new Mesh(rg, new MeshBasicMaterial({ color: '#d9f1f1', transparent: true, opacity: 0.62, depthWrite: false, side: DoubleSide })); rain.frustumCulled = false; scene.add(rain);
  const wing = new BufferGeometry(); wing.setAttribute('position', new BufferAttribute(new Float32Array([0, 0, -0.09, 0, 0, 0.09, 0.42, 0.1, 0, 0.42, 0.1, 0, 0, 0, 0.09, 0.8, 0, 0.05]), 3)); wing.computeVertexNormals(); const gullMat = new MeshBasicMaterial({ color: '#c9d6d4', side: DoubleSide }); const gulls = Array.from({ length: 6 }, (_, i) => { const o = new Group(); const l = new Mesh(wing, gullMat); const r = new Mesh(wing, gullMat); r.scale.x = -1; o.add(l, r); o.userData = { r: 3.4 + rnd() * 5, y: 5 + rnd() * 5, a: i * 1.1, s: 0.18 + rnd() * 0.14 }; o.scale.setScalar(0.8); isle.add(o); return o; });
  const ships = [[-52, -74, 1], [30, -78, -1], [58, -70, -1]].map(([x, z, s]) => { const o = new Group(); o.add(new Mesh(mergeGeometries([box(7, 1.2, 1.6, 0, 0.5, 0), box(1.4, 1.8, 1.4, -2.4, 1.9, 0), box(3.4, 0.9, 1.4, 1, 1.4, 0)]), new MeshBasicMaterial({ color: '#1b2a2d' }))); lamp(-2.4, 3.2, 0.9, 1.3, '#ffcf7a', o); lamp(3.3, 1.5, 0.9, 0.8, '#ff6d4a', o); o.position.set(x, 0, z); o.userData.s = s; scene.add(o); return o; });

  let seenAspect = 0; let boost = 1; let bolt = 4; let mark = 'now'; let badOne = -1;
  return {
    eye: [7.4, 4.3, 25.5], look: [1.2, 4.9, -1], fov: 30, aspect: 1.02, sway: 1.5, hot,
    /** { stage, rows: [{ value, bad }] } one row per channel, value > 0; stage = timeline mark in view */
    setData(d) { const rows = (d?.rows || []).slice(0, hot.length); mark = d?.stage || 'now'; badOne = rows.findIndex((r) => r.bad); const top = Math.max(1, ...rows.map((r) => r.value)); hot.forEach((o, i) => { const r = rows[i]; const v = r ? r.value / top : 0; o.visible = !!r; o.userData.v = v; o.scale.setScalar(0.62 + 0.5 * Math.sqrt(v)); uBuoy.value[i].z = r ? 0.25 + v : 0; const hex = r?.bad ? '#ff4a3a' : TONES[i]; o.userData.bulb.material.color.set(hex); o.userData.halo.material.color.set(hex); uTint.value[i].set(TONES[i]); }); boost = rows.length ? 1 : 0.35; redraw(); },
    update(t, dt, { open, live, ground }) {
      if (camera.aspect !== seenAspect) { seenAspect = camera.aspect; camera.view = seenAspect > 1.35 ? { enabled: true, fullWidth: 1, fullHeight: 1, offsetX: -0.17, offsetY: 0, width: 1, height: 1 } : null; camera.updateProjectionMatrix(); } // wide canvas: the tower stands right of the text
      time.value = t; const to = open >= 0 ? open : mark === 'todo' ? badOne : -1; const aim = to >= 0 && hot[to] ? Math.atan2(hot[to].position.z - island[1], hot[to].position.x - island[0]) : null; // the light turns to the hovered buoy, or to the failing channel while the to-do mark is in view
      let a = Math.atan2(beam.value.y, beam.value.x); if (aim === null) a += (mark === 'recent' ? 0.012 : 0.0068) * dt; else { let d = aim - a; d = Math.atan2(Math.sin(d), Math.cos(d)); a += d * (1 - Math.pow(0.9, dt)); } beam.value.set(Math.cos(a), Math.sin(a)); lens.rotation.y = -a; beamOn.value += (boost - beamOn.value) * 0.05 * dt; const face = Math.abs(beam.value.x * 0.33 + beam.value.y * 0.94); soft.value = 1 - clamp((face - 0.86) / 0.13, 0, 1); flare.scale.setScalar(2.6 + Math.pow(face, 24) * 5);
      bolt -= (mark === 'week' ? 2.5 : 1) * dt / 60; if (bolt < 0) bolt = 5 + (Math.sin(t * 13.7) + 1) * 4; flash.value = bolt > 0.35 ? 0 : Math.max(0, Math.sin(bolt * 34)) * bolt * 2.4;
      hot.forEach((o, i) => { if (!o.visible) return; const u = o.userData; const x = o.position.x; const z = o.position.z; u.up += ((open === i ? 1 : 0) - u.up) * 0.14 * dt; o.position.y = swell(x, z, t) + u.up * 0.12; o.rotation.set((swell(x, z + 0.5, t) - swell(x, z - 0.5, t)) * 0.75, 0, -(swell(x + 0.5, z, t) - swell(x - 0.5, z, t)) * 0.75); uBuoy.value[i].set(x, z, uBuoy.value[i].z); const blink = 0.55 + 0.45 * Math.pow(Math.max(0, Math.sin(t * 2.1 + i * 1.3)), 2); u.halo.scale.setScalar((0.8 + u.v * 0.7) * blink + u.up * 1.6); });
      for (let i = 0; i < N; i++) { const d = drops[i]; d[1] -= 0.26 * d[3] * dt; d[0] -= 0.075 * dt; if (d[1] < 0) { d[1] = 17; d[0] = (rnd() - 0.4) * 38; } const k = i * 12; const x = d[0]; const y = d[1]; const y2 = y + 0.5 * d[3]; rp[k] = x; rp[k + 1] = y; rp[k + 3] = x + 0.034; rp[k + 4] = y; rp[k + 6] = x + 0.14; rp[k + 7] = y2; rp[k + 9] = x + 0.174; rp[k + 10] = y2; rp[k + 2] = rp[k + 5] = rp[k + 8] = rp[k + 11] = d[2]; } rg.attributes.position.needsUpdate = true;
      gulls.forEach((o, i) => { const u = o.userData; u.a += u.s * 0.02 * dt; o.position.set(Math.cos(u.a) * u.r, u.y + Math.sin(t * 0.5 + i) * 0.5, Math.sin(u.a) * u.r); o.rotation.y = -u.a - 1.57 + Math.PI; const f = Math.sin(t * 5 + i * 2) * 0.45 * (0.4 + 0.6 * Math.max(0, Math.sin(t * 0.4 + i))); o.children[0].rotation.z = f; o.children[1].rotation.z = -f; }); ships.forEach((o) => { o.position.x += o.userData.s * 0.004 * dt; o.position.y = Math.sin(t * 0.6 + o.position.z) * 0.12; if (Math.abs(o.position.x) > 80) o.position.x *= -1; });
      if (live) fill.position.set(clamp(ground.x, -12, 12), 7, clamp(ground.z + 6, 4, 18));
    },
  };
}
