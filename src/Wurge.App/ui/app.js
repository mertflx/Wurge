import { html, render, S, update, onDraw, connect, on, call, run, applyLook, scan, clean, finish, step, active, items, sum, figures, safeItems, allApps, allTools, allLeftovers, EVERYTHING, PAGES, Icon, Btn, Check, ItemIcon, iconUrl, useState, useEffect } from "./base.js";
import { t, L, size, setLang, getLang } from "./i18n.js";
import { Overview, CleanPage, LargeFiles, Uninstaller, EverythingElse, AiPage, Settings, About } from "./pages.js";

const Lights = () => html`<div class="lights nodrag">${[["close", "Close", "x"], ["min", "Minimize", "minus"], ["max", "Zoom", "maximize-2"]].map(([k, n, i]) => html`<button class="l-${k}" title=${t(n)} aria-label=${t(n)} onClick=${() => call("window", { action: k })}><${Icon} n=${i} s=${8} w=${4} /></button>`)}</div>`;

function open(page) {
  update({ page, menu: null });
  const steps = PAGES[page]?.steps;
  if (steps && page !== "ai" && !steps.some(s => active(s) || figures(s)?.live)) scan(steps);
}
function Sidebar() {
  const nav = (id, name, icon, steps) => {
    const busy = steps?.some(s => step(s).phase === "scanning"), f = steps?.length ? steps.map(figures).filter(Boolean) : [];
    // The uninstaller counts every disk, like its own page.
    const bytes = id === "apps" && f.some(x => x.live) ? sum(allApps()) + sum(allTools()) + sum(allLeftovers()) : sum(f, x => x.bytes);
    return html`<button class=${S.page === id || id === "overview" && S.page === "everything" ? "on" : ""} aria-current=${S.page === id ? "page" : null} onClick=${() => open(id)}><${Icon} n=${icon} s=${15} w=${S.page === id ? 2.4 : 2} /><span>${id === "ai" && getLang() === "tr" ? "Yapay Zekâ" : t(name)}</span>${busy ? html`<i class="spin"></i>` : f.length ? html`<em class=${f.some(x => x.live) ? "" : "dim"}>${size(bytes)}</em>` : ""}</button>`;
  };
  return html`<aside class="side drag"><${Lights} /><div class="brand"><img src="icons/app.png" alt="" />Wurge</div>
    <nav class="nav nodrag">${nav("overview", "Overview", "hard-drive")}<h4>${t("Clean")}</h4>${nav("caches", "App Caches", "inbox", ["Caches"])}${nav("dev", "Dev Tools", "hammer", ["DevTools"])}
      <h4>${t("Review")}</h4>${nav("large", "Large Files", "file-text", ["LargeFiles"])}${nav("apps", "App Uninstaller", "layout-grid", PAGES.apps.steps)}${S.openCode && nav("ai", "AI Scan", "sparkles", ["Ai"])}</nav>
    <div class="grow"></div><nav class="nav nodrag">${nav("settings", "Settings", "settings")}${nav("about", "About", "info")}</nav>
    <button class="bin nodrag" onClick=${() => run(call("openBin"))}><${Icon} n="trash-2" s=${14} /><span>${S.binBytes > 0 ? html`<b>${size(S.binBytes)}</b> ${t("in the Recycle Bin")}` : t("Recycle Bin is empty")}</span></button></aside>`;
}

// ---- Sheets ----
const close = () => update({ sheet: null });
const Sheet = ({ title, intro, children, foot, note }) => html`<div class="scrim" onMouseDown=${e => e.target === e.currentTarget && close()}><div class="sheet" role="dialog" aria-modal="true" aria-label=${title}><div><h2>${title}</h2>${intro && html`<p class="intro">${intro}</p>`}</div>${note}<div class="list">${children}</div><div class="sfoot">${foot}</div></div></div>`;
const Cand = ({ i }) => html`<div class="cand"><span class="ico"><${ItemIcon} i=${i} s=${24} /></span><div class="tx"><div>${L(i.title)}</div><p title=${i.paths.join("\n")}>${i.paths[0]}${i.paths.length > 1 ? ` +${i.paths.length - 1}` : ""}</p></div><b>${size(i.sizeBytes)}</b></div>`;
const firstNames = l => l.length > 2 ? t("{0} and {1} more", l[0], l.length - 1) : l.join(", ");
// Deleting for good is always a second, separate yes.
const Forever = () => html`<div class="note bad"><${Icon} n="triangle-alert" s=${14} /><span>${t("This can't be undone. The items are deleted for good and don't go to the Recycle Bin.")}</span></div>`;
const binFoot = (sheet, list, source) => sheet.sure
  ? html`<span>${t("Deleting {0} for good", size(sum(list)))}</span><${Btn} onClick=${() => { sheet.sure = false; update(); }}>${t("Back")}</${Btn}><${Btn} k="destructive" onClick=${() => clean(list.map(i => i.id), source, true)}>${t("Permanently delete {0}", list.length)}</${Btn}>`
  : html`<span>${t("Moving {0} to the Recycle Bin", size(sum(list)))}</span><${Btn} onClick=${close}>${t("Cancel")}</${Btn}><${Btn} k="soft" icon="x" onClick=${() => { sheet.sure = true; update(); }}>${t("Delete permanently")}</${Btn}><${Btn} k="destructive" onClick=${() => clean(list.map(i => i.id), source)}>${t("Move {0} to Recycle Bin", list.length)}</${Btn}>`;
function Confirm({ sheet }) {
  const { list, source, inUse } = sheet;
  const check = list.filter(i => i.safety !== "Safe").sort((a, b) => b.sizeBytes - a.sizeBytes), safe = list.filter(i => i.safety === "Safe").sort((a, b) => b.sizeBytes - a.sizeBytes), openApps = [...new Set(Object.values(inUse))];
  return html`<${Sheet} title=${t(sheet.sure ? "Permanently delete selected items?" : "Move selected items to the Recycle Bin?")} intro=${sheet.sure ? "" : t("You can put anything back if you change your mind.")}
    note=${html`${sheet.sure && html`<${Forever} />`}${check.length > 0 && html`<div class="note check"><${Icon} n="triangle-alert" s=${14} /><span>${t("{0} may hold something you'd miss. If you're unsure, cancel and untick it.", firstNames(check.map(i => L(i.title))))}</span></div>`}${openApps.length > 0 && html`<div class="note"><${Icon} n="info" s=${14} /><span>${t("{0} is open. Files it's using stay where they are. Close it first to clean everything.", firstNames(openApps))}</span></div>`}`}
    foot=${binFoot(sheet, list, source)}>
    ${check.length > 0 && html`<h5>${t("Check First")}</h5>${check.map(i => html`<${Cand} i=${i} />`)}`}${safe.length > 0 && html`<h5>${t("Safe to Clean")}</h5>${safe.map(i => html`<${Cand} i=${i} />`)}`}</${Sheet}>`;
}
function Duplicates({ sheet }) {
  const extra = sheet.groups.flatMap(g => g.list.filter(i => i.id !== sheet.keep[g.id]));
  return html`<${Sheet} title=${t("Delete extra copies")} intro=${t("Every copy is identical, so keeping any one is safe. Wurge suggests one to keep. The rest go to the Recycle Bin. Click a copy to keep it instead.")}
    note=${html`${sheet.sure && html`<${Forever} />`}<div class="note"><${Icon} n="info" s=${14} /><span>${t("A project or program may expect a copy to stay where it is. Check the folders before you remove them.")}</span></div>`} foot=${binFoot(sheet, extra, "largeFiles")}>
    ${sheet.groups.map(g => html`<h5>${t("{0} each", size(g.eachBytes))}</h5>${g.list.map(i => { const keep = sheet.keep[g.id] === i.id; return html`<button class="cand" role="radio" aria-checked=${keep} onClick=${() => { sheet.keep[g.id] = i.id; update(); }}><${Check} round on=${keep} /><div class="tx"><div>${L(i.title)}</div><p title=${i.paths[0]}>${i.paths[0]}</p></div><span class="badge ${keep ? "safe" : ""}">${t(keep ? "Keep" : "Bin")}</span></button>`; })}`)}</${Sheet}>`;
}
function Uninstall({ sheet }) {
  const plans = sheet.plans, off = sheet.off;
  const go = async () => {
    const total = { at: new Date(), source: "uninstall", bytesMoved: 0, seconds: 0, moved: [], failed: [] };
    update({ sheet: null, busy: true });
    let status = {};
    for (const [n, p] of plans.entries()) {
      update({ progress: { uninstalling: p.app.name, done: n, total: plans.length, title: p.app.name, bytesMoved: 0 } });
      const r = await call("uninstall", { id: p.app.id, leftovers: p.leftovers.filter(i => !off.has(i.id)).map(i => i.id) });
      total.moved.push(...r.report.moved); total.failed.push(...r.report.failed); total.seconds += r.report.seconds; total.bytesMoved += sum(r.report.moved, m => m.bytes); status = r.status;
      S.view.apps?.sel.delete(p.app.id);
    }
    finish({ report: total, status });
  };
  if (!plans) return html`<${Sheet} title=${t("Preparing...")}><i class="spin" style="margin:auto;width:24px;height:24px"></i></${Sheet}>`;
  const running = plans.filter(p => p.running).map(p => p.app.name), left = plans.flatMap(p => p.leftovers).filter(i => !off.has(i.id));
  return html`<${Sheet} title=${plans.length === 1 ? t("Uninstall {0}?", plans[0].app.name) : t("Uninstall {0} apps?", plans.length)} intro=${t("Wurge starts the app's own uninstaller; follow its steps. Once the app is gone, the items you keep ticked move to the Recycle Bin.")}
    note=${running.length > 0 && html`<div class="note check"><${Icon} n="triangle-alert" s=${14} /><span>${t("{0} is open. Save your work and close it first.", firstNames(running))}</span></div>`}
    foot=${html`<span>${t("Leftovers to remove: {0}", size(sum(left)))}</span><${Btn} onClick=${close}>${t("Cancel")}</${Btn}><${Btn} k="destructive" onClick=${() => run(go())}>${t("Uninstall")}</${Btn}>`}>
    ${plans.map(p => html`<div class="cand">${p.app.iconPath && iconUrl(p.app.iconPath) ? html`<img src=${iconUrl(p.app.iconPath)} alt="" />` : html`<${Icon} n="app-window" s=${22} />`}<div class="tx"><div>${p.app.name}</div><p>${t("Its own uninstaller")}</p></div><b>${p.app.sizeBytes ? size(p.app.sizeBytes) : ""}</b></div>
      <h5>${t("Leftovers")}</h5>${p.leftovers.length ? p.leftovers.map(i => html`<button class="cand" role="checkbox" aria-checked=${!off.has(i.id)} onClick=${() => { off.has(i.id) ? off.delete(i.id) : off.add(i.id); update(); }}><${Check} on=${!off.has(i.id)} /><div class="tx"><div>${L(i.title)}</div><p title=${i.paths[0]}>${i.paths[0]}</p></div><b>${size(i.sizeBytes)}</b></button>`) : html`<p class="foot">${t("No leftovers found.")}</p>`}`)}</${Sheet}>`;
}
function Tools({ list }) {
  const go = async () => { update({ sheet: null, busy: true }); const r = await call("removeTools", { ids: list.map(x => x.id) }); S.view.apps?.sel.clear(); finish({ status: r.status, report: { at: new Date(), source: "tools", bytesMoved: 0, tools: r.results.filter(x => x.ok).length, seconds: 0, moved: [], failed: r.results.filter(x => !x.ok).map(x => ({ title: x.name, reason: x.output || t("Couldn't finish") })) } }); };
  return html`<${Sheet} title=${t("Remove {0} tools?", list.length)} intro=${t("The package manager that installed each tool removes it. This doesn't go to the Recycle Bin, but you can install a tool again.")} foot=${html`<span></span><${Btn} onClick=${close}>${t("Cancel")}</${Btn}><${Btn} k="destructive" onClick=${() => run(go())}>${t("Remove")}</${Btn}>`}>${list.map(x => html`<div class="cand"><${Icon} n="square-terminal" s=${20} /><div class="tx"><div>${x.name}</div><p>${x.removeCommand.map((c, i) => i ? c : c.split("\\").pop()).join(" ")}</p></div><b>${x.sizeBytes ? size(x.sizeBytes) : ""}</b></div>`)}</${Sheet}>`;
}
function Folders({ sheet }) {
  const list = S.settings[sheet.key] ?? [], set = l => run(call("setSettings", { [sheet.key]: l }).then(r => { Object.assign(S, r); update(); }));
  return html`<${Sheet} title=${t(sheet.title)} intro=${t(sheet.text)} foot=${html`<${Btn} icon="plus" onClick=${() => run(call("pickFolder").then(p => p && set([...new Set([...list, p])])))}>${t("Add folder…")}</${Btn}><span></span><${Btn} k="primary" onClick=${close}>${t("Done")}</${Btn}>`}>${list.length ? list.map(p => html`<div class="cand"><${Icon} n="folder" s=${18} /><div class="tx"><div>${p.split("\\").pop() || p}</div><p>${p}</p></div><button aria-label=${t("Remove")} title=${t("Remove")} onClick=${() => set(list.filter(x => x !== p))}><${Icon} n="x" s=${14} /></button></div>`) : html`<div class="empty" style="min-height:160px"><${Icon} n="folder" s=${26} w=${1.6} /><p>${t("Nothing here yet")}</p></div>`}</${Sheet}>`;
}
const SOURCES = { manual: "Manual clean", safe: "Clean Safe Items", scheduled: "Automatic clean", uninstall: "Uninstalled app", leftovers: "Leftovers", largeFiles: "Large Files", ai: "AI suggestions" };
function HistorySheet({ sheet }) {
  const d = x => new Date(x).toLocaleString(getLang(), { dateStyle: "medium", timeStyle: "short" }), e = sheet.entry;
  if (e) return html`<${Sheet} title=${t(SOURCES[e.source] ?? "Manual clean")} intro=${d(e.at) + " · " + size(e.bytesMoved)} foot=${html`<${Btn} onClick=${() => update({ sheet: { kind: "history" } })}>${t("Back")}</${Btn}><span></span>${!e.permanent && html`<${Btn} onClick=${() => run(call("openBin"))}>${t("Open the Recycle Bin")}</${Btn}>`}<${Btn} k="primary" onClick=${close}>${t("Done")}</${Btn}>`}>
    ${e.moved.length > 0 && html`<h5>${t(e.permanent ? "Permanently deleted" : "Moved to the Recycle Bin")}</h5>${e.moved.slice(0, 300).map(m => html`<div class="cand"><div class="tx"><div>${m.title}</div><p title=${m.path}>${m.path}</p></div><b>${size(m.bytes)}</b></div>`)}`}
    ${e.failed.length > 0 && html`<h5>${t("Not removed")}</h5>${e.failed.slice(0, 300).map(m => html`<div class="cand"><div class="tx"><div>${m.title}</div><p title=${m.path}>${m.path}</p><p class="wrap">${L(m.reason)}</p></div></div>`)}`}</${Sheet}>`;
  return html`<${Sheet} title=${t("Cleaning history")} foot=${html`${S.history.length > 0 && html`<${Btn} k="quiet" onClick=${() => run(call("clearHistory").then(r => { Object.assign(S, r); update(); }))}>${t("Clear history")}</${Btn}>`}<span></span><${Btn} k="primary" onClick=${close}>${t("Done")}</${Btn}>`}>${S.history.length ? S.history.map(x => html`<button class="cand" onClick=${() => update({ sheet: { kind: "history", entry: x } })}><${Icon} n=${x.source === "ai" ? "sparkles" : x.source === "scheduled" ? "clock" : "trash-2"} s=${16} /><div class="tx"><div>${t(SOURCES[x.source] ?? "Manual clean")}</div><p>${d(x.at)} · ${t(x.permanent ? "{0} items permanently deleted" : "{0} items to the Recycle Bin", x.moved.length)}${x.failed.length ? " · " + t("{0} items couldn't be cleaned", x.failed.length) : ""}</p></div><b>${size(x.bytesMoved)}</b><${Icon} n="chevron-right" s=${13} /></button>`) : html`<div class="empty" style="min-height:160px"><${Icon} n="history" s=${26} w=${1.6} /><p>${t("No cleans yet")}</p></div>`}</${Sheet}>`;
}
function Sheets() {
  const s = S.sheet; if (!s) return null;
  useEffect(() => { const f = e => e.key === "Escape" && close(); addEventListener("keydown", f); return () => removeEventListener("keydown", f); }, []);
  return s.kind === "confirm" ? html`<${Confirm} sheet=${s} />` : s.kind === "duplicates" ? html`<${Duplicates} sheet=${s} />` : s.kind === "uninstall" ? html`<${Uninstall} sheet=${s} />` : s.kind === "tools" ? html`<${Tools} ...${s} />`
    : s.kind === "folders" ? html`<${Folders} sheet=${s} />` : s.kind === "history" ? html`<${HistorySheet} sheet=${s} />` : html`<${Sheet} title=${t("Something went wrong")} intro=${s.text} foot=${html`<span></span><${Btn} k="primary" onClick=${close}>${t("OK")}</${Btn}>`} />`;
}

// ---- What a scan is doing ----
const STEP_NAMES = { Caches: "App Caches", DevTools: "Dev Tools", Apps: "Installed apps", Leftovers: "Leftovers", CommandLineTools: "Command-Line Tools", LargeFiles: "Large Files", EverythingElse: "Everything else", Ai: "AI Scan" };
const clock = s => `${s / 60 | 0}:${String(s % 60).padStart(2, "0")}`;
function ScanBar() {
  const s = S.scan;
  useEffect(() => { const id = setInterval(() => update(), 1000); return () => clearInterval(id); }, []);
  if (!s) return null;
  const n = s.plan.indexOf(s.step), name = t(s.comparing ? "Comparing copies" : STEP_NAMES[s.step]);
  return html`<div class="scanbar" role="status"><i class="spin"></i><div class="tx">
      <div class="top"><b>${name}</b>${s.plan.length > 1 && html`<span>${t("step {0} of {1}", n + 1, s.plan.length)}</span>`}<span>${clock(Math.max(0, Math.round((Date.now() - s.since) / 1000)))}</span>${s.folders > 0 && html`<span>${t("{0} read", s.folders.toLocaleString(getLang()))}</span>`}</div>
      <p title=${s.path ?? ""}><bdi>${s.path ?? "…"}</bdi></p>
      ${s.plan.length > 1 && html`<div class="steps">${s.plan.map((p, i) => html`<i class=${i < n ? "past" : i === n ? "now" : ""} title=${t(STEP_NAMES[p])}></i>`)}</div>`}
    </div><${Btn} z="small" icon="square" onClick=${() => run(call("stop"))}>${t("Stop")}</${Btn}></div>`;
}

// ---- After a clean ----
const ANCHORS = [[2e6, "camera", "more screenshots"], [5e8, "messages-square", "copies of Slack"], [1.3e9, "globe", "copies of Chrome"], [5.4e9, "paintbrush", "copies of Photoshop"], [1.3e10, "monitor", "Windows updates"], [1.13e11, "gamepad-2", "copies of GTA V"]];
const roomFor = b => b < 5e6 ? null : ANCHORS.map(([n, i, x]) => [Math.floor(b / n), i, x]).filter(a => a[0] >= 2 && a[0] <= 2e4).sort((a, b) => Math.abs(Math.log10(a[0] / 2)) - Math.abs(Math.log10(b[0] / 2)))[0];
function Counted({ to }) {
  const [n, set] = useState(0);
  useEffect(() => { const a = performance.now(); let id; const f = now => { const p = Math.min(1, (now - a) / 900); set(to * (1 - (1 - p) ** 3)); if (p < 1) id = requestAnimationFrame(f); }; id = requestAnimationFrame(f); const end = setTimeout(() => set(to), 1000); return () => { cancelAnimationFrame(id); clearTimeout(end); }; }, [to]);
  return size(n);
}
function Done() {
  const p = S.progress, r = S.done;
  if (S.busy) return html`<div class="done"><div class="mid"><i class="spin" style="width:44px;height:44px;border-width:4px;margin-bottom:16px"></i><div class="s1">${p?.uninstalling ? t("Uninstalling {0}…", p.uninstalling) : t("Cleaning...")}</div><div class="prog"><i style="width:${p?.total ? p.done / p.total * 100 : 0}%"></i></div><div class="foot">${p?.total > 1 ? t("{0} of {1}", p.done, p.total) + " · " : ""}${p?.bytesMoved ? size(p.bytesMoved) : p?.title}</div></div></div>`;
  if (!r) return null;
  const room = roomFor(r.bytesMoved), un = r.source === "uninstall" && r.moved.length, good = r.bytesMoved > 0 || r.tools || un, sec = Math.max(1, Math.round(r.seconds));
  return html`<div class="done"><div class="mid"><div class="ring"><${Icon} n=${good ? "check" : "minus"} s=${44} w=${2.6} /></div>${r.tools ? html`<div class="s1">${t("{0} tools", r.tools)} · ${t("Done")}</div>` : good ? html`<div class="big"><${Counted} to=${r.bytesMoved} /></div><div class="s1">${un ? r.moved[0].title + (r.moved.length > 1 ? " +" + (r.moved.length - 1) : "") : t(r.permanent ? "{0} items permanently deleted" : "{0} moved to the Recycle Bin", r.moved.length)}</div>` : html`<div class="s1">${t("Nothing was moved")}</div>`}
      ${good && room && html`<div class="s2">${t("That's room for")} <span class="pill"><${Icon} n=${room[1]} s=${14} />${room[0].toLocaleString(getLang())} ${t(room[2])}</span></div>`}
      ${good && r.seconds > 0 && html`<div class="s3"><${Icon} n="clock" s=${13} />${t("done in")} ${sec < 90 ? t("{0} seconds", sec) : t("{0} min", Math.round(sec / 60))}</div>`}</div>
    ${r.failed.length > 0 && html`<div class="fails note"><${Icon} n="info" s=${14} /><div><b>${t("{0} items couldn't be cleaned", r.failed.length)}</b>${r.failed.slice(0, 40).map(f => html`<div>${f.title}: ${L(f.reason)}</div>`)}</div></div>`}
    ${good && !r.tools && !r.permanent && html`<div class="hint"><${Icon} n="lightbulb" s=${14} />${t("Empty the Recycle Bin to reclaim this space.")}</div>`}<${Btn} k="primary" z="large" onClick=${() => update({ done: null })}>${t("Done")}</${Btn}></div>`;
}

// ---- First run ----
function Onboarding() {
  const stage = S.onboarding; if (!stage) return null;
  const quick = ["Caches", "DevTools"], finishIt = () => { run(call("setSettings", { onboarded: true }).then(r => { Object.assign(S, r); update({ onboarding: null, page: "overview" }); const rest = EVERYTHING.filter(s => !figures(s)?.live && !active(s)); if (rest.length) scan(rest); })); };
  const busy = quick.some(active), found = sum(safeItems());
  if (stage === "welcome") return html`<div class="done welcome" key="w"><div class="mid"><img src="icons/app.png" alt="" /><div class="s1">${t("Welcome to")}</div><div class="big">Wurge</div><p style="max-width:380px;color:var(--text2);line-height:19px;margin-top:8px">${t("Clears the cache and junk your PC piles up. Files go to the Recycle Bin, so you can put them back, unless you choose to delete them for good.")}</p></div><${Btn} k="primary" z="large" onClick=${() => { update({ onboarding: "scan" }); scan(quick); }}>${t("Get started")}</${Btn}></div>`;
  return html`<div class="done" key="s"><div class="mid">${busy || !figures("DevTools")?.live ? html`<i class="spin" style="width:44px;height:44px;border-width:4px;margin-bottom:16px"></i><div class="s1">${t("Looking for junk on your PC…")}</div>` : html`<div class="big"><${Counted} to=${found} /></div><div class="s1">${t("ready to clean on your PC")}</div>`}</div><${Btn} k="primary" z="large" disabled=${busy || !figures("DevTools")?.live} onClick=${finishIt}>${t("See what Wurge found")}</${Btn}></div>`;
}

const Menu = () => S.menu && html`<div class="veil" style="z-index:98" onMouseDown=${() => update({ menu: null })}></div><div class="pop menu" style="z-index:99;left:${Math.min(S.menu.x, innerWidth - 230)}px;top:${Math.min(S.menu.y, innerHeight - 110)}px">${S.menu.options.map(([i, n, f]) => html`<button onClick=${() => { update({ menu: null }); f(); }}><${Icon} n=${i} s=${14} />${t(n)}</button>`)}</div>`;

function App() {
  if (!S.ready) return html`<div class="drag" style="height:100%"></div>`;
  const p = S.page;
  return html`<div class="app ${S.blur ? "blur" : ""}"><${Sidebar} /><main class="page">${p === "overview" ? html`<${Overview} />` : p === "large" ? html`<${LargeFiles} />` : p === "apps" ? html`<${Uninstaller} />` : p === "everything" ? html`<${EverythingElse} />` : p === "ai" ? html`<${AiPage} />` : p === "settings" ? html`<${Settings} />` : p === "about" ? html`<${About} />` : html`<${CleanPage} key=${p} page=${p} />`}
    ${S.scan && html`<${ScanBar} />`}${S.sheet && html`<${Sheets} key=${S.sheet.kind} />`}</main><${Menu} /><${Done} /><${Onboarding} />${(S.busy || S.done || S.onboarding) && html`<${Lights} />`}${["top", "bottom"].map(e => html`<div class="edge nodrag ${e}" onMouseDown=${() => call("window", { action: e })}></div>`)}</div>`;
}

onDraw(() => render(html`<${App} />`, document.getElementById("root")));
on("step", u => {
  const old = S.steps[u.step] ?? {};
  // Without rows ("waiting", "idle", the start of "scanning") the ones on screen stay.
  S.steps[u.step] = u.phase === "ready" ? u : { ...old, phase: u.phase, ...(u.items && { items: u.items, at: u.at }) };
  if (u.phase === "ready" && old.items && u.items) { const ids = new Set(u.items.map(i => i.id)); for (const v of Object.values(S.view)) for (const i of old.items) if (!ids.has(i.id)) v.sel.delete(i.id); }
  update();
});
on("scanStatus", d => update({ scan: d.running ? { ...d, path: d.path ?? (S.scan?.step === d.step ? S.scan.path : null), since: Date.now() - d.seconds * 1000 } : null }));
on("cleanProgress", progress => update({ progress: { ...S.progress, ...progress } }));
on("aiLog", line => { S.aiLog = [...S.aiLog.slice(-400), line]; update(); });
on("status", status => update(status));
on("theme", d => { S.systemDark = d.dark; applyLook(); });
on("focus", d => update({ blur: !d.active }));
on("go", d => open(d.page));
document.addEventListener("contextmenu", e => { if (!e.target.closest("input,pre")) e.preventDefault(); });
setInterval(() => update(), 30000);

await connect();
const first = await call("init");
Object.assign(S, first, { ready: true, page: new URLSearchParams(location.search).get("page") ?? "overview", onboarding: first.settings.onboarded ? null : "welcome" });
applyLook(); update();
if (first.settings.onboarded && first.settings.scanOnOpen && !Object.keys(S.steps).length) scan(EVERYTHING);
globalThis.wurge = { S, update, open };
