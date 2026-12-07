// Lê (sem executar) o código do driver web ATK V HUB e lista VID, PID, nome e fotos de cada aparelho.
// Só analisa a árvore de sintaxe (acorn) e resolve objetos, listas e variáveis escritas como valores fixos.
// Uso: node tools/fotos/atk-hub-lista.js <pasta com os .js do site> useDevice-XXXX.js > atk.json
const acorn = require('acorn'), fs = require('fs');
const path = require('path');
const dir = process.argv[2], mainFile = process.argv[3];
const modules = new Map(); // arquivo -> { decls, imports: local -> [arquivo, nome], exports: nome -> local }
function load(file) {
  if (modules.has(file)) return modules.get(file);
  const m = { file, decls: new Map(), imports: new Map(), exports: new Map() };
  modules.set(file, m);
  const full = path.join(dir, file);
  if (!fs.existsSync(full)) return m;
  const ast = acorn.parse(fs.readFileSync(full, 'utf8'), { ecmaVersion: 'latest', sourceType: 'module' });
  // Valores dados depois, dentro das funções de inicialização do bundle: "var jr; ... jr=[...]".
  (function walk(n) {
    if (!n || typeof n.type !== 'string') return;
    if (n.type === 'AssignmentExpression' && n.operator === '=' && n.left.type === 'Identifier' && !m.decls.has(n.left.name)) m.decls.set(n.left.name, n.right);
    for (const k in n) { const v = n[k]; if (Array.isArray(v)) v.forEach(walk); else if (v && typeof v.type === 'string') walk(v); }
  })(ast);
  for (const st of ast.body) {
    if (st.type === 'VariableDeclaration')
      for (const d of st.declarations) { if (d.id.type === 'Identifier' && d.init) m.decls.set(d.id.name, d.init); }
    else if (st.type === 'ImportDeclaration')
      for (const sp of st.specifiers) { if (sp.type === 'ImportSpecifier') m.imports.set(sp.local.name, [path.basename(st.source.value), sp.imported.name ?? sp.imported.value]); }
    else if (st.type === 'ExportNamedDeclaration' && !st.source)
      for (const sp of st.specifiers) m.exports.set(sp.exported.name ?? sp.exported.value, sp.local.name);
  }
  return m;
}
const pathMap = new Map(); // "../assets/..." -> URL
const seen = new Set();
let cur = load(mainFile);
function lookup(m, name) {
  if (m.decls.has(name)) return [m, m.decls.get(name)];
  if (m.imports.has(name)) { const [f, ex] = m.imports.get(name); const o = load(f); const local = o.exports.get(ex); return local ? lookup(o, local) : null; }
  return null;
}
function ev(n, depth = 0) {
  if (!n || depth > 40) return undefined;
  switch (n.type) {
    case 'Literal': return n.value;
    case 'TemplateLiteral': return n.expressions.length ? undefined : n.quasis[0].value.cooked;
    case 'UnaryExpression': { const v = ev(n.argument, depth + 1); return n.operator === '!' ? !v : n.operator === '-' ? -v : undefined; }
    case 'Identifier': {
      const r = lookup(cur, n.name);
      if (!r) return undefined;
      const key = r[0].file + ':' + n.name;
      if (seen.has(key)) return undefined;
      const prev = cur; seen.add(key); cur = r[0];
      try { return ev(r[1], depth + 1); } finally { seen.delete(key); cur = prev; }
    }
    case 'ArrayExpression': {
      const out = [];
      for (const e of n.elements) {
        if (e && e.type === 'SpreadElement') { const v = ev(e.argument, depth + 1); if (Array.isArray(v)) out.push(...v); }
        else out.push(ev(e, depth + 1));
      }
      return out;
    }
    case 'ObjectExpression': {
      const o = {};
      for (const p of n.properties) {
        if (p.type === 'SpreadElement') { const v = ev(p.argument, depth + 1); if (v && typeof v === 'object') Object.assign(o, v); continue; }
        const k = p.computed ? undefined : (p.key.name ?? p.key.value);
        if (k !== undefined) o[k] = ev(p.value, depth + 1);
      }
      return o;
    }
    case 'NewExpression':
      // new Proxy({nome: {src: "../assets/..."}}, ...): a tabela de imagens do site.
      return n.callee.name === 'Proxy' && n.arguments[0] ? ev(n.arguments[0], depth + 1) : undefined;
    case 'MemberExpression': {
      const o = ev(n.object, depth + 1);
      const k = n.computed ? ev(n.property, depth + 1) : n.property.name;
      const v = o && typeof o === 'object' ? o[k] : undefined;
      if (v && typeof v === 'object' && typeof v.src === 'string' && v.src.startsWith('../assets/'))
        return pathMap.get(v.src) ?? 'https://bpcdn.atkgear.com/device/ossAssets/' + v.src.slice(10);
      return v;
    }
    case 'CallExpression': {
      const a = n.arguments[0];
      if (n.callee.type === 'MemberExpression' && n.callee.property.name === 'assign' && a && a.type === 'ObjectExpression') return ev(a, depth + 1);
      const s = a && ev(a, depth + 1);
      if (typeof s === 'string' && s.startsWith('../assets/')) return pathMap.get(s) ?? 'https://bpcdn.atkgear.com/device/ossAssets/' + s.slice(10);
      return undefined;
    }
    default: return undefined;
  }
}
// O mapa "../assets/..." -> URL (objeto com essas chaves).
function allDecls() { const r = []; for (const m of modules.values()) for (const [n, i] of m.decls) r.push([m, n, i]); return r; }
for (const f of fs.readdirSync(dir)) load(f);
for (const [m, name, init0] of allDecls()) {
  cur = m;
  const init = init0.type === 'CallExpression' && init0.arguments[0] && init0.arguments[0].type === 'ObjectExpression' ? init0.arguments[0] : init0;
  if (init.type !== 'ObjectExpression' || !init.properties.some(p => p.key && p.key.value && String(p.key.value).startsWith('../assets/device/'))) continue;
  for (const p of init.properties) { const v = ev(p.value); if (typeof v === 'string') pathMap.set(p.key.value, v); }
}
const out = [];
for (const [m, name, init] of allDecls()) {
  cur = m;
  if (init.type !== 'ArrayExpression') continue;
  if (!init.elements.some(e => e && e.type === 'ObjectExpression' && e.properties.some(p => p.key && p.key.name === 'filters'))) continue;
  const list = ev(init);
  for (const item of list || []) {
    if (!item || !Array.isArray(item.filters)) continue;
    const type = item.meta && item.meta.deviceType;
    for (const f of item.filters) {
      if (!f || typeof f.vendorId !== 'number' || typeof f.productId !== 'number') continue;
      const c = f.custom || {};
      const skins = (Array.isArray(c.skin) ? c.skin : []).filter(s => s && typeof s.image === 'string').map(s => ({ value: s.value, image: s.image }));
      out.push({ vid: f.vendorId, pid: f.productId, type, receiver: !!f.receiver, name: c.title || c.name || null, cidMid: c.mouseCidMid || null, skins });
    }
  }
}
// Mouses: as fotos vêm da tabela por CID/MID (objetos com mouseCidMid e skin).
const byCid = new Map();
for (const [m, name, init] of allDecls()) {
  cur = m;
  if (init.type !== 'ArrayExpression' || !init.elements.some(e => e && e.type === 'ObjectExpression' && e.properties.some(p => p.key && p.key.name === 'mouseCidMid'))) continue;
  for (const m of ev(init) || []) if (m && m.mouseCidMid && Array.isArray(m.skin)) byCid.set(m.mouseCidMid, { name: m.name, skins: m.skin.filter(s => s && typeof s.image === 'string').map(s => ({ value: s.value, image: s.image })) });
}
for (const o of out) if (!o.skins.length && o.cidMid && byCid.has(o.cidMid)) { const m = byCid.get(o.cidMid); o.skins = m.skins; o.name = o.name || m.name; }
console.log(JSON.stringify(out));
console.error(`aparelhos: ${out.length}, com foto: ${out.filter(o => o.skins.length).length}, mapa: ${pathMap.size}, cid: ${byCid.size}`);
