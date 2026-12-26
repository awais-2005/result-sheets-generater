'use strict';

// Shared helpers, loaded on every page: escaping, the api() wrapper, toasts and dialogs.

const app = document.getElementById('app');
const KINDS = ['Quiz', 'Assignment', 'Project', 'Presentation', 'Mid', 'Final', 'LabTask', 'OpenEnded', 'LabFinal'];
const KIND_LABEL = { Quiz: 'Quiz', Assignment: 'Assignment', Project: 'Project', Presentation: 'Presentation', Mid: 'Mid question', Final: 'Final question', LabTask: 'Lab task', OpenEnded: 'Open ended lab', LabFinal: 'Final lab' };

const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const num = v => (Number.isInteger(v) ? v : Math.round(v * 100) / 100);
const group = k => (k === 'Mid' || k === 'OpenEnded' ? 'Mid' : k === 'Final' || k === 'LabFinal' ? 'Final' : 'Internal');
const kindName = k => ({ Mid: 'Mid term', Final: 'Final term', LabTask: 'Lab tasks', OpenEnded: 'Open ended / project', LabFinal: 'Final lab' }[k] || k);

// ------------------------------------------------------------------ results maths

/** Mirror of Services/Calculator.cs for one course template T (with T.lab when a lab is linked). */
function sheetMaths(T) {
  const r9 = v => Math.round(v * 1e9) / 1e9;
  const r2 = v => Math.round(v * 100) / 100;
  const round0 = v => Math.floor(v + 0.5);
  const finite = v => v !== null && v !== undefined && v !== '' && Number.isFinite(+v);
  const LAB = T.isLab ? T : T.lab || null;
  const allItems = part => part.clos.flatMap(c => c.items);
  const entered = (marks, item) => marks[item.id] !== undefined && marks[item.id] !== null && marks[item.id] !== '';

  function scaleOf(part, kind) {
    const sm = part.sectionMarks || {};
    if (!(kind in sm)) return 1;
    const raw = allItems(part).filter(i => i.kind === kind).reduce((a, i) => a + i.max, 0);
    return raw > 0 ? sm[kind] / raw : 1;
  }
  /** Items counting towards a CLO with their share: a lab's open ended work is split between the CLOs. */
  function cloItems(part, c) {
    if (!part.isLab) return c.items.map(item => ({ item, share: 1 }));
    const own = c.items.filter(i => i.kind !== 'OpenEnded').map(item => ({ item, share: 1 }));
    let takers = part.clos.filter(x => x.items.some(i => i.kind !== 'OpenEnded'));
    if (!takers.length) takers = part.clos;
    if (takers.includes(c))
      allItems(part).filter(i => i.kind === 'OpenEnded').forEach(item => own.push({ item, share: 1 / takers.length }));
    return own;
  }
  function kindWeight(c, list, kind) {
    if (c.kindWeights && kind in c.kindWeights) return c.kindWeights[kind];
    const total = list.reduce((a, x) => a + x.item.max * x.share, 0);
    if (total <= 0) return 0;
    return r2(list.filter(x => x.item.kind === kind).reduce((a, x) => a + x.item.max * x.share, 0) / total * 100);
  }
  function passMark() {
    const band = [...(T.grades || [])].sort((a, b) => a.minTotal - b.minTotal)
      .find(b => String(b.grade || '').trim().toUpperCase() !== 'F' && b.minTotal > 0);
    return band ? band.minTotal : 50;
  }
  const gradeFor = total => [...(T.grades || [])].sort((a, b) => a.minTotal - b.minTotal)
    .reduce((g, b) => (total >= b.minTotal ? b.grade : g), 'F');

  /** Total, section totals, CLO and PLO results of one part (theory or lab). */
  function evaluatePart(part, marks, prefix) {
    const get = i => entered(marks, i) ? +marks[i.id] : 0;
    const sum = list => r9(list.reduce((a, i) => a + get(i) * scaleOf(part, i.kind), 0));
    const total = sum(allItems(part));
    const sections = {};
    for (const g of ['Internal', 'Mid', 'Final']) sections[g] = sum(allItems(part).filter(i => group(i.kind) === g));
    const clos = part.clos.map(c => {
      let weighted = 0;
      const list = cloItems(part, c);
      for (const k of [...new Set(list.map(x => x.item.kind))]) {
        const taken = list.filter(x => x.item.kind === k && entered(marks, x.item));
        const den = taken.reduce((a, x) => a + x.item.max * x.share, 0);
        const numr = taken.reduce((a, x) => a + get(x.item) * x.share, 0);
        weighted += (den > 0 ? numr / den * 100 : 0) / 100 * kindWeight(c, list, k);
      }
      return { no: c.no, label: prefix + 'CLO ' + c.no, plo: String(c.plo || '').trim(), empty: list.length === 0, weighted: round0(weighted) };
    });
    const plos = {};
    for (const p of [...new Set(clos.map(c => c.plo).filter(Boolean))]) {
      const v = clos.filter(c => c.plo === p).map(c => c.weighted);
      plos[prefix + p] = round0(v.reduce((a, b) => a + b, 0) / v.length);
    }
    return { total, sections, clos, plos };
  }

  /** Total, CLO and PLO results for one student's marks; with a lab, the total is the course total. */
  function evaluate(marks) {
    const main = evaluatePart(T, marks, '');
    let total = main.total;
    let clos = main.clos;
    const plos = { ...main.plos };
    let lab = null;
    if (!T.isLab && LAB) {
      lab = evaluatePart(LAB, marks, 'Lab ');
      total = r9(main.total * (100 - T.labShare) / 100 + lab.total * T.labShare / 100);
      clos = clos.concat(lab.clos);
      Object.assign(plos, lab.plos);
    }
    return { total, rounded: round0(total), clos, plos, theory: T.isLab ? null : main, lab: T.isLab ? main : lab };
  }

  return { r9, r2, round0, finite, entered, passMark, gradeFor, evaluate };
}

// ------------------------------------------------------------------ errors from the server

class ApiError extends Error {
  constructor(message, status, details) {
    super(message);
    this.name = 'ApiError';
    this.status = status || 0;
    this.details = details || [];
  }
}

async function readError(r) {
  let message = '', details = [];
  const text = await r.text();
  try {
    const j = JSON.parse(text);
    message = j.message || j.detail || j.title || '';
    details = j.details || (j.errors ? Object.values(j.errors).flat() : []);
  } catch { message = text && text.length < 300 ? text : ''; }
  if (!message) {
    message = ({
      400: 'The server could not understand that request. Reload the page and try again.',
      401: 'Your session has ended. Sign in again to continue.',
      403: 'You do not have access to that.',
      404: 'That item no longer exists. It may have been deleted.',
      413: 'That upload is too large.',
      429: 'Too many requests. Wait a moment and try again.',
      503: 'The service is unavailable right now. Try again in a moment.'
    })[r.status] || `The server returned an error (${r.status}). Try again.`;
  }
  return new ApiError(message, r.status, details);
}

async function request(method, url, body, isForm) {
  let r;
  try {
    r = await fetch(url, {
      method,
      headers: body && !isForm ? { 'Content-Type': 'application/json' } : undefined,
      body: body ? (isForm ? body : JSON.stringify(body)) : undefined
    });
  } catch {
    throw new ApiError('Could not reach the server. Check your connection and that the app is still running, then try again.', 0);
  }
  if (r.status === 401) {
    const err = await readError(r);
    ui.toast('error', err.message);
    setTimeout(() => { location.href = '/account/login?returnUrl=' + encodeURIComponent(location.pathname); }, 1600);
    throw err;
  }
  if (!r.ok) throw await readError(r);
  if (r.status === 204) return null;
  const ct = r.headers.get('content-type') || '';
  return ct.includes('json') ? r.json() : r;
}

const api = {
  get: u => request('GET', u),
  send: (method, u, body) => request(method, u, body),
  form: (u, formData) => request('POST', u, formData, true),
  del: u => request('DELETE', u)
};

// ------------------------------------------------------------------ toasts

const ICONS = {
  success: '<svg width="20" height="20" viewBox="0 0 20 20" fill="none" aria-hidden="true"><circle cx="10" cy="10" r="9" stroke="currentColor" stroke-width="1.8"/><path d="m6 10.3 2.7 2.7L14 7.5" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/></svg>',
  error: '<svg width="20" height="20" viewBox="0 0 20 20" fill="none" aria-hidden="true"><circle cx="10" cy="10" r="9" stroke="currentColor" stroke-width="1.8"/><path d="M10 5.5v5.5M10 14v.5" stroke="currentColor" stroke-width="1.9" stroke-linecap="round"/></svg>',
  warning: '<svg width="20" height="20" viewBox="0 0 20 20" fill="none" aria-hidden="true"><path d="M10 2.5 18.5 17h-17L10 2.5Z" stroke="currentColor" stroke-width="1.8" stroke-linejoin="round"/><path d="M10 8v4M10 14.2v.3" stroke="currentColor" stroke-width="1.9" stroke-linecap="round"/></svg>',
  info: '<svg width="20" height="20" viewBox="0 0 20 20" fill="none" aria-hidden="true"><circle cx="10" cy="10" r="9" stroke="currentColor" stroke-width="1.8"/><path d="M10 9v5M10 6v.5" stroke="currentColor" stroke-width="1.9" stroke-linecap="round"/></svg>'
};

const ui = {
  /** type: success | error | warning | info. options: { title, details: string[], sticky } */
  toast(type, message, options = {}) {
    const host = document.getElementById('toasts');
    if (!host) return;
    const el = document.createElement('div');
    el.className = 'toast ' + type;
    el.setAttribute('role', type === 'error' ? 'alert' : 'status');
    const details = (options.details || []).filter(Boolean);
    el.innerHTML = `${ICONS[type] || ICONS.info}
      <div>${options.title ? `<div class="t-title">${esc(options.title)}</div>` : ''}<div class="t-msg">${esc(message)}</div>
        ${details.length ? `<ul>${details.slice(0, 6).map(d => `<li>${esc(d)}</li>`).join('')}</ul>` : ''}</div>
      <button class="t-x" type="button" aria-label="Dismiss">×</button>`;
    const close = () => el.remove();
    el.querySelector('.t-x').onclick = close;
    host.appendChild(el);
    while (host.children.length > 4) host.firstElementChild.remove();
    if (!options.sticky) setTimeout(close, type === 'error' ? 10000 : 5000);
  },

  /** Shows any thrown error as a toast, with the server's details when there are some. */
  error(err, title) {
    if (err && err.name === 'AbortError') return;
    const e = err instanceof Error ? err : new Error(String(err));
    console.error(e);
    ui.toast('error', e.message || 'Something went wrong. Try again.', { title, details: e.details });
  },

  _dialog(html) {
    return new Promise(resolve => {
      const d = document.createElement('dialog');
      d.className = 'modal';
      d.innerHTML = `<form method="dialog" class="modal-in">${html}</form>`;
      document.body.appendChild(d);
      let result = null;
      d.addEventListener('close', () => { d.remove(); resolve(result); });
      d.querySelectorAll('button[data-v]').forEach(b => b.addEventListener('click', () => {
        result = b.dataset.v;
        if (b.dataset.v === 'ok') { const i = d.querySelector('input'); if (i) result = i.value; else result = true; }
        else result = b.dataset.v === 'cancel' ? null : b.dataset.v;
      }));
      d.addEventListener('keydown', e => {
        if (e.key === 'Enter' && e.target.tagName === 'INPUT') { e.preventDefault(); const ok = d.querySelector('button[data-v="ok"]'); if (ok) ok.click(); }
      });
      d.showModal();
      const focus = d.querySelector('input') || d.querySelector('button.primary, button.bad');
      if (focus) { focus.focus(); if (focus.select) focus.select(); }
    });
  },

  /** Resolves true when confirmed, false when cancelled. */
  async confirm(message, { title = 'Are you sure?', confirmText = 'Confirm', danger = false } = {}) {
    const r = await ui._dialog(`<h2>${esc(title)}</h2><p>${esc(message)}</p>
      <div class="modal-actions"><button class="btn" value="cancel" data-v="cancel">Cancel</button>
      <button class="btn ${danger ? 'bad' : 'primary'}" value="ok" data-v="ok">${esc(confirmText)}</button></div>`);
    return r === true;
  },

  /** Resolves the typed text, or null when cancelled. */
  prompt(message, value = '', { title = 'Name it', confirmText = 'Continue' } = {}) {
    return ui._dialog(`<h2>${esc(title)}</h2><p>${esc(message)}</p>
      <input type="text" value="${esc(value)}" maxlength="200" aria-label="${esc(title)}">
      <div class="modal-actions"><button class="btn" value="cancel" data-v="cancel">Cancel</button>
      <button class="btn primary" value="ok" data-v="ok">${esc(confirmText)}</button></div>`);
  },

  /** A dialog with several buttons: choices = [{ value, label, kind }]. Resolves the chosen value, or null. */
  choice(message, choices, { title = 'Choose' } = {}) {
    return ui._dialog(`<h2>${esc(title)}</h2><p>${esc(message)}</p>
      <div class="modal-actions"><button class="btn" value="cancel" data-v="cancel">Cancel</button>
      ${choices.map(c => `<button class="btn ${c.kind || ''}" value="${esc(c.value)}" data-v="${esc(c.value)}">${esc(c.label)}</button>`).join('')}</div>`);
  }
};

function showError(e) { ui.error(e); }

// Anything nobody handled still reaches the teacher instead of failing silently.
window.addEventListener('unhandledrejection', ev => {
  ev.preventDefault();
  ui.error(ev.reason, 'Something went wrong');
});
window.addEventListener('error', ev => {
  if (ev.message && ev.message.includes('ResizeObserver')) return;
  console.error(ev.error || ev.message);
});

document.addEventListener('DOMContentLoaded', () => {
  const flash = document.getElementById('flash');
  if (flash) ui.toast(flash.dataset.type || 'info', flash.dataset.message || '');
});
