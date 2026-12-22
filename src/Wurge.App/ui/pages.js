import { html, S, update, view, call, run, save, step, active, items, sum, figures, safeItems, scan, confirm, clean, allApps, allTools, allLeftovers, driveOf, duplicates, spare, reviewCopies, otherDrive, pickDrive, PAGES, EVERYTHING, Icon, Btn, Check, Badge, Pick, Search, Switch, Empty, Skeleton, ItemIcon, Row, Head, RescanBtn, SORTS, SortPick, SelectAll, matches, iconUrl, useState, useEffect, useRef, useMemo } from "./base.js";
import { t, L, size, share, ago, when, getLang } from "./i18n.js";

const go = page => update({ page, menu: null });
const lastScan = steps => {
  const at = steps.map(figures).filter(f => f?.live).map(f => new Date(f.at)).sort((a, b) => a - b)[0];
  if (at) return t("Scanned {0}", ago(at));
  const old = steps.map(figures).find(f => f);
  return old ? t("From the last scan, {0}", ago(old.at)) : t("Not scanned yet");
};
const Failed = ({ s }) => step(s).error && html`<div class="note bad" style="margin-bottom:12px"><${Icon} n="triangle-alert" s=${14} /><span>${L(step(s).error)}</span></div>`;

// ---- Overview ----
export function Overview() {
  const v = view("overview", { hot: null });
  const used = S.disk.total - S.disk.free;
  const uninst = ["Apps", "CommandLineTools"].map(figures).filter(Boolean);
  const cats = [
    ["caches", "App Caches", "inbox", "appCaches", figures("Caches"), "Caches"], ["dev", "Dev Tools", "hammer", "devTools", figures("DevTools"), "DevTools"],
    ["large", "Large Files", "file-text", "largeFiles", figures("LargeFiles"), "LargeFiles"],
    ["apps", "Installed apps", "layout-grid", "apps", uninst.length ? { here: sum(uninst, f => f.here), count: sum(uninst, f => f.count), live: uninst.some(f => f.live) } : null, "Apps"],
    ["left", "Leftovers from deleted apps", "archive", "leftovers", figures("Leftovers"), "Leftovers"],
  ];
  const known = sum(cats, c => c[4]?.here ?? 0);
  const rest = Math.max(0, used - known);
  const busy = EVERYTHING.some(active), scale = Math.max(1, S.disk.total);
  const safe = safeItems(), safeBusy = active("Caches") || active("DevTools");
  const groups = duplicates(), older = allApps().filter(a => a.suggestionKind === "old"), unused = allApps().filter(a => a.suggestionKind === "unused");
  const note = ([id, , , , f, s]) => active(s) ? html`<p class="shine">${t(step(s).phase === "waiting" ? "Up next" : "Scanning…")}</p>`
    : html`<p>${!f ? t("Needs a scan") : id === "caches" || id === "dev" ? (f.safe ? t("{0} safe to clean", size(f.safe)) : t("Nothing safe to clean"))
      : id === "large" ? t(f.count ? "{0} files over {1}" : "No files over {0}", ...(f.count ? [f.count, size(S.settings.largeFileMinBytes)] : [size(S.settings.largeFileMinBytes)]))
        : id === "apps" ? t("{0} apps", figures("Apps")?.count ?? 0) + (figures("CommandLineTools")?.count ? " · " + t("{0} tools", figures("CommandLineTools").count) : "") : f.count ? t("{0} items", f.count) : t("Nothing left behind")}</p>`;
  const open = id => { if (id === "left") view("apps", APPS_VIEW).tab = "left"; else if (id === "apps") view("apps", APPS_VIEW).tab = "apps"; go(id === "left" ? "apps" : id); };
  const cls = id => v.hot === id ? "hot" : "";
  const hover = id => ({ onMouseEnter: () => v.set({ hot: id }), onMouseLeave: () => v.set({ hot: null }) });
  const fade = id => v.hot && v.hot !== id ? .65 : 1;
  const hidden = (step("EverythingElse").tiles ?? []).filter(x => /^(pagefile|hiberfil|swapfile)\.sys$/i.test(x.name) && x.bytes > 5e7);
  const [pop, setPop] = useState(false);
  return html`<${Head} title="Overview" sub=${busy ? html`<span class="shine">${t("Scanning…")}</span>` : lastScan(["Caches", "DevTools", "LargeFiles", "Apps"])}>
      ${busy ? html`<${Btn} icon="square" onClick=${() => run(call("stop"))}>${t("Stop")}</${Btn}>` : html`<${Btn} k=${safe.length ? "secondary" : "primary"} icon="rotate-cw" disabled=${S.busy} onClick=${() => scan(EVERYTHING)}>${t("Scan Everything")}</${Btn}>`}
    </${Head}>
    ${pop && html`<div class="veil" onClick=${() => setPop(false)}></div><div class="pop" style="right:24px;top:${S.drives.length > 1 ? 245 : 195}px;width:500px;padding:20px"><h3 style="font:600 15px/20px Onest,Nunito">${t("Move {0} to the Recycle Bin?", size(sum(safe)))}</h3><p style="font-size:12px;line-height:17px;color:var(--text2);margin:6px 0 16px">${t("Only items marked Safe. They rebuild when needed, and you can put anything back from the Recycle Bin.")}</p><div style="display:flex;justify-content:flex-end;gap:8px"><${Btn} k="soft" icon="x" onClick=${() => { setPop(false); confirm(safe, "safe", true); }}>${t("Delete permanently")}</${Btn}><span class="grow"></span><${Btn} onClick=${() => setPop(false)}>${t("Cancel")}</${Btn}><${Btn} k="destructive" onClick=${() => { setPop(false); clean(safe.map(i => i.id), "safe"); }}>${t("Move to Recycle Bin")}</${Btn}></div></div>`}
    <div class="scroll" style="padding-top:8px">
      ${S.drives.length > 1 && html`<div class="drives"><div class="seg" role="radiogroup" aria-label=${t("Disk")}>${S.drives.map(d => html`<button role="radio" aria-checked=${d.root === S.disk.root} class=${d.root === S.disk.root ? "on" : ""} disabled=${S.busy} title=${t("{0} free", size(d.free))} onClick=${() => d.root !== S.disk.root && pickDrive(d.root)}><${Icon} n="hard-drive" s=${13} />${d.root.slice(0, 2)}${d.label ? html`<span>${d.label}</span>` : ""}</button>`)}</div></div>`}
      ${otherDrive() && html`<p class="foot" style="margin-bottom:12px">${t("App caches live on {0}. On this disk Wurge looks for large files, old project folders and the apps installed here.", S.systemRoot.slice(0, 2))}</p>`}
      ${(safe.length > 0 || safeBusy) && html`<div class="hero"><div class="tx"><b>${safe.length ? size(sum(safe)) : "…"}</b><h3>${t("can be cleaned safely")}</h3><p>${safeBusy ? html`<span class="shine">${t("Still looking…")}</span>` : t("{0} items: caches and developer leftovers that rebuild themselves", safe.length)}</p></div><${Btn} k="primary" z="large" icon="sparkles" disabled=${S.busy || busy || !safe.length} onClick=${() => setPop(!pop)}>${safe.length ? t("Clean {0}", size(sum(safe))) : t("Clean Safe Items")}</${Btn}></div>`}
      ${(groups.length > 0 || older.length > 0 || unused.length > 0 || S.scan?.comparing) && html`<div class="grouph">${t("Suggested for you")}</div><div class="ov">
        ${S.scan?.comparing && !groups.length && html`<div class="orow"><span class="tile" style="background-color:var(--c-largeFiles)"><${Icon} n="copy" s=${14} /></span><span class="tx"><h3>${t("Identical files")}</h3><p class="shine">${t("Comparing copies…")}</p></span></div>`}
        ${groups.length > 0 && html`<button class="orow" onClick=${() => reviewCopies(groups)}><span class="tile" style="background-color:var(--c-largeFiles)"><${Icon} n="copy" s=${14} /></span><span class="tx"><h3>${t("Identical files")}<span class="badge check">${t("Review first")}</span></h3><p>${t("{0} files have exact copies. Keep one of each.", groups.length)}</p></span><b>${size(spare(groups))}</b><${Icon} n="chevron-right" s=${13} /></button>`}
        ${[["old", older, "Older versions", "history"], ["unused", unused, "Apps you don't open", "clock"]].map(([k, l, n, icon]) => l.length > 0 && html`<button key=${k} class="orow" onClick=${() => open("apps")}><span class="tile" style="background-color:var(--c-apps)"><${Icon} n=${icon} s=${14} /></span><span class="tx"><h3>${t(n)}</h3><p title=${l.map(a => a.name).join(", ")}>${l.map(a => a.name).join(", ")}</p></span><b>${size(sum(l))}</b><${Icon} n="chevron-right" s=${13} /></button>`)}</div>`}
      <div class="sum"><b>${t("{0} used", size(used))}</b><span>${t("of {0}", size(S.disk.total))}</span><span>${t("{0} free", size(S.disk.free))}</span></div>
      <div class="disk">${cats.map(c => c[4]?.here > 0 && html`<div key=${c[0]} style="flex:${c[4].here / scale} 0 0;background:var(--c-${c[3]});opacity:${fade(c[0])}" ...${hover(c[0])}></div>`)}
        <div style="flex:${rest / scale} 0 0;background:var(--c-else);opacity:${fade("rest")}" ...${hover("rest")}></div><div style="flex:${S.disk.free / scale} 0 0;background:var(--c-free);opacity:${fade("free")}" ...${hover("free")}></div></div>
      <div class="ov">${cats.map(c => html`<button class="orow ${cls(c[0])}" onClick=${() => open(c[0])} ...${hover(c[0])}><span class="tile" style="background-color:var(--t-${c[3]}, var(--c-${c[3]}))"><${Icon} n=${c[2]} s=${15} w=${2.2} /></span><span class="tx"><h3>${t(c[1])}${c[0] === "large" || c[0] === "left" ? html`<span class="badge check">${t("Review first")}</span>` : ""}</h3>${note(c)}</span>${c[4] && html`<small>${share(c[4].here / scale)}</small>`}<b class=${c[4]?.live ? "" : "dim"}>${c[4] ? size(c[4].here) : "–"}</b><${Icon} n="chevron-right" s=${13} /></button>`)}</div>
      <div class="ov"><button class="orow ${cls("rest")}" onClick=${() => go("everything")} ...${hover("rest")}><span class="tile" style="background-color:var(--c-else)"><${Icon} n="hard-drive" s=${15} /></span><span class="tx"><h3>${t("Everything else")}</h3>${active("EverythingElse") ? html`<p class="shine">${t("Measuring…")}</p>` : html`<p>${t(otherDrive() ? "Everything on this disk Wurge doesn't sort" : "Windows, your documents and photos, and files Wurge doesn't sort")}</p>`}</span><small>${share(rest / scale)}</small><b>${size(rest)}</b><${Icon} n="chevron-right" s=${13} /></button>
        <div class="orow ${cls("free")}" ...${hover("free")}><span class="tile free"></span><span class="tx"><h3>${t("Free")}</h3><p>${t("Available for new files")}</p></span><small>${share(S.disk.free / scale)}</small><b>${size(S.disk.free)}</b><span style="width:13px"></span></div></div>
      ${(!otherDrive() || hidden.length > 0) && html`<div class="grouph">${t("Hidden in Windows")}</div>`}
      <div class="ov" hidden=${otherDrive() && !hidden.length}>${hidden.map(x => html`<div class="orow"><span class="tile" style="background-color:var(--c-else)"><${Icon} n="lock" s=${14} /></span><span class="tx"><h3>${x.name}</h3><p>${L(HIDDEN[x.name.toLowerCase()])}</p></span><b>${size(x.bytes)}</b></div>`)}
        ${!otherDrive() && html`<div class="orow"><span class="tile" style="background-color:var(--c-else)"><${Icon} n="settings" s=${14} /></span><span class="tx"><h3>${t("Windows' own cleanup")}</h3><p>${t("Old updates and Windows.old. Windows removes these itself in Settings.")}</p></span><${Btn} z="small" onClick=${() => run(call("openUrl", { url: "ms-settings:storagesense" }))}>${t("Open Settings")}</${Btn}></div>`}</div>
      ${S.binBytes > 0 && html`<p class="foot">${t("{0} of the used space is already in the Recycle Bin. Emptying it frees it.", size(S.binBytes))}</p>`}
      ${S.nextClean && html`<p class="foot" style="margin-top:4px">${t("Next scheduled clean: {0}", new Date(S.nextClean).toLocaleDateString(getLang(), { day: "numeric", month: "long" }))}</p>`}
    </div>`;
}
const HIDDEN = {
  "hiberfil.sys": { en: "Hibernation and Fast Startup. Managed by Windows.", tr: "Hazırda bekletme ve Hızlı Başlatma. Windows yönetir." },
  "pagefile.sys": { en: "Memory that doesn't fit in RAM. Managed by Windows.", tr: "RAM'e sığmayan bellek. Windows yönetir." },
  "swapfile.sys": { en: "Memory of paused Store apps. Managed by Windows.", tr: "Duraklatılmış Mağaza uygulamalarının belleği. Windows yönetir." },
};

// ---- App Caches and Dev Tools ----
export function CleanPage({ page }) {
  const P = PAGES[page], s = P.steps[0], v = view(page, { filter: "safe", sort: "big", search: "" });
  const all = items(s), safe = all.filter(i => i.safety === "Safe"), check = all.filter(i => i.safety !== "Safe"), busy = active(s);
  const shown = (v.filter === "safe" ? safe : v.filter === "check" ? check : all).filter(i => matches(i, v.search)).sort(SORTS[v.sort][1]);
  const picked = all.filter(i => v.sel.has(i.id)), live = figures(s)?.live;
  const row = i => html`<${Row} key=${i.id} i=${i} v=${v} />`;
  const tools = shown.filter(i => i.kind !== "projects"), groups = new Map();
  shown.filter(i => i.kind === "projects").forEach(i => groups.set(i.group, [...(groups.get(i.group) ?? []), i]));
  return html`<${Head} title=${P.title} sub=${busy ? t("Scanning {0}…", t(P.title)) : live ? t("{0} items · {1} recoverable", all.length, size(sum(all))) + " · " + lastScan([s]) : lastScan([s])}>
      <${RescanBtn} steps=${[s]} /><${Btn} k="primary" icon="trash-2" disabled=${!picked.length || S.busy || busy} onClick=${() => confirm(picked, "manual")}>${picked.length ? t("Clean Selected") + " · " + size(sum(picked)) : t("Clean Selected")}</${Btn}></${Head}>
    <div class="chips">${[["all", "All", all], ["safe", "Safe to Clean", safe], ["check", "Check First", check]].map(([k, n, l]) => html`<button class="chip ${v.filter === k ? "on " + k : ""}" onClick=${() => v.set({ filter: k })}>${t(n)}<b>${l.length}</b></button>`)}</div>
    <div class="bar2"><${SelectAll} list=${shown} v=${v} label=${v.filter === "safe" ? "Select All Safe" : "Select All"} /><span class="grow"></span><${Search} v=${v} /><${SortPick} v=${v} /></div>
    <div class="scroll"><${Failed} s=${s} />${busy && !live ? html`<${Skeleton} name=${P.title} />` : !live ? html`<${Empty} icon=${P.icon} title="Not scanned yet" text="Run a scan to see what can go." />`
      : !all.length ? html`<${Empty} icon="circle-check" title="No Caches Found" text="Nothing here takes up space worth cleaning." />` : !shown.length ? html`<${Empty} icon="search" title="Nothing matches" text="Try another filter or search." />`
        : html`${page === "dev" && tools.length > 0 && html`<div class="sec">${t("Tools")}</div>`}${tools.map(row)}${groups.size > 0 && html`<div class="sec">${t("Developer Projects")}</div>`}${[...groups].map(([g, l]) => html`<div key=${g} class="sec" style="font-size:12px;padding-top:6px"><${Icon} n="folder" s=${12} />${g?.split("\\").pop()}<small>${g}</small></div>${l.map(row)}`)}`}</div>`;
}

// ---- Large Files ----
const KINDS = [["video", "Videos"], ["image", "Images"], ["audio", "Audio"], ["pdf", "PDF"], ["archive", "Archives"], ["installer", "Installers"], ["document", "Documents"], ["vm", "Virtual Machines"], ["aimodel", "AI Models"], ["other", "Other"]];
export function LargeFiles() {
  const v = view("large", { filter: "all", sort: "big", search: "", age: "0", limit: 200 });
  const s = "LargeFiles", all = items(s), busy = active(s), live = figures(s)?.live;
  const dups = duplicates(), listed = new Map([...all, ...dups.flatMap(g => g.list)].map(i => [i.id, i]));
  const cut = Date.now() - v.age * 30.4 * 864e5;
  const pass = i => matches(i, v.search) && (v.age === "0" || i.modified && new Date(i.modified) < cut);
  const shown = all.filter(i => (v.filter === "all" || i.kind === v.filter) && pass(i)).sort(SORTS[v.sort][1]);
  const groups = dups.map(d => ({ ...d, list: d.list.filter(pass) })).filter(d => d.list.length > 1);
  const picked = [...listed.values()].filter(i => v.sel.has(i.id));
  const note = i => [L(i.kind === "aimodel" ? i.caption ?? { en: "AI model", tr: "Yapay zekâ modeli" } : ""), i.paths[0].replace(/\\[^\\]+$/, ""), i.modified && t("Last used {0}", when(i.modified))].filter(Boolean).join(" · ");
  const row = i => html`<${Row} key=${i.id} i=${i} v=${v} note=${note(i)} />`;
  return html`<${Head} title="Large Files" sub=${busy ? t("Scanning {0}…", t("Large Files")) : live ? t("{0} files · {1} to review", all.length, size(sum(all))) + " · " + lastScan([s]) : lastScan([s])}><${RescanBtn} steps=${[s]} /><${Btn} k="primary" icon="trash-2" disabled=${!picked.length || S.busy || busy} onClick=${() => confirm(picked, "largeFiles")}>${picked.length ? t("Delete Selected") + " · " + size(sum(picked)) : t("Delete Selected")}</${Btn}></${Head}>
    <div class="bar2" style="padding-top:0"><${Pick} value=${String(S.settings.largeFileMinBytes)} options=${[5e7, 1e8, 5e8, 1e9, 5e9].map(b => [String(b), t("Larger than {0}", size(b))])} onPick=${b => run(save({ largeFileMinBytes: +b }).then(() => scan([s])))} disabled=${busy} />
      <${Pick} value=${v.age} options=${[["0", t("Last used: Any time")], ["3", t("Not used in 3 months")], ["6", t("Not used in 6 months")], ["12", t("Not used in a year")]]} onPick=${age => v.set({ age })} /><span class="grow"></span><${Search} v=${v} /></div>
    <div class="chips">${[["all", "All", all.length], ["dup", "Duplicates", dups.length], ...KINDS.map(([k, n]) => [k, n, all.filter(i => i.kind === k).length])].filter(c => c[0] === "all" || c[2]).map(([k, n, c]) => html`<button class="chip ${v.filter === k ? "on" : ""}" onClick=${() => v.set({ filter: k, limit: 200 })}>${t(n)}<b>${c}</b></button>`)}</div>
    <div class="bar2"><${SelectAll} list=${v.filter === "dup" ? [] : shown} v=${v} /><span class="grow"></span>${v.filter === "dup" && groups.length > 0 && html`<${Btn} z="small" icon="copy" onClick=${() => reviewCopies(groups)}>${t("Delete extra copies…")}</${Btn}>`}<${SortPick} v=${v} /></div>
    <div class="scroll"><${Failed} s=${s} />${busy && !live ? html`<${Skeleton} name="Large Files" />` : !live ? html`<${Empty} icon="file-text" title="Not scanned yet" text="Run a scan to see what can go." />`
      : v.filter === "dup" ? groups.map(g => html`<div class="sec">${L(g.list[0].title)}<small>${t("{0} each", size(g.eachBytes))}</small></div>${g.list.map(row)}`)
        : !shown.length ? html`<${Empty} icon="search" title="Nothing matches" text="Try another filter or search." />` : html`${shown.slice(0, v.limit).map(row)}${shown.length > v.limit && html`<${Btn} k="soft" onClick=${() => v.set({ limit: v.limit + 300 })}>${t("Show more")}</${Btn}>`}`}</div>`;
}

// ---- Uninstaller ----
const APPS_VIEW = { tab: "apps", sort: "name", search: "", grid: true };
const APPSORT = { name: ["Name", (a, b) => a.name.localeCompare(b.name)], big: SORTS.big, old: ["Last used", (a, b) => new Date(a.lastUsed ?? 0) - new Date(b.lastUsed ?? 0)] };
export function Uninstaller() {
  const v = view("apps", APPS_VIEW), apps = allApps(), left = allLeftovers(), tools = allTools();
  const s = { apps: "Apps", left: "Leftovers", tools: "CommandLineTools" }[v.tab], busy = active(s), live = figures(s)?.live;
  const q = v.search.toLocaleLowerCase(), named = l => l.filter(a => a.name.toLocaleLowerCase().includes(q));
  const list = v.tab === "apps" ? named(apps).sort((APPSORT[v.sort] ?? APPSORT.name)[1]) : v.tab === "tools" ? named(tools).sort(APPSORT[v.sort === "big" ? "big" : "name"][1]) : left.filter(i => matches(i, v.search)).sort(SORTS.big[1]);
  const source = v.tab === "apps" ? apps : v.tab === "tools" ? tools : left, picked = source.filter(i => v.sel.has(i.id));
  const flip = i => { v.sel.has(i.id) ? v.sel.delete(i.id) : v.sel.add(i.id); update(); };
  const act = async () => {
    if (v.tab === "left") return confirm(picked, "leftovers");
    if (v.tab === "tools") return update({ sheet: { kind: "tools", list: picked } });
    update({ sheet: { kind: "uninstall", plans: null, off: new Set() } });
    const plans = await call("uninstallPlan", { ids: picked.map(a => a.id) });
    update({ sheet: { kind: "uninstall", plans, off: new Set() } });
  };
  const sub = a => v.tab === "tools" ? [a.manager, a.version].filter(Boolean).join(" · ") : [driveOf(a), a.publisher, a.version, a.lastUsed && t("Last used {0}", when(a.lastUsed))].filter(Boolean).join(" · ");
  // Older versions first, then what has sat unopened the longest.
  const suggested = v.tab === "apps" && !q ? apps.filter(a => a.suggestion).sort((a, b) => (a.suggestionKind === "old" ? 0 : 1) - (b.suggestionKind === "old" ? 0 : 1) || (a.suggestionKind === "old" ? a.name.localeCompare(b.name) : new Date(a.lastUsed) - new Date(b.lastUsed))) : [];
  const suggestions = suggested.length > 0 && html`<div class="sec">${t("Suggested to remove")}<small>${size(sum(suggested))}</small></div>${suggested.map(a => html`<button key=${"s" + a.id} class="row sugg" role="checkbox" aria-checked=${v.sel.has(a.id)} onClick=${() => flip(a)}><${Check} on=${v.sel.has(a.id)} /><span class="ico"><${ItemIcon} i=${{ iconPath: a.iconPath, glyph: "" }} /></span><span class="tx"><h3>${a.name}<span class="badge ${a.suggestionKind === "old" ? "check" : ""}">${t(a.suggestionKind === "old" ? "Older version" : "Not used")}</span></h3><p>${L(a.suggestion)}</p></span><span class="end"><b>${a.sizeBytes ? size(a.sizeBytes) : "–"}</b><small>${driveOf(a)}</small></span></button>`)}<div class="sec">${t("All apps")}</div>`;
  return html`<${Head} title="App Uninstaller" sub=${busy ? html`<span class="shine">${t("Scanning…")}</span>` : live ? t(v.tab === "apps" ? "{0} apps" : v.tab === "tools" ? "{0} tools" : "{0} items", source.length) + " · " + size(sum(source)) + " · " + lastScan([s]) : lastScan([s])}><${RescanBtn} steps=${PAGES.apps.steps} /><${Btn} k="primary" icon="trash-2" disabled=${!picked.length || S.busy || busy} onClick=${() => run(act())}>${t(v.tab === "apps" ? "Uninstall" : v.tab === "tools" ? "Remove" : "Clean Selected")}${picked.length ? " · " + size(sum(picked)) : ""}</${Btn}></${Head}>
    <div class="chips"><div class="seg">${[["apps", "Installed Apps", apps], ["left", "Leftovers", left], ["tools", "Command-Line Tools", tools]].map(([k, n, l]) => html`<button class=${v.tab === k ? "on" : ""} onClick=${() => v.set({ tab: k })}>${t(n)}<b>${l.length || ""}</b></button>`)}</div></div>
    <div class="bar2">${v.tab === "left" ? html`<${SelectAll} list=${list} v=${v} />` : html`<${Pick} value=${v.sort} options=${Object.entries(APPSORT).filter(([k]) => v.tab === "apps" || k !== "old").map(([k, [n]]) => [k, k === "old" ? t("Oldest") : t(n)])} onPick=${sort => v.set({ sort })} />`}<span class="grow"></span><${Search} v=${v} hint=${v.tab === "apps" ? "Search apps" : "Search"} />${v.tab === "apps" && html`<div class="seg" style="padding:2px"><button class=${v.grid ? "" : "on"} style="height:25px;padding:0 9px" aria-label="List" onClick=${() => v.set({ grid: false })}><${Icon} n="list" s=${14} /></button><button class=${v.grid ? "on" : ""} style="height:25px;padding:0 9px" aria-label="Grid" onClick=${() => v.set({ grid: true })}><${Icon} n="layout-grid" s=${14} /></button></div>`}</div>
    <div class="scroll"><${Failed} s=${s} />${busy && !live ? html`<${Skeleton} name="App Uninstaller" />` : !live ? html`<${Empty} icon="layout-grid" title="Not scanned yet" text="Run a scan to see what can go." />`
      : !source.length ? html`<${Empty} icon="circle-check" title=${v.tab === "left" ? "No leftovers" : "No tools found"} text=${v.tab === "left" ? "Nothing from deleted apps was found." : "Nothing installed through npm, uv, pipx, Cargo, .NET or Scoop."} />` : !list.length ? html`<${Empty} icon="search" title="Nothing matches" text="Try another filter or search." />`
        : v.tab === "left" ? list.map(i => html`<${Row} key=${i.id} i=${i} v=${v} note=${i.paths[0]} slim />`)
          : v.tab === "apps" && v.grid ? html`${suggestions}<div class="grid">${list.map(a => html`<button key=${a.id} class="appt ${v.sel.has(a.id) ? "on" : ""}" role="checkbox" aria-checked=${v.sel.has(a.id)} title=${sub(a)} onClick=${() => flip(a)}><${Check} round on=${v.sel.has(a.id)} /><${AppIcon} a=${a} /><h3>${a.name}</h3>${a.year && html`<span class="year">${a.year}</span>`}<small>${[driveOf(a), a.sizeBytes ? size(a.sizeBytes) : "–"].filter(Boolean).join(" · ")}</small></button>`)}</div>`
            : html`${suggestions}${list.map(a => html`<button key=${a.id} class="row slim" role="checkbox" aria-checked=${v.sel.has(a.id)} onClick=${() => flip(a)}><${Check} on=${v.sel.has(a.id)} /><span class="ico"><${ItemIcon} i=${{ iconPath: a.iconPath, glyph: v.tab === "tools" ? "box" : "" }} /></span><span class="tx"><h3>${a.name}</h3><p class="one">${sub(a)}</p></span><span class="end"><b>${a.sizeBytes ? size(a.sizeBytes) : "–"}</b></span></button>`)}`}</div>`;
}
const AppIcon = ({ a }) => {
  const [bad, setBad] = useState(false);
  return a.iconPath && !bad && iconUrl(a.iconPath) ? html`<img src=${iconUrl(a.iconPath)} loading="lazy" alt="" onError=${() => setBad(true)} />` : html`<span class="ni"><${Icon} n="app-window" s=${40} w=${1.3} /></span>`;
};

// ---- Everything else ----
const BUCKETS = [["managedInApps", "Managed in Apps", "app-window"], ["yourFiles", "Your Files", "user"], ["leftAlone", "Left Alone", "lock"], ["managedByWindows", "Managed by Windows", "monitor"]];
/** Squarified treemap (Bruls, Huizing, van Wijk). */
function squarify(tiles, W, H) {
  const out = [], total = sum(tiles, x => x.bytes); if (!total) return out;
  let list = tiles.map(d => ({ d, a: d.bytes / total * W * H })), x = 0, y = 0, w = W, hh = H;
  const worst = (row, s, side) => { const m = Math.max(...row.map(r => r.a)), n = Math.min(...row.map(r => r.a)); return Math.max(side * side * m / (s * s), s * s / (side * side * n)); };
  while (list.length) {
    const side = Math.min(w, hh); const row = [list[0]]; let s = list[0].a, i = 1;
    while (i < list.length && worst([...row, list[i]], s + list[i].a, side) <= worst(row, s, side)) { row.push(list[i]); s += list[i].a; i++; }
    const thick = s / side; let at = 0;
    for (const r of row) { const len = r.a / thick; out.push(w >= hh ? { ...r.d, x, y: y + at, w: thick, h: len } : { ...r.d, x: x + at, y, w: len, h: thick }); at += len; }
    if (w >= hh) { x += thick; w -= thick; } else { y += thick; hh -= thick; }
    list = list.slice(i);
  }
  return out;
}
export function EverythingElse() {
  const v = view("everything", { only: null }), st = step("EverythingElse"), busy = active("EverythingElse"), tiles = st.tiles ?? [];
  const box = useRef(), [w, setW] = useState(672);
  useEffect(() => { if (!box.current) return; const o = new ResizeObserver(e => setW(e[0].contentRect.width)); o.observe(box.current); return () => o.disconnect(); }, [tiles.length > 0]);
  const map = useMemo(() => {
    const use = tiles.filter(x => !v.only || x.bucket === v.only), min = sum(use, x => x.bytes) * .004;
    const big = use.filter(x => x.bytes >= min), rest = BUCKETS.map(([k]) => use.filter(x => x.bytes < min && x.bucket === k)).filter(l => l.length).map(l => ({ name: t("{0} smaller", l.length), bytes: sum(l, x => x.bytes), bucket: l[0].bucket }));
    return squarify([...big, ...rest].sort((a, b) => b.bytes - a.bytes), w - 12, 458);
  }, [st.tiles, v.only, w, getLang()]);
  return html`<${Head} title="Everything else" back=${() => go("overview")} sub=${busy ? html`<span class="shine">${t("Measuring the disk…")}</span>` : tiles.length ? size(sum(tiles, x => x.bytes)) + " · " + ago(st.at) : t("Not scanned yet")}>${busy ? html`<${Btn} icon="square" onClick=${() => run(call("stop"))}>${t("Stop")}</${Btn}>` : html`<${Btn} icon="rotate-cw" onClick=${() => scan(["EverythingElse"])}>${t("Measure again")}</${Btn}>`}</${Head}>
    <div class="scroll"><${Failed} s="EverythingElse" />${!tiles.length ? busy ? html`<div class="empty"><i class="spin" style="width:24px;height:24px"></i><h3>${t("Measuring the disk…")}</h3><p>${t("This can take a few minutes.")}</p></div>` : html`<${Empty} icon="hard-drive" title="Not scanned yet" text="Run a scan to see what can go." />` : html`
      <div class="buckets">${BUCKETS.map(([k, n]) => html`<button class="bucket ${v.only && v.only !== k ? "off" : ""}" aria-pressed=${v.only === k} onClick=${() => v.set({ only: v.only === k ? null : k })}><span><i style="background:var(--b-${k})"></i>${t(n)}</span><b>${size(sum(tiles.filter(x => x.bucket === k), x => x.bytes))}</b></button>`)}</div>
      <div class="map" ref=${box}>${map.map(m => html`<button style="left:${m.x + 7}px;top:${m.y + 7}px;width:${Math.max(1, m.w - 2)}px;height:${Math.max(1, m.h - 2)}px;background:var(--b-${m.bucket});${m.bucket === "managedByWindows" ? "color:var(--b-win-label);" : ""}${m.w < 34 || m.h < 20 ? "padding:0;" : ""}" title="${m.name}\n${size(m.bytes)}${m.path ? "\n" + m.path : ""}" onClick=${() => m.path && run(call("reveal", { path: m.path }))}>${m.w > 52 && m.h > 22 && html`<span>${m.name}</span>`}${m.w > 52 && m.h > 38 && html`<small>${size(m.bytes)}</small>`}</button>`)}</div>
      <p class="foot">${t("This map is read-only. Click a tile to open its folder.")}</p>`}</div>`;
}

// ---- AI ----
export function AiPage() {
  const v = view("ai", { sort: "big", search: "" }), st = step("Ai"), busy = active("Ai"), all = items("Ai").filter(i => matches(i, v.search)).sort(SORTS[v.sort][1]);
  const picked = items("Ai").filter(i => v.sel.has(i.id)), log = useRef();
  useEffect(() => { if (S.models === null && S.settings.aiConsent) { S.models = []; call("aiModels").then(models => update({ models })).catch(() => { }); } }, [S.settings.aiConsent]);
  useEffect(() => { if (log.current) log.current.scrollTop = 1e9; }, [S.aiLog.length]);
  const go = () => { S.aiLog = []; scan(["Ai"]); };
  if (!S.settings.aiConsent) return html`<${Head} title="AI Scan" sub="opencode" /><div class="scroll"><div class="consent"><${Icon} n="sparkles" s=${26} w=${1.7} /><h3>${t("Let AI look at the folders Wurge doesn't know")}</h3><p style="color:var(--text2);line-height:19px">${t("Wurge runs the opencode on this PC in the background. No key or account is needed: it uses opencode's free models.")}</p><ul><li>${t("What Wurge sends: up to 60 app folder paths without your user name, their size and age. Never file names or contents. opencode adds its own system note, which includes its folder paths and so your Windows user name.")}</li><li>${t("They go to the provider of the model you pick. Free models may use what they receive for training.")}</li><li>${t("The AI only labels folders. It can't run commands or delete anything, and every suggestion is Check First.")}</li></ul><div><${Btn} k="primary" icon="sparkles" onClick=${() => run(save({ aiConsent: true }).then(go))}>${t("Allow and scan")}</${Btn}></div></div></div>`;
  const models = S.models ?? [], mine = models.filter(m => !m.free);
  const cls = l => l.startsWith("#") ? "com" : l.startsWith(">") ? "cmd" : l.startsWith("!") ? "err" : "c-" + l.trim().split(/\s/)[0];
  return html`<${Head} title="AI Scan" sub=${busy ? html`<span class="shine">${t("Scanning…")}</span>` : st.items ? t("{0} suggestions · {1}", items("Ai").length, size(sum(items("Ai")))) + " · " + lastScan(["Ai"]) : lastScan(["Ai"])}>${busy ? html`<${Btn} icon="square" onClick=${() => run(call("stop"))}>${t("Stop")}</${Btn}>` : html`<${Btn} k=${st.items ? "secondary" : "primary"} icon="sparkles" onClick=${go}>${t(st.items ? "Rescan" : "Scan")}</${Btn}>`}<${Btn} k="primary" icon="trash-2" disabled=${!picked.length || S.busy || busy} onClick=${() => confirm(picked, "ai")}>${t("Clean Selected")}${picked.length ? " · " + size(sum(picked)) : ""}</${Btn}></${Head}>
    <div class="scroll"><div class="term"><header><${Icon} n="square-terminal" s=${13} />opencode<${Pick} disabled=${busy} value=${S.settings.aiModel ?? ""} options=${[["", t("Automatic (free)")], { group: t("Free, no key"), options: models.filter(m => m.free).map(m => [m.id, m.id]) }, ...(mine.length ? [{ group: t("Your own accounts"), options: mine.map(m => [m.id, m.id]) }] : [])]} onPick=${m => run(save({ aiModel: m || null }))} /></header><pre ref=${log}>${S.aiLog.length ? S.aiLog.map(l => html`<div class=${cls(l)}>${l}</div>`) : html`<div class="com"># ${t("Ready. Press Scan.")}</div>`}${busy && html`<div class="com">…</div>`}</pre></div>
      <${Failed} s="Ai" />
      ${st.items && !busy && !all.length && !st.error ? html`<div style="height:220px"><${Empty} icon="circle-check" title="No suggestions" text="The AI found nothing that's clearly junk." /></div>` : ""}
      ${all.length > 0 && html`<div class="note check" style="margin-bottom:12px"><${Icon} n="triangle-alert" s=${14} /><span>${t("AI can be wrong. Look at each folder before you remove it.")}</span></div>${all.map(i => html`<${Row} key=${i.id} i=${i} v=${v} />`)}`}</div>`;
}

// ---- Settings ----
const SRow = ({ title, text, children, ...p }) => html`<div class="srow" ...${p}><div class="tx">${t(title)}${text && html`<p>${text}</p>`}</div>${children}</div>`;
export function Settings() {
  const s = S.settings, set = p => run(save(p));
  const names = l => l?.length ? l.length === 1 ? l[0].split("\\").pop() || l[0] : t("{0} items", l.length) : null;
  return html`<${Head} title="Settings" sub="" /><div class="scroll set">
    <h4>${t("General")}</h4><div class="inset">
      <${SRow} title="Keep Wurge in the tray" text=${t(s.keepInTray ? "Keeps running after you close the window." : "Quits when you close the window.")}><${Switch} label=${t("Keep Wurge in the tray")} on=${s.keepInTray} onClick=${() => set({ keepInTray: !s.keepInTray })} /></${SRow}>
      <${SRow} title="Launch Wurge at sign-in" text=${t("Starts quietly in the tray.")}><${Switch} label=${t("Launch Wurge at sign-in")} on=${s.launchAtLogin} onClick=${() => set({ launchAtLogin: !s.launchAtLogin })} /></${SRow}>
      <${SRow} title="Scan when Wurge opens" text=${s.scanOnOpen ? "" : t("Each category scans when you open its tab.")}><${Switch} label=${t("Scan when Wurge opens")} on=${s.scanOnOpen} onClick=${() => set({ scanOnOpen: !s.scanOnOpen })} /></${SRow}>
      <${SRow} title="Appearance"><div class="themes">${[["auto", "Auto"], ["light", "Light"], ["dark", "Dark"]].map(([k, n]) => html`<button class=${s.theme === k ? "on" : ""} aria-pressed=${s.theme === k} onClick=${() => set({ theme: k })}><img src="icons/appearance-${k}.png" alt="" />${t(n)}</button>`)}</div></${SRow}>
      <${SRow} title="Language"><${Pick} value=${s.language} options=${[["system", t("System default")], ["tr", "Türkçe"], ["en", "English"]]} onPick=${language => set({ language })} /></${SRow}></div>
    <h4>${t("Cleaning")}</h4><div class="inset">
      <${SRow} title="Clean automatically" text=${t("Moves Safe items to the Recycle Bin on a schedule while Wurge is in the tray.")}>${s.autoClean && html`<${Pick} value=${s.autoCleanEvery} options=${[["daily", t("Daily")], ["weekly", t("Weekly")], ["monthly", t("Monthly")]]} onPick=${autoCleanEvery => set({ autoCleanEvery })} />`}<${Switch} label=${t("Clean automatically")} on=${s.autoClean} onClick=${() => set({ autoClean: !s.autoClean })} /></${SRow}>
      <${SRow} title="Projects count as stale after"><${Pick} value=${String(s.staleProjectMonths)} options=${[["1", "1 month"], ["3", "3 months"], ["6", "6 months"], ["12", "12 months"], ["24", "2 years"]].map(([k, n]) => [k, t(n)])} onPick=${m => set({ staleProjectMonths: +m })} /></${SRow}>
      <button class="srow" onClick=${() => update({ sheet: { kind: "folders", key: "excluded", title: "Excluded folders", text: "Scans skip these folders and everything inside them." } })}><div class="tx">${t("Excluded folders")}</div><span class="val">${names(s.excluded) ?? t("None")}<${Icon} n="chevron-right" s=${13} /></span></button>
      <button class="srow" onClick=${() => update({ sheet: { kind: "folders", key: "extraFolders", title: "Other folders to scan", text: "Large Files and projects are also looked for in these folders." } })}><div class="tx">${t("Other folders to scan")}<p>${t("Home folders are always scanned. Add a drive or folder.")}</p></div><span class="val">${names(s.extraFolders) ?? t("None added")}<${Icon} n="chevron-right" s=${13} /></span></button></div>
    <h4>${t("AI Scan")}</h4><div class="inset">
      <${SRow} title="opencode" text=${t(S.openCode ? "Found. The AI Scan tab uses it, no key needed." : "Not found on this PC. Install opencode to add the AI Scan tab.")}>${S.openCode ? html`<span class="badge safe"><${Icon} n="check" s=${11} w=${3} /></span>` : html`<${Btn} z="small" onClick=${() => run(call("openUrl", { url: "https://opencode.ai" }))}>${t("How to install")}</${Btn}>`}</${SRow}>
      ${S.openCode && html`<${SRow} title="AI scan permission" text=${t("Folder names and sizes may be sent to the model you pick.")}><${Switch} label=${t("AI scan permission")} on=${s.aiConsent} onClick=${() => set({ aiConsent: !s.aiConsent })} /></${SRow}>`}</div>
    <h4>${t("History")}</h4><div class="inset"><button class="srow" onClick=${() => update({ sheet: { kind: "history" } })}><div class="tx">${t("Cleaning history")}</div><span class="val">${S.history.length ? t("{0} cleans", S.history.length) : t("Nothing here yet")}<${Icon} n="chevron-right" s=${13} /></span></button></div></div>`;
}

// ---- About ----
export function About() {
  const link = (icon, title, f) => html`<button class="arow" onClick=${f}><${Icon} n=${icon} s=${15} /><span>${t(title)}</span><${Icon} n="chevron-right" s=${13} /></button>`;
  const what = [["inbox", "App caches", "Rebuildable cache folders in AppData"], ["globe", "Browser caches per profile", "Cache only, never history, passwords or cookies"], ["hammer", "Common developer caches", "Rebuildable project output such as node_modules"], ["scroll-text", "Logs, crash reports and old temp files", "User logs and temporary files older than a week"]];
  return html`<${Head} title="About" sub="" /><div class="scroll"><div class="about"><div class="id"><img src="icons/app.png" alt="" /><h2>Wurge</h2><span class="badge">${t("Version {0}", S.version ?? "")}</span></div>
    <div class="inset stat">${S.lifetimeBytes > 0 ? html`<h5>${t("Cleaned so far")}</h5><b>${size(S.lifetimeBytes)}</b>` : html`<${Icon} n="sparkles" s=${22} /><h3>${t("Nothing cleaned yet")}</h3><p style="color:var(--text2)">${t("Run your first scan to get started")}</p>`}</div>
    <div><div class="grouph">${t("What Wurge can clean")}</div><div class="inset">${what.map(([i, a, b]) => html`<div class="arow"><${Icon} n=${i} s=${16} /><div>${t(a)}<p>${t(b)}</p></div></div>`)}</div></div>
    <p class="foot" style="font-size:12px;line-height:17px">${t("Cleaning goes to the Recycle Bin unless you choose to delete for good. Wurge never empties the bin and never touches Windows, Program Files, passwords or your documents on its own.")}</p>
    <div class="inset">${link("code", "Original Purge on GitHub", () => run(call("openUrl", { url: "https://github.com/jithin-sabu/purge-app" })))}${link("trash-2", "Open the Recycle Bin", () => run(call("openBin")))}${link("sparkles", "Replay onboarding", () => update({ onboarding: "welcome" }))}</div>
    <p class="foot" style="text-align:center">${t("Based on Purge by Jithin Sabu (MIT)")}</p></div></div>`;
}
