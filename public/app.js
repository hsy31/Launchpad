const $ = (s, r = document) => r.querySelector(s);
const $$ = (s, r = document) => Array.from(r.querySelectorAll(s));

const state = {
  apps: [],
  folders: [],
  categories: [],
  query: '',
  cat: 'all',
  stamp: '',
  recents: [],
  focusIndex: -1,
  pending: new Set(),
};

const RECENTS_KEY = 'launchpad.recents.v1';
const MAX_RECENTS = 8;
const desktopIconsUi = { hidden: false, busy: false, loaded: false, error: '' };

/* ---------- clock ---------- */
function tick() {
  const now = new Date();
  const hh = String(now.getHours()).padStart(2, '0');
  const mm = String(now.getMinutes()).padStart(2, '0');
  $('#clock').textContent = `${hh}:${mm}`;
  const week = ['周日', '周一', '周二', '周三', '周四', '周五', '周六'][now.getDay()];
  $('#date').textContent = `${now.getFullYear()}年${now.getMonth() + 1}月${now.getDate()}日 · ${week}`;
}

/* ---------- data ---------- */
async function load() {
  const res = await fetch('/api/apps', { cache: 'no-store' });
  const data = await res.json();
  state.folders = (data.folders || []).map((f) => ({
    id: f.id,
    name: f.name,
    category: 'dir',
    icon: f.icon,
    kind: 'dir',
    count: f.count,
    note: f.note,
    target: f.path,
    cmd: f.cmd || f.path,
    args: f.args || null,
    keywords: [f.name, f.path, f.note],
  }));
  state.apps = [...(data.apps || []), ...state.folders];
  state.categories = data.categories || [];
  state.stamp = data.generatedAt || Date.now();
  try {
    state.recents = JSON.parse(localStorage.getItem(RECENTS_KEY) || '[]').filter((id) =>
      state.apps.some((a) => a.id === id)
    );
  } catch {
    state.recents = [];
  }
  const appCount = (data.apps || []).length;
  const withIcon = state.apps.filter((a) => a.icon).length;
  $('#stat').textContent = `${appCount} 个应用 · ${state.folders.length} 个文件夹 · ${withIcon} 个图标`;
  $('#status-left').textContent = `目录生成于 ${data.generatedAt || '未知'}`;
  renderNav();
  render();
}

/* ---------- real Windows desktop icons ---------- */
function renderDesktopIconsButton() {
  const btn = $('#desktop-icons');
  if (!btn) return;
  const ui = desktopIconsUi;
  btn.dataset.hidden = String(ui.hidden);
  btn.classList.toggle('busy', ui.busy);
  btn.disabled = ui.busy || !ui.loaded;
  btn.setAttribute('aria-busy', ui.busy ? 'true' : 'false');
  const label = $('#desktop-icons-label');
  if (!ui.loaded) {
    label.textContent = '桌面图标';
    btn.title = ui.error ? `无法读取桌面图标状态：${ui.error}` : '正在读取桌面图标状态…';
    btn.setAttribute('aria-label', btn.title);
    return;
  }
  label.textContent = ui.busy ? '处理中…' : ui.hidden ? '恢复所有图标' : '隐藏桌面图标';
  btn.title = ui.hidden ? '桌面图标已全部隐藏，包括启动台快捷方式；点击恢复所有图标，包括以前隐藏的分类和此电脑' : '点击隐藏全部桌面图标，包括启动台快捷方式；搜索不会改变桌面图标';
  btn.setAttribute('aria-label', label.textContent);
}

async function desktopIconsRequest(action) {
  let res;
  try {
    res = await fetch(
      '/api/desktop-icons',
      action === 'status'
        ? { cache: 'no-store' }
        : { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ action }) }
    );
  } catch {
    throw new Error('无法连接启动台本地服务');
  }
  let data = null;
  try {
    data = await res.json();
  } catch {
    /* 下面统一报错 */
  }
  if (!res.ok || !data || !data.ok) throw new Error((data && data.error) || `桌面图标操作失败（${res.status}）`);
  return data;
}

async function loadDesktopIconState() {
  const ui = desktopIconsUi;
  if (ui.busy) return;
  try {
    const data = await desktopIconsRequest('status');
    ui.hidden = !!data.hidden;
    ui.loaded = true;
    ui.error = '';
  } catch (e) {
    ui.error = e.message || '无法读取桌面图标状态';
  }
  renderDesktopIconsButton();
}

async function applyDesktopIconVisibility(wantHidden) {
  const ui = desktopIconsUi;
  if (ui.busy) return false;
  ui.busy = true;
  renderDesktopIconsButton();
  try {
    const data = await desktopIconsRequest(wantHidden ? 'hide' : 'show');
    ui.hidden = !!data.hidden;
    ui.loaded = true;
    ui.error = '';
    if (ui.hidden !== wantHidden) throw new Error('Windows 桌面图标状态没有切换成功');
    if (data.changed) {
      if (wantHidden) {
        const t = pushToast('已隐藏全部桌面图标<span class="sub">包括桌面的启动台快捷方式 · 点「恢复所有图标」全部恢复</span>', 'ok', '#8fb4ff');
        setTimeout(() => dismissToast(t), 4700);
      } else {
        const t = pushToast('已恢复所有桌面图标<span class="sub">以前隐藏的图标和此电脑也已显示</span>', 'ok', '#7de3c3');
        setTimeout(() => dismissToast(t), 2600);
      }
    }
    return true;
  } catch (e) {
    ui.error = e.message || '桌面图标操作失败';
    const t = pushToast(`桌面图标操作失败<span class="sub">${escapeHtml(ui.error)}</span>`, 'err', '#f87171');
    setTimeout(() => dismissToast(t), 5200);
    return false;
  } finally {
    ui.busy = false;
    renderDesktopIconsButton();
  }
}

async function toggleDesktopIcons() {
  const ui = desktopIconsUi;
  if (ui.busy || !ui.loaded) return;
  await applyDesktopIconVisibility(!ui.hidden);
}

const catOf = (id) => state.categories.find((c) => c.id === id) || { accent: '#6ea8ff', name: id, en: '' };

/* ---------- nav ---------- */
function renderNav() {
  const nav = $('#nav');
  const items = [
    { id: 'all', name: '全部应用', en: 'ALL', accent: '#c7d2e6', count: state.apps.length },
    ...state.categories.map((c) => ({
      id: c.id,
      name: c.name,
      en: c.en,
      accent: c.accent,
      count: state.apps.filter((a) => a.category === c.id).length,
    })),
  ];
  nav.innerHTML = items
    .map(
      (it) => `
      <button class="nav-item ${state.cat === it.id ? 'active' : ''}" data-cat="${it.id}"
              style="--nav-accent:${it.accent}">
        <span class="swatch" style="color:${it.accent}"></span>
        <span class="label">${escapeHtml(it.name)}</span>
        <span class="count">${it.count}</span>
      </button>`
    )
    .join('');
}

/* ---------- rendering ---------- */
function escapeHtml(s) {
  return String(s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
}

function matchScore(app, q) {
  if (!q) return 0;
  const name = app.name.toLowerCase();
  const keys = (app.keywords || []).map((k) => k.toLowerCase());
  if (name.startsWith(q)) return 0;
  if (keys.some((k) => k.startsWith(q))) return 1;
  if (name.includes(q)) return 2;
  if (keys.some((k) => k.includes(q))) return 3;
  const cat = catOf(app.category);
  if ((cat.name || '').includes(q)) return 4;
  return -1;
}

function cardHtml(app, index, accent) {
  const icon = app.icon
    ? `<img src="${app.icon}?v=${encodeURIComponent(state.stamp)}" alt="" loading="lazy" draggable="false" />`
    : `<div class="mono">${escapeHtml((app.name || '?').trim().charAt(0).toUpperCase())}</div>`;
  const tag =
    app.kind === 'dir'
      ? `${app.count ?? 0} 项`
      : app.kind === 'url'
        ? 'STEAM'
        : 'APP';
  return `
    <div class="card${app.kind === 'dir' ? ' dir' : ''}" data-id="${app.id}" data-kind="${app.kind}" tabindex="0" role="button"
         style="--i:${index};--card-accent:${accent}" aria-label="${app.kind === 'dir' ? '打开' : '启动'} ${escapeHtml(app.name)}">
      <span class="tag">${escapeHtml(tag)}</span>
      <div class="icon-box">${icon}</div>
      <div class="name">${escapeHtml(app.name)}</div>
    </div>`;
}

function sectionHtml(title, en, accent, apps, startIndex) {
  if (!apps.length) return '';
  return `
    <section class="section">
      <div class="section-head">
        <h2 style="color:#f2f4f9">${escapeHtml(title)}</h2>
        <span class="en">${escapeHtml(en || '')}</span>
        <span class="rule"></span>
        <span class="n">${apps.length}</span>
      </div>
      <div class="grid">
        ${apps.map((a, i) => cardHtml(a, startIndex + i, accent)).join('')}
      </div>
    </section>`;
}

let painted = false;

function render() {
  const q = state.query.trim().toLowerCase();
  const content = $('#content');
  const empty = $('#empty');
  let html = '';
  let idx = 0;
  // 首次绘制走入场动画，之后的重绘（最近使用变化、切换分类）不再逐张重播，避免整页闪一下
  content.classList.toggle('no-anim', painted);
  painted = true;

  if (q) {
    const hits = state.apps
      .map((a) => ({ a, s: matchScore(a, q) }))
      .filter((x) => x.s >= 0)
      .sort((x, y) => x.s - y.s || x.a.name.localeCompare(y.a.name, 'zh'))
      .map((x) => x.a);
    if (!hits.length) {
      content.innerHTML = '';
      empty.hidden = false;
      setStatus(`没有找到与「${state.query}」相关的应用`);
      return;
    }
    empty.hidden = true;
    html = sectionHtml('搜索结果', 'RESULTS', '#8fb4ff', hits, 0);
    content.innerHTML = html;
    setStatus(`找到 ${hits.length} 个应用 · 回车启动第一个`);
    bindCards();
    resetFocus();
    return;
  }

  empty.hidden = true;

  if (state.cat === 'all') {
    const recentApps = state.recents.map((id) => state.apps.find((a) => a.id === id)).filter(Boolean);
    html += sectionHtml('最近使用', 'RECENT', '#8fb4ff', recentApps, 0);
    idx = recentApps.length;
    for (const c of state.categories) {
      const apps = state.apps.filter((a) => a.category === c.id);
      html += sectionHtml(c.name, c.en, c.accent, apps, idx);
      idx += apps.length;
    }
  } else {
    const c = catOf(state.cat);
    const apps = state.apps.filter((a) => a.category === state.cat);
    html += sectionHtml(c.name, c.en, c.accent, apps, 0);
  }

  content.innerHTML = html;
  setStatus(defaultStatus());
  bindCards();
  resetFocus();
}

function setStatus(text) {
  $('#status-right').textContent = text;
}

/* 悬停时整张卡片向上弹起两次、放大后停住；移开时快速平滑落回原位。
   形变只交给 Web Animations 控制，避免 CSS 过渡在背后继续跑、造成离场滞留。 */
const CARD_HOP = [
  { transform: 'translateY(0px) scale(1)', offset: 0, easing: 'cubic-bezier(0.22, 0.9, 0.24, 1)' },
  { transform: 'translateY(-20px) scale(1.105)', offset: 0.26, easing: 'ease-in' },
  { transform: 'translateY(-4px) scale(1.045)', offset: 0.46, easing: 'ease-out' },
  { transform: 'translateY(-15px) scale(1.085)', offset: 0.64, easing: 'ease-in' },
  { transform: 'translateY(-7px) scale(1.063)', offset: 0.81, easing: 'ease-out' },
  { transform: 'translateY(-10px) scale(1.075)', offset: 1 },
];
const ICON_HOP = [
  { transform: 'translateY(0px) scale(1)', offset: 0, easing: 'cubic-bezier(0.22, 0.9, 0.24, 1)' },
  { transform: 'translateY(-6px) scale(1.145)', offset: 0.26, easing: 'ease-in' },
  { transform: 'translateY(-1.2px) scale(1.08)', offset: 0.46, easing: 'ease-out' },
  { transform: 'translateY(-4.5px) scale(1.126)', offset: 0.64, easing: 'ease-in' },
  { transform: 'translateY(-2.1px) scale(1.096)', offset: 0.81, easing: 'ease-out' },
  { transform: 'translateY(-3px) scale(1.105)', offset: 1 },
];
const HOP_MS = 620;
const SETTLE_MS = 230;
const SETTLE_EASE = 'cubic-bezier(0.22, 0.8, 0.28, 1)';
const cardHops = new WeakMap();

function trackHop(el, animations) {
  cardHops.set(el, animations);
}

function stopCardHop(el) {
  const running = cardHops.get(el);
  if (running) {
    cardHops.delete(el);
    running.forEach((a) => a.cancel());
  }
}

function withStart(frames, transform) {
  if (!transform || transform === 'none') return frames;
  return [{ ...frames[0], transform }, ...frames.slice(1)];
}

function hopCard(el) {
  if ((calmQuery && calmQuery.matches) || typeof el.animate !== 'function') return;
  const icon = el.querySelector('.icon-box');
  const previous = cardHops.get(el);
  let fromCard = null;
  let fromIcon = null;
  if (previous && previous.some((a) => a.playState === 'running')) {
    fromCard = getComputedStyle(el).transform;
    if (icon) fromIcon = getComputedStyle(icon).transform;
  }
  stopCardHop(el);
  try {
    /* forwards：跳动停在最大位时由动画自己保持放大；指针移开后仍能读到真实起点，再平滑落回。 */
    const animations = [el.animate(withStart(CARD_HOP, fromCard), { duration: HOP_MS, fill: 'forwards' })];
    if (icon) animations.push(icon.animate(withStart(ICON_HOP, fromIcon), { duration: HOP_MS, fill: 'forwards' }));
    trackHop(el, animations);
  } catch {
    /* 不支持 Web Animations 时仍保留 CSS 的放大悬停效果 */
  }
}

function settleCardHop(el) {
  const previous = cardHops.get(el);
  if (!previous) return;
  /* 入场动画可能早已结束、停在放大位；只要这次悬停由我们接管过，就仍然平滑落回。 */
  const icon = el.querySelector('.icon-box');
  const fromCard = getComputedStyle(el).transform;
  const fromIcon = icon ? getComputedStyle(icon).transform : null;
  stopCardHop(el);
  if ((calmQuery && calmQuery.matches) || typeof el.animate !== 'function') return;
  try {
    /* mouseleave 派发时 :hover 可能尚未刷新，直接写明确目标，避免误把悬停位当成落点。 */
    const focused = el.classList.contains('focus');
    const toCard = focused ? 'translateY(-10px) scale(1.075)' : 'translateY(0px) scale(1)';
    const toIcon = focused ? 'translateY(-3px) scale(1.105)' : 'translateY(0px) scale(1)';
    const animations = [];
    if (fromCard !== 'none') {
      animations.push(el.animate([{ transform: fromCard }, { transform: toCard }], { duration: SETTLE_MS, easing: SETTLE_EASE }));
    }
    if (icon && fromIcon && fromIcon !== 'none') {
      animations.push(icon.animate([{ transform: fromIcon }, { transform: toIcon }], { duration: SETTLE_MS, easing: SETTLE_EASE }));
    }
    if (animations.length) trackHop(el, animations);
  } catch {
    /* 动画不可用时直接回到 CSS 静态状态 */
  }
}

function bindCards() {
  $$('.card').forEach((el) => {
    el.addEventListener('click', () => launch(el));
    el.addEventListener('mouseenter', () => {
      hopCard(el);
      const app = state.apps.find((a) => a.id === el.dataset.id);
      if (!app) return;
      const where = app.kind === 'url' ? '链接' : app.kind === 'dir' ? '路径' : '目标';
      setStatus(`${where} · ${app.target || app.cmd}`);
    });
    el.addEventListener('mouseleave', () => {
      settleCardHop(el);
      setStatus(defaultStatus());
    });
    el.addEventListener('pointerdown', () => stopCardHop(el));
  });
}

function defaultStatus() {
  return state.query ? '回车启动第一个结果' : '点击卡片启动 · 方向键移动 · 回车打开';
}

function cards() {
  return $$('.card');
}

function resetFocus() {
  state.focusIndex = -1;
  $$('.card.focus').forEach((el) => el.classList.remove('focus'));
}

function columns() {
  const all = cards();
  if (!all.length) return 1;
  const top = all[0].offsetTop;
  let n = 0;
  for (const c of all) {
    if (c.offsetTop === top) n++;
    else break;
  }
  return Math.max(1, n);
}

function moveFocus(delta) {
  const all = cards();
  if (!all.length) return;
  const cols = columns();
  let i = state.focusIndex;
  if (i < 0) i = delta > 0 ? -1 : all.length;
  const step = Math.abs(delta) === 1 ? 1 : cols;
  let next = i + (delta > 0 ? step : -step);
  if (next < 0) next = 0;
  if (next > all.length - 1) next = all.length - 1;
  state.focusIndex = next;
  all.forEach((el, k) => el.classList.toggle('focus', k === next));
  all[next].scrollIntoView({ block: 'nearest', behavior: 'smooth' });
}

/* ---------- launch ---------- */
async function launch(el) {
  const id = el.dataset.id;
  if (state.pending.has(id)) return;
  const app = state.apps.find((a) => a.id === id);
  if (!app) return;
  state.pending.add(id);
  const accent = catOf(app.category).accent;
  const verb = app.kind === 'dir' ? '正在打开' : '正在启动';
  const toast = pushToast(`${verb} <b>${escapeHtml(app.name)}</b>`, 'loading', accent);

  try {
    const res = await fetch('/api/launch', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ id }),
    });
    const data = await res.json();
    if (data.ok) {
      toast.classList.remove('loading');
      toast.classList.add('ok');
      toast.innerHTML = `<span class="spin"></span><span>${app.kind === 'dir' ? '已打开' : '已启动'} <b>${escapeHtml(app.name)}</b></span>`;
      remember(id);
      setStatus(`${app.kind === 'dir' ? '已打开' : '已启动'} ${app.name}`);
    } else {
      throw new Error(data.error || '启动失败');
    }
  } catch (e) {
    toast.classList.add('err');
    toast.innerHTML = `<span class="spin"></span><span>打开失败 <b>${escapeHtml(app.name)}</b><span class="sub">${escapeHtml(
      e.message
    )}</span></span>`;
    setStatus(`打开失败：${e.message}`);
  } finally {
    state.pending.delete(id);
    setTimeout(() => dismissToast(toast), 2600);
  }
}

function remember(id) {
  state.recents = [id, ...state.recents.filter((x) => x !== id)].slice(0, MAX_RECENTS);
  localStorage.setItem(RECENTS_KEY, JSON.stringify(state.recents));
  if (state.cat === 'all' && !state.query) {
    // 只更新“最近使用”一节，避免整页重绘打断动画
    const all = $$('.section');
    if (all.length) {
      const first = all[0];
      const isRecent = first.querySelector('.section-head h2')?.textContent === '最近使用';
      if (isRecent) first.remove();
    }
    render();
  }
}

function pushToast(html, kind, accent) {
  const box = $('#toasts');
  const el = document.createElement('div');
  el.className = `toast ${kind}`;
  el.style.setProperty('--toast-accent', accent || '#6ea8ff');
  el.innerHTML = `<span class="spin"></span><span>${html}</span>`;
  box.appendChild(el);
  while (box.children.length > 3) box.removeChild(box.firstChild);
  return el;
}

function dismissToast(el) {
  if (!el || !el.parentNode) return;
  el.classList.add('out');
  setTimeout(() => el.remove(), 300);
}

/* ---------- events ---------- */
function bindEvents() {
  renderDesktopIconsButton();
  $('#desktop-icons').addEventListener('click', () => {
    toggleDesktopIcons();
  });

  $('#q').addEventListener('input', (e) => {
    state.query = e.target.value;
    $('#clear').parentElement.classList.toggle('has-value', !!state.query);
    render();
  });

  $('#clear').addEventListener('click', () => {
    $('#q').value = '';
    state.query = '';
    $('#clear').parentElement.classList.remove('has-value');
    $('#q').focus();
    render();
  });

  $('#nav').addEventListener('click', (e) => {
    const btn = e.target.closest('.nav-item');
    if (!btn) return;
    state.cat = btn.dataset.cat;
    state.query = '';
    $('#q').value = '';
    $('#clear').parentElement.classList.remove('has-value');
    renderNav();
    render();
    $('#scroller').scrollTo({ top: 0, behavior: 'smooth' });
  });

  document.addEventListener('keydown', (e) => {
    const typing = document.activeElement === $('#q');

    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
      e.preventDefault();
      $('#q').focus();
      $('#q').select();
      return;
    }
    if (e.key === 'Escape') {
      if (typing && $('#q').value) {
        $('#q').value = '';
        state.query = '';
        $('#clear').parentElement.classList.remove('has-value');
        render();
      } else {
        resetFocus();
        $('#q').blur();
      }
      return;
    }
    if (e.key === '/' && !typing) {
      e.preventDefault();
      $('#q').focus();
      return;
    }
    if (typing) {
      if (e.key === 'Enter') {
        const first = cards()[0];
        if (first) launch(first);
      }
      return;
    }
    if (e.key === 'ArrowRight') { e.preventDefault(); moveFocus(1); }
    else if (e.key === 'ArrowLeft') { e.preventDefault(); moveFocus(-1); }
    else if (e.key === 'ArrowDown') { e.preventDefault(); moveFocus(columns()); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); moveFocus(-columns()); }
    else if (e.key === 'Enter') {
      const all = cards();
      if (state.focusIndex >= 0 && all[state.focusIndex]) launch(all[state.focusIndex]);
    }
  });

  $('#refresh').addEventListener('click', async () => {
    const btn = $('#refresh');
    if (btn.disabled) return;
    btn.disabled = true;
    btn.textContent = '扫描中…';
    const t = pushToast('正在扫描桌面快捷方式…', 'loading', '#8fb4ff');
    try {
      const res = await fetch('/api/refresh', { method: 'POST' });
      const d = await res.json();
      if (!d.ok) throw new Error(d.error || '扫描失败');
      t.classList.add('ok');
      t.innerHTML = `<span class="spin"></span><span>已更新 <b>${d.count}</b> 个应用</span>`;
      setTimeout(() => location.reload(), 700);
    } catch (e) {
      t.classList.add('err');
      t.innerHTML = `<span class="spin"></span><span>扫描失败<span class="sub">${escapeHtml(e.message)}</span></span>`;
      setTimeout(() => dismissToast(t), 4500);
      btn.disabled = false;
      btn.textContent = '重新扫描';
    }
  });

  $('#scroller').addEventListener('scroll', () => {
    $('.topbar').classList.toggle('scrolled', $('#scroller').scrollTop > 8);
  });
}

/* ---------- boot ---------- */
/* 每次回到启动台时静默重读清单：软件删了/卸了，条目自己消失，不用再手动点「重新扫描」。
   /api/apps 会按 .lnk 的真实目标过滤，所以这里只负责刷新界面。 */
let lastReturnLoad = Date.now();
async function reloadOnReturn() {
  if (Date.now() - lastReturnLoad < 3000) return;
  lastReturnLoad = Date.now();
  try {
    await load();
  } catch {
    /* 服务没起时保持旧界面 */
  }
}

/* 动态壁纸：减少动态效果时只显示海报；窗口隐藏（最小化/被遮挡）时暂停解码，回来再继续。 */
const calmQuery = window.matchMedia ? window.matchMedia('(prefers-reduced-motion: reduce)') : null;
function syncBackdrop() {
  const video = $('#bg-video');
  if (!video) return;
  const calm = calmQuery && calmQuery.matches;
  if (calm || document.visibilityState === 'hidden' || document.documentElement.dataset.lpIdlePaused === '1') {
    video.pause();
    return;
  }
  const playing = video.play();
  if (playing && playing.catch) playing.catch(() => {});
}
if (calmQuery && calmQuery.addEventListener) calmQuery.addEventListener('change', syncBackdrop);

/* ---------- frameless native window controls ---------- */
function bindNativeWindow() {
  const bridge = window.chrome && window.chrome.webview;
  if (!bridge || typeof bridge.postMessage !== 'function') return;
  document.body.classList.add('native-shell');
  const send = (message) => bridge.postMessage(message);

  const drag = $('#native-drag');
  if (drag) {
    drag.addEventListener('pointerdown', (event) => {
      if (event.button === 0 && event.isPrimary) send('window-drag');
    });
    drag.addEventListener('dblclick', (event) => {
      if (event.button !== 0) return;
      document.body.classList.toggle('is-maximized');
      send('window-maximize');
    });
  }

  $$('.native-btn').forEach((button) => {
    button.addEventListener('click', () => {
      const action = button.dataset.windowAction;
      if (action === 'maximize') {
        const maximize = document.body.classList.toggle('is-maximized');
        button.setAttribute('aria-label', maximize ? '还原' : '最大化');
      }
      send(`window-${action}`);
    });
  });
}

window.addEventListener('focus', () => {
  reloadOnReturn();
  loadDesktopIconState();
});
document.addEventListener('visibilitychange', () => {
  if (document.visibilityState === 'visible') {
    reloadOnReturn();
    loadDesktopIconState();
  }
  syncBackdrop();
});

tick();
setInterval(tick, 1000 * 10);
bindEvents();
bindNativeWindow();
loadDesktopIconState();
syncBackdrop();
load().catch((e) => {
  $('#stat').textContent = '加载失败';
  setStatus(`无法读取应用清单：${e.message}`);
});
