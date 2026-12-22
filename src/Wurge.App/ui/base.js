// State, the bridge to the Windows host, and the small building blocks every page uses.
import { h, html, render, useState, useEffect, useRef, useMemo } from "./vendor/preact-htm.js";
import { ICONS } from "./icons.js";
import { t, L, size, setLang } from "./i18n.js";
export { h, html, render, useState, useEffect, useRef, useMemo };

export const S = {
  ready: false, page: "overview", settings: {}, disk: { total: 0, free: 0 }, drives: [], systemRoot: "C:\\", binBytes: 0, history: [], lifetimeBytes: 0,
  steps: {}, aiLog: [], sheet: null, menu: null, done: null, progress: null, busy: false, blur: false, now: Date.now(),
  view: {}, onboarding: null, models: null, scan: null,
};
let draw = () => { };
let queued = false;
export const onDraw = f => draw = f;
export function update(patch) {
  if (patch) Object.assign(S, patch);
  if (!queued) { queued = true; setTimeout(() => { queued = false; draw(); }); }
}
/** Per-page view state: search text, filter, sort, ticked rows. */
export function view(page, defaults) {
  const v = S.view[page] ??= { ...defaults, sel: new Set() };
  v.set = p => { Object.assign(v, p); update(); };
  return v;
}

// ---- Bridge ----
const host = globalThis.chrome?.webview;
let next = 1; const waiting = new Map(); const handlers = {};
let mock;
export async function connect() {
  if (host) host.addEventListener("message", e => receive(e.data));
  else mock = (await import("./mock.js")).create(receive);
}
function receive(m) {
  if (m.event) return handlers[m.event]?.(m.data);
  const w = waiting.get(m.id); waiting.delete(m.id);
  m.error ? w?.no(new Error(m.error)) : w?.ok(m.result);
}
export const on = (event, f) => handlers[event] = f;
export const call = (method, args = {}) => new Promise((ok, no) => {
  const id = next++; waiting.set(id, { ok, no });
  host ? host.postMessage({ id, method, args }) : mock(id, method, args);
});
/** For clicks: a failure becomes a sheet instead of a silent console line. */
export const run = p => p.catch(e => update({ sheet: { kind: "error", text: e.message }, busy: false, progress: null }));

export async function save(patch) {
  Object.assign(S.settings, patch); applyLook(); update();
  Object.assign(S, await call("setSettings", patch)); applyLook(); update();
}
export function applyLook() {
  setLang(S.lang || "en");
  document.documentElement.dataset.theme = S.settings.theme === "auto" || !S.settings.theme ? (S.systemDark ? "dark" : "light") : S.settings.theme;
}

// ---- Steps ----
// What can be cleaned safely is looked for first; big files and the disk map, the slow reads, come last.
export const EVERYTHING = ["Caches", "DevTools", "Apps", "Leftovers", "CommandLineTools", "LargeFiles", "EverythingElse"];
export const PAGES = {
  caches: { title: "App Caches", icon: "inbox", steps: ["Caches"], color: "appCaches" },
  dev: { title: "Dev Tools", icon: "hammer", steps: ["DevTools"], color: "devTools" },
  large: { title: "Large Files", icon: "file-text", steps: ["LargeFiles"], color: "largeFiles" },
  apps: { title: "App Uninstaller", icon: "layout-grid", steps: ["Apps", "Leftovers", "CommandLineTools"], color: "apps" },
  ai: { title: "AI Scan", icon: "sparkles", steps: ["Ai"], color: "largeFiles" },
  everything: { title: "Everything else", icon: "hard-drive", steps: ["EverythingElse"], color: "else" },
};
export const step = s => S.steps[s] ?? {};
export const active = s => step(s).phase === "scanning" || step(s).phase === "waiting";
export const scan = steps => run(call("scan", { steps }));
const inside = (p, f) => p.toLowerCase() === f.toLowerCase() || p.toLowerCase().startsWith(f.toLowerCase().replace(/\\$/, "") + "\\");
/** Every list and figure is about the picked disk. An app that names no folder counts as being on the Windows one. */
export const onDrive = i => { const p = i.paths?.[0] ?? i.installLocation ?? i.path ?? S.systemRoot; return !S.disk.root || (p || S.systemRoot).toLowerCase().startsWith(S.disk.root.toLowerCase()); };
export const otherDrive = () => !!S.disk.root && S.disk.root.toLowerCase() !== S.systemRoot.toLowerCase();
export const apps = () => (step("Apps").apps ?? []).filter(onDrive);
export const tools = () => (step("CommandLineTools").tools ?? []).filter(onDrive);
export async function pickDrive(drive) {
  await run(call("stop"));
  for (const v of Object.values(S.view)) v.sel.clear();
  await run(save({ drive }).then(() => scan(EVERYTHING)));
}
const allowed = list => { const skip = S.settings.excluded ?? []; return skip.length ? list.filter(i => !i.paths.every(p => skip.some(f => inside(p, f)))) : list; };
export const items = s => allowed((step(s).items ?? []).filter(onDrive));
// The uninstaller shows every disk together.
export const allApps = () => step("Apps").apps ?? [];
export const allTools = () => step("CommandLineTools").tools ?? [];
export const allLeftovers = () => allowed(step("Leftovers").items ?? []);
export const driveOf = a => (a.installLocation ?? a.path ?? a.paths?.[0] ?? "").slice(0, 2).toUpperCase();

/** Groups of identical files, each with its rows. */
export function duplicates() {
  const st = step("LargeFiles"), byId = new Map([...items("LargeFiles"), ...allowed((st.extras ?? []).filter(onDrive))].map(i => [i.id, i]));
  return (st.duplicates ?? []).map(d => ({ ...d, list: d.itemIds.map(i => byId.get(i)).filter(Boolean) })).filter(d => d.list.length > 1);
}
export const spare = groups => groups.reduce((a, g) => a + g.eachBytes * (g.list.length - 1), 0);
export const reviewCopies = groups => update({ sheet: { kind: "duplicates", groups, keep: Object.fromEntries(groups.map(g => [g.id, g.list.some(i => i.id === g.keeperId) ? g.keeperId : g.list[0].id])) } });
export const sum = (list, f = i => i.sizeBytes) => list.reduce((a, i) => a + f(i), 0);
/** What a step holds now, or what it held last time (dim) after a restart. */
export function figures(s) {
  const st = step(s);
  const list = st.items ? items(s) : st.apps ? apps() : st.tools ? tools() : null;
  if (list) return { count: list.length, bytes: sum(list), here: sum(list), safe: sum(list.filter(i => i.safety === "Safe")), at: st.at, live: true };
  const last = S.settings.lastScan?.[s];
  return last ? { count: last.count, bytes: last.bytes, here: last.systemBytes ?? last.bytes, safe: last.safeBytes, at: last.at, live: false } : null;
}
export const safeItems = () => [...items("Caches"), ...items("DevTools")].filter(i => i.safety === "Safe");

// ---- Cleaning ----
export async function clean(ids, source, permanent = false) {
  update({ sheet: null, menu: null, busy: true, progress: { done: 0, total: ids.length, title: "", bytesMoved: 0 } });
  try {
    const r = await call("clean", { ids, source, permanent });
    for (const v of Object.values(S.view)) ids.forEach(i => v.sel.delete(i));
    finish(r);
  } catch (e) { update({ busy: false, progress: null, sheet: { kind: "error", text: e.message } }); }
}
export function finish(r) { Object.assign(S, r.status); update({ busy: false, progress: null, done: r.report }); }
/** `sure` opens straight on the "delete for good" step. */
export async function confirm(list, source, sure = false) {
  const inUse = await call("inUse", { ids: list.map(i => i.id) }).catch(() => ({}));
  update({ sheet: { kind: "confirm", list, source, inUse, sure } });
}

// ---- Pieces ----
export const Icon = ({ n, s = 16, w = 2, fill }) => html`<svg class="ic" width=${s} height=${s} viewBox="0 0 24 24" fill=${fill ? "currentColor" : "none"} stroke="currentColor" stroke-width=${w} stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" dangerouslySetInnerHTML=${{ __html: ICONS[n] ?? ICONS.folder }}></svg>`;
export const Btn = ({ k = "secondary", z = "", icon, children, ...p }) => html`<button class="btn ${k} ${z}" ...${p}>${icon === "spin" ? html`<i class="spin"></i>` : icon && html`<${Icon} n=${icon} s=${z === "small" ? 12 : 14} w=${2.3} />`}${children}</button>`;
export const Check = ({ on, round }) => html`<span class="cb ${on ? "on" : ""} ${round ? "round" : ""}">${on && html`<${Icon} n="check" s=${11} w=${3.5} />`}</span>`;
export const Badge = ({ safety }) => safety === "Safe" ? html`<span class="badge safe">${t("Safe to Clean")}</span>` : html`<span class="badge check">${t("Check First")}</span>`;
export const Pick = ({ value, options, onPick, ...p }) => html`<span class="pick"><select value=${value} onChange=${e => onPick(e.target.value)} ...${p}>${options.map(o => o.group ? html`<optgroup label=${o.group}>${o.options.map(([v, n]) => html`<option value=${v} selected=${v === value}>${n}</option>`)}</optgroup>` : html`<option value=${o[0]} selected=${o[0] === value}>${o[1]}</option>`)}</select><${Icon} n="chevron-down" s=${12} /></span>`;
export const Search = ({ v, hint = "Search" }) => html`<label class="search"><${Icon} n="search" s=${13} /><input value=${v.search} placeholder=${t(hint)} onInput=${e => v.set({ search: e.target.value })} spellcheck="false" />${v.search && html`<button aria-label=${t("Close")} onClick=${() => v.set({ search: "" })}><${Icon} n="x" s=${12} /></button>`}</label>`;
export const Switch = ({ on, label, ...p }) => html`<button class="sw ${on ? "on" : ""}" role="switch" aria-checked=${!!on} aria-label=${label} ...${p}><i></i></button>`;
export const Empty = ({ icon, title, text, children }) => html`<div class="empty"><${Icon} n=${icon} s=${28} w=${1.6} /><h3>${t(title)}</h3><p>${t(text)}</p>${children}</div>`;
export const Skeleton = ({ name }) => html`<div class="skelwrap">${[...Array(7)].map((_, i) => html`<div class="row skel"><div class="ico"><s style="width:28px;height:28px;border-radius:7px"></s></div><div class="tx"><s style="width:${[34, 22, 40, 28, 36, 25, 31][i]}%"></s><s style="width:${[70, 58, 64, 74, 52, 66, 60][i]}%;margin-top:9px;height:7px"></s></div><s style="width:58px"></s></div>`)}<div class="pillnote"><i class="spin"></i><div><b>${t("Scanning {0}…", t(name))}</b><small>${t("This can take a minute.")}</small></div></div></div>`;

const GLYPH = { folder: "folder", globe: "globe", hammer: "hammer", drive: "hard-drive", log: "scroll-text", chip: "cpu", film: "film", image: "image", archive: "archive", doc: "file", box: "package", music: "music", disk: "disc", sparkle: "sparkles" };
export const iconUrl = p => host ? "icon?path=" + encodeURIComponent(p) : "";
export function ItemIcon({ i, s = 28 }) {
  const [bad, setBad] = useState(false);
  if (i.brand && !bad) return html`<img class="brand-i" src="icons/brand/${i.brand}.png" onError=${() => setBad(true)} alt="" />`;
  if (i.iconPath && !bad && host) return html`<img src=${iconUrl(i.iconPath)} loading="lazy" onError=${() => setBad(true)} alt="" />`;
  return html`<${Icon} n=${GLYPH[i.glyph] ?? "app-window"} s=${s * .72} w=${1.7} />`;
}
export function rowMenu(e, i) {
  e.preventDefault();
  const path = i.paths[0];
  update({ menu: { x: e.clientX, y: e.clientY, options: [
    ["folder-open", "Show in Explorer", () => run(call("reveal", { path }))],
    ["copy", "Copy path", () => run(call("copy", { text: i.paths.join("\r\n") }))],
    ["minus", "Exclude from scans", () => run(save({ excluded: [...new Set([...(S.settings.excluded ?? []), ...i.paths])] }))],
  ] } });
}
const keyed = f => e => { if (e.key === " " || e.key === "Enter") { e.preventDefault(); f(); } };
export const Row = ({ i, v, slim, note }) => {
  const flip = () => { v.sel.has(i.id) ? v.sel.delete(i.id) : v.sel.add(i.id); update(); };
  return html`<div class="row ${slim ? "slim" : ""}" role="checkbox" aria-checked=${v.sel.has(i.id)} tabindex="0" onClick=${flip} onKeyDown=${keyed(flip)} onContextMenu=${e => rowMenu(e, i)} title=${i.paths.slice(0, 6).join("\n") + (i.paths.length > 6 ? `\n+${i.paths.length - 6}` : "")}>
    <${Check} on=${v.sel.has(i.id)} /><div class="ico"><${ItemIcon} i=${i} /></div>
    <div class="tx"><h3>${L(i.title)}</h3><p>${note ?? L(i.explanation)}</p></div>
    <div class="end"><b>${size(i.sizeBytes)}</b>${i.caption && !note ? html`<span class="badge">${L(i.caption)}</span>` : html`<${Badge} safety=${i.safety} />`}</div></div>`;
};
export const Head = ({ title, sub, back, children }) => html`<header class="head drag">${back && html`<button class="btn soft small nodrag" style="margin-top:1px" onClick=${back}><${Icon} n="chevron-left" s=${13} w=${2.6} />${t("Overview")}</button>`}<div><h1 key=${title}>${t(title)}</h1><p class="sub">${sub}</p></div><div class="acts nodrag">${children}</div></header>`;
export const RescanBtn = ({ steps, primary }) => {
  const busy = steps.some(active), known = steps.some(s => figures(s)?.live);
  return busy ? html`<${Btn} icon="square" onClick=${() => run(call("stop"))}>${t("Stop")}</${Btn}>`
    : html`<${Btn} k=${primary || !known ? "primary" : "secondary"} icon="rotate-cw" disabled=${S.busy} onClick=${() => scan(steps)}>${t(known ? "Rescan" : "Scan")}</${Btn}>`;
};
export const matches = (i, q) => !q || (L(i.title) + " " + i.paths.join(" ")).toLocaleLowerCase().includes(q.toLocaleLowerCase());
export const SORTS = {
  big: ["Largest", (a, b) => b.sizeBytes - a.sizeBytes], small: ["Smallest", (a, b) => a.sizeBytes - b.sizeBytes],
  new: ["Newest", (a, b) => new Date(b.modified ?? 0) - new Date(a.modified ?? 0)], old: ["Oldest", (a, b) => new Date(a.modified ?? 0) - new Date(b.modified ?? 0)],
  name: ["Name", (a, b) => L(a.title).localeCompare(L(b.title))],
};
export const SortPick = ({ v }) => html`<${Pick} value=${v.sort} options=${Object.entries(SORTS).map(([k, [n]]) => [k, t(n)])} onPick=${sort => v.set({ sort })} />`;
export function SelectAll({ list, v, label = "Select All" }) {
  const all = list.length > 0 && list.every(i => v.sel.has(i.id));
  return html`<button class="selall" disabled=${!list.length} onClick=${() => { list.forEach(i => all ? v.sel.delete(i.id) : v.sel.add(i.id)); update(); }}><${Check} on=${all} />${t(label)}</button>`;
}
