'use strict';

// ------------------------------------------------------------------ result editor

/** Every item of the sheet: theory and lab. Lab items get part 'lab'; a name used in both gets "Lab: " in front. */
function sheetItems(t) {
  const theory = t.isLab ? [] : orderedItems(t).map(x => ({ ...x, part: 'theory', t }));
  const labT = t.isLab ? t : t.lab;
  const lab = labT ? orderedItems(labT).map(x => ({ ...x, part: 'lab', t: labT })) : [];
  const used = new Set(theory.map(x => x.item.name.trim().toLowerCase()));
  lab.forEach(x => { if (used.has(x.item.name.trim().toLowerCase())) x.item.name = 'Lab: ' + x.item.name; });
  return theory.concat(lab);
}

const FMT_COLORS = ['red', 'orange', 'yellow', 'green', 'blue'];
const FMT_CLASSES = FMT_COLORS.map(c => 'fmt-' + c);

/** The class of the first colour rule that matches v as a percentage of max (same test as the Excel file). */
function shade(rules, v, max) {
  if (!(max > 0) || v === '' || v === null || v === undefined || !Number.isFinite(+v)) return '';
  const p = +v * 100;
  const hit = rules.find(x => x.op === 'atleast' ? p >= x.from * max
    : x.op === 'between' ? p >= x.from * max && p <= x.to * max : p < x.from * max);
  return hit ? 'fmt-' + hit.color : '';
}

const ruleText = x => (x.op === 'atleast' ? `${num(x.from)}% or more` : x.op === 'between' ? `${num(x.from)}–${num(x.to)}%` : `below ${num(x.from)}%`) + ' ' + x.color;

function orderedItems(t) {
  const arr = [];
  t.clos.forEach(c => c.items.forEach(item => arr.push({ clo: c, item })));
  const g = ['Internal', 'Mid', 'Final'];
  return arr.sort((a, b) =>
    g.indexOf(group(a.item.kind)) - g.indexOf(group(b.item.kind)) ||
    a.clo.no - b.clo.no ||
    KINDS.indexOf(a.item.kind) - KINDS.indexOf(b.item.kind));
}

async function resultEditor(id) {
  const r = await api.get('/api/results/' + id);
  let seq = 0;
  const newCid = () => 'c' + (++seq) + '-' + Date.now().toString(36);
  r.students.forEach(s => { s.marks = s.marks || {}; s.cid = s.cid || newCid(); });
  const items = sheetItems(r.template);
  const hasTheory = !r.template.isLab;
  const hasLab = !!(r.template.isLab || r.template.lab);
  const low = (v, max) => shade(r.highlights, v, max);
  const rulesHint = () => r.highlights.length
    ? `Marks are shaded by your highlight rules (${r.highlights.map(ruleText).join(', ')});`
    : 'No highlight rules are set;';
  const isMarks = k => k === 'marks' || k === 'labmarks';
  const TABS = [
    ...(hasTheory ? [['marks', hasLab ? 'Theory marks' : 'Marks entry']] : []),
    ...(hasLab ? [['labmarks', 'Lab marks']] : []),
    ...(hasTheory ? [['dept', 'Department sheet'], ['obe', 'OBE sheet']] : []),
    ...(hasLab ? [['labdept', 'Lab result'], ['labobe', 'Lab OBE']] : [])
  ];
  let tab = TABS[0][0];
  const partItems = () => items.filter(x => x.part === (tab === 'labmarks' ? 'lab' : 'theory'));
  let calc = null;
  let timer = null;
  let saving = null;
  let saveAgain = false;
  let dirty = false;
  let edits = 0;                      // counts manual and assistant edits, so Undo can warn about hand edits made after a change
  const hold = { pending: false };   // true while the assistant's changes wait for Accept / Undo
  const hl = new Set();              // "cid|itemId", "cid|roll", "cid|name" of cells the assistant just changed

  // ---- save status + autosave
  const setStatus = (text, cls = '') => {
    const el = document.getElementById('status');
    if (el) { el.textContent = text; el.className = 'status ' + cls; }
  };

  async function save() {
    clearTimeout(timer);
    if (hold.pending) throw new Error('Accept or undo the assistant\'s changes first, then save.');
    if (app.querySelector('input.bad')) throw new Error('Fix the red marks first: a mark is above its maximum or is not a number.');
    if (saving) { saveAgain = true; return saving; }
    setStatus('Saving…');
    saving = (async () => {
      try {
        do {
          saveAgain = false;
          const res = await api.send('PUT', '/api/results/' + id, { title: r.title, students: r.students });
          // New rows get their database id, so the next save updates them instead of adding them again.
          res.students.forEach(x => { const st = r.students.find(q => q.cid === x.cid); if (st) st.id = x.id; });
        } while (saveAgain);
        dirty = false;
        setStatus('All changes saved', 'saved');
      } catch (err) { setStatus('Could not save', 'error'); throw err; }
      finally { saving = null; }
    })();
    return saving;
  }

  function markDirty() {
    dirty = true;
    edits++;
    clearTimeout(timer);
    if (hold.pending) { setStatus('Waiting for you to accept or undo the assistant\'s changes', 'dirty'); return; }
    setStatus('Unsaved changes', 'dirty');
    timer = setTimeout(() => {
      if (!app.querySelector('input.bad')) save().catch(e => ui.error(e, 'Autosave failed'));
    }, 1500);
  }

  /** Before downloading: the assistant's pending changes must be accepted or undone. */
  async function settle() {
    if (!hold.pending) return true;
    const c = await ui.choice('The assistant changed the sheet and you have not decided on it yet.',
      [{ value: 'undo', label: 'Undo the changes' }, { value: 'accept', label: 'Accept and continue', kind: 'primary' }],
      { title: 'Review the assistant\'s changes first' });
    if (c === 'accept' && ctx.acceptPending) { await ctx.acceptPending(); return true; }
    if (c === 'undo' && ctx.undoPending) { await ctx.undoPending(); return true; }
    return false;
  }

  const scaleOf = k => {
    const own = items.filter(x => x.item.kind === k);
    const raw = own.reduce((a, x) => a + (+x.item.max || 0), 0);
    const target = own.length ? (own[0].t.sectionMarks || {})[k] : null;
    return raw > 0 && target != null ? target / raw : 1;
  };
  const anyScaled = () => partItems().some(x => Math.abs(scaleOf(x.item.kind) - 1) > 1e-9);

  // ---- hover summary card
  const maths = sheetMaths(r.template);
  let calcIds = [];                   // student of each row in the result tables, as fetched
  let peekOn = false;
  try { peekOn = localStorage.getItem('rs.peek') === '1'; } catch { /* storage blocked: stays off */ }
  const card = document.createElement('div');
  card.className = 'peek';
  card.hidden = true;
  document.body.appendChild(card);
  const hidePeek = () => { card.hidden = true; card.dataset.cid = ''; };

  function peekHtml(s) {
    const t = r.template;
    const ev = maths.evaluate(s.marks);
    const grade = maths.gradeFor(ev.rounded);
    const passed = grade !== 'F';
    const row = (label, v, max) => `<div class="peek-row ${low(v, max)}"><span>${label}</span><b>${num(v)}<small> / ${num(max)}</small></b></div>`;
    const part = (title, p, tpl, labels) => !p ? '' : `<h4>${title}</h4>
      ${row(labels[0], p.sections.Internal, tpl.evalWeight)}${row(labels[1], p.sections.Mid, tpl.midWeight)}${row(labels[2], p.sections.Final, tpl.finalWeight)}
      <div class="peek-sum">${row(title + ' total', p.total, 100)}</div>`;
    const chips = list => `<div class="peek-chips">${list.map(([label, v]) => {
      const ok = v >= t.cloThreshold;
      return `<span class="yn ${ok ? 'y' : 'n'}">${esc(label)} · ${num(v)}% ${ok ? '✓' : '✗'}</span>`;
    }).join('')}</div>`;
    const clos = ev.clos.filter(c => !c.empty).map(c => [c.label, c.weighted]);
    const plos = Object.entries(ev.plos);
    return `<div class="peek-head"><div><b>${esc(s.name || 'Unnamed student')}</b><small>${esc(s.roll)}</small></div>
        <span class="grade ${passed ? '' : 'fail'}">${passed ? 'Passed' : 'Failed'}</span></div>
      <div class="peek-total ${low(ev.rounded, 100)}"><span>${ev.theory && ev.lab ? 'Course total' : 'Total'}</span><b>${ev.rounded}<small> / 100 · Grade ${esc(grade)}</small></b></div>
      <div class="peek-parts">
        <div>${part('Theory', ev.theory, t, ['Internal', 'Mid term', 'End term'])}</div>
        <div>${part('Lab', ev.lab, t.isLab ? t : t.lab, ['Lab tasks', 'Open ended lab', 'Final lab exam'])}</div>
      </div>
      ${clos.length ? `<h4>CLOs</h4>${chips(clos)}` : ''}
      ${plos.length ? `<h4>PLOs</h4>${chips(plos)}` : ''}`;
  }

  function placePeek(x, y) {
    const w = card.offsetWidth, h = card.offsetHeight, gap = 16;
    const left = x + gap + w > window.innerWidth ? x - gap - w : x + gap;
    const top = Math.min(y + gap, window.innerHeight - h - 8);
    card.style.left = Math.max(8, left) + 'px';
    card.style.top = Math.max(8, top) + 'px';
  }

  app.onmousemove = ev => {
    const row = peekOn && ev.target.closest('tr[data-cid]');
    const s = row && r.students.find(q => q.cid === row.dataset.cid);
    // not while a cell is being typed in, so the card never covers the teacher's work
    if (!s || document.activeElement?.matches?.('table input')) return hidePeek();
    if (card.hidden || card.dataset.cid !== s.cid) {
      card.innerHTML = peekHtml(s);
      card.dataset.cid = s.cid;
      card.hidden = false;
    }
    placePeek(ev.clientX, ev.clientY);
  };
  app.onmouseleave = hidePeek;
  window.addEventListener('scroll', hidePeek, true);

  // ---- views
  function shell() {
    app.innerHTML = `
      <div class="page-head"><div><a class="crumb" href="/sheets">Result sheets</a><h1>${esc(r.title)}</h1>
        <div class="meta">${[r.template.subject, r.template.className, r.template.semester].filter(Boolean).map(x => `<span>${esc(x)}</span>`).join('')}</div></div>
        <div class="actions"><span id="status" class="status saved" aria-live="polite">All changes saved</span>
        <button class="btn ${peekOn ? 'on' : ''}" data-act="peek" aria-pressed="${peekOn}" title="Show a student's summary when you point at their row">Hover summary: ${peekOn ? 'On' : 'Off'}</button>
        <button class="btn" data-act="highlights">Highlighting</button>
        <button class="btn" data-act="save">Save</button>
        <button class="btn primary" data-act="download">Download Excel</button></div></div>
      <div class="tabs" role="tablist">
        ${TABS.map(([k, l]) =>
          `<button class="tab ${tab === k ? 'on' : ''}" role="tab" aria-selected="${tab === k}" data-act="tab" data-tab="${k}">${l}</button>`).join('')}
      </div>
      <div id="body"></div>`;
    if (hold.pending) setStatus('Waiting for you to accept or undo the assistant\'s changes', 'dirty');
    else if (dirty) setStatus('Unsaved changes', 'dirty');
    body();
  }

  /** Works out the result sheets from what is on screen, including changes that are not accepted or saved yet. */
  let calcRun = 0;
  async function loadCalc() {
    const run = ++calcRun;
    const ids = r.students.map(s => s.cid);
    const result = await api.send('POST', `/api/results/${id}/preview`, r.students);
    if (run !== calcRun) return;   // a newer request is on its way
    calc = result; calcIds = ids;
    body();
  }

  function body() {
    const el = document.getElementById('body');
    hidePeek();
    if (isMarks(tab)) el.innerHTML = marksGrid();
    else if (!calc) el.innerHTML = '<p class="muted">Calculating…</p>';
    else {
      const labCalc = hasTheory ? calc.lab : calc;
      el.innerHTML = tab === 'dept' ? deptTable() : tab === 'obe' ? obeTable(calc) : tab === 'labdept' ? labTable(labCalc) : obeTable(labCalc);
    }
  }

  const stat = (label, value) => `<div class="stat"><span>${label}</span><b>${value}</b></div>`;

  function marksGrid() {
    const items = partItems();
    if (!items.length) return '<p class="empty">This template has no assessments. Edit the template to add some.</p>';
    const spans = [];
    items.forEach(x => {
      const g = group(x.item.kind);
      const last = spans[spans.length - 1];
      if (last && last.g === g) last.n++; else spans.push({ g, n: 1 });
    });
    const gName = tab === 'labmarks' ? { Internal: 'Lab tasks', Mid: 'Open ended / project', Final: 'Final lab' }
      : { Internal: 'Quizzes, assignments, project', Mid: 'Mid term', Final: 'End term' };
    const tone = x => 'tone' + ((x.clo.no - 1) % 4);
    return `<div class="hint-bar"><p class="hint">Leave a cell empty to skip it (absent or not taken). ${rulesHint()} marks above the maximum are outlined in red. Changes save automatically. Yellow cells were just changed by the assistant.</p>
        <button class="btn" data-act="add-student">Add student</button></div>
      <div class="scroll"><table class="grid marks">
        <thead>
        <tr><th class="c1" rowspan="3">S #</th><th class="c2" rowspan="3">Roll #</th><th class="c3" rowspan="3">Name</th>
          ${spans.map(s => `<th class="grp" colspan="${s.n}">${gName[s.g]}</th>`).join('')}<th class="end" rowspan="3"></th></tr>
        <tr>${items.map(x => `<th class="clo-h ${tone(x)}">CLO ${x.clo.no}</th>`).join('')}</tr>
        <tr>${items.map(x => `<th class="item-h">${esc(x.item.name)}</th>`).join('')}</tr>
        <tr class="maxrow"><td class="c1 span3" colspan="3">Max marks</td>
          ${items.map(x => `<td>${num(x.item.max)}</td>`).join('')}<td class="end"></td></tr>
        ${anyScaled() ? `<tr class="maxrow counts"><td class="c1 span3" colspan="3" title="Items are weighted to their section's marks">Counts for (marks of the total)</td>
          ${items.map(x => `<td>${num(Math.round(x.item.max * scaleOf(x.item.kind) * 1000) / 1000)}</td>`).join('')}<td class="end"></td></tr>` : ''}
        </thead>
        <tbody>
        ${r.students.map((s, si) => `<tr data-cid="${esc(s.cid)}">
          <td class="c1">${si + 1}</td>
          <td class="c2"><input class="roll ${hl.has(s.cid + '|roll') ? 'hl' : ''}" data-si="${si}" data-f="roll" value="${esc(s.roll)}" aria-label="Roll number"></td>
          <td class="c3"><input class="txt ${hl.has(s.cid + '|name') ? 'hl' : ''}" data-si="${si}" data-f="name" value="${esc(s.name)}" aria-label="Student name"></td>
          ${items.map((x, xi) => {
            const v = s.marks[x.item.id];
            return `<td><input class="${hl.has(s.cid + '|' + x.item.id) ? 'hl' : low(v, x.item.max)}" data-si="${si}" data-xi="${xi}" data-id="${x.item.id}" data-max="${x.item.max}" inputmode="decimal" value="${v ?? ''}" aria-label="${esc(x.item.name)}" title="${esc(x.item.name)} (max ${num(x.item.max)})"></td>`;
          }).join('')}
          <td class="end"><button class="btn sm danger" data-act="del-student" data-si="${si}" title="Remove student" aria-label="Remove student">✕</button></td></tr>`).join('')}
        </tbody>
      </table></div>
      ${r.students.length ? '' : '<p class="empty">No students yet. Use “Add student” to start entering marks.</p>'}`;
  }

  function deptTable() {
    const c = calc;
    const n = c.students.length;
    const totals = c.students.map(s => s.totalRounded);
    const stats = n ? `<div class="stats">
      ${stat('Students', n)}
      ${stat('Class average', (totals.reduce((a, b) => a + b, 0) / n).toFixed(1))}
      ${stat('Highest', num(Math.max(...totals)))}
      ${stat('Lowest', num(Math.min(...totals)))}
      ${stat('Passed', `${c.students.filter(s => s.grade !== 'F').length} of ${n}`)}</div>` : '';
    const head = (label, w) => `<th>${label} <span class="sub">(${num(w)})</span></th>`;
    const cell = (v, max) => `<td class="${low(v, max)}">${num(v)}</td>`;
    const withLab = !!c.lab;
    const keep = 100 - c.labShare;
    return `${stats}<div class="scroll"><table class="grid">
      <thead><tr><th class="c1">S #</th><th class="c2">Roll #</th><th class="c3">Name</th>
        ${head('Total evaluation', c.evalWeight)}${head('Mid term', c.midWeight)}${head('End term', c.finalWeight)}
        <th>Total marks</th>${withLab ? head('Lab work', c.labShare) : ''}<th>Total (rounded)</th><th>Grade</th></tr></thead>
      <tbody>${c.students.map((s, i) => `<tr data-cid="${calcIds[i]}"><td class="c1">${i + 1}</td><td class="c2">${esc(s.roll)}</td><td class="c3">${esc(s.name)}</td>
        ${cell(s.internal, c.evalWeight)}${cell(s.mid, c.midWeight)}${cell(s.end, c.finalWeight)}
        ${withLab ? cell(s.theoryPart, keep) + cell(s.labPart, c.labShare) : cell(s.total, 100)}${cell(s.totalRounded, 100)}
        <td class="${s.grade === 'F' ? 'low' : ''}"><span class="grade ${s.grade === 'F' ? 'fail' : ''}">${esc(s.grade)}</span></td></tr>`).join('')}</tbody>
    </table></div>
    ${n ? '' : '<p class="empty">Add students on the marks tab to see the department sheet.</p>'}`;
  }

  function labTable(c) {
    const n = c.students.length;
    const head = (label, w) => `<th>${label} <span class="sub">(${num(w)})</span></th>`;
    const cell = (v, max) => `<td class="${low(v, max)}">${num(v)}</td>`;
    const labT = r.template.isLab ? r.template : r.template.lab;
    return `<div class="scroll"><table class="grid">
      <thead><tr><th class="c1">S #</th><th class="c2">Roll #</th><th class="c3">Name</th>
        ${head('Total evaluation', c.evalWeight)}${head('OEL', c.midWeight)}${head('Final exam', c.finalWeight)}<th>Total marks</th><th>Grade</th></tr></thead>
      <tbody>${c.students.map((s, i) => {
        const rounded = Math.floor(s.total + 0.5);
        // the lab sheet is graded with the course's grade scale
        const bands = (r.template.grades?.length ? r.template.grades : labT.grades) || [];
        const grade = bands.reduce((g, b) => (rounded >= b.minTotal ? b.grade : g), 'F');
        return `<tr data-cid="${calcIds[i]}"><td class="c1">${i + 1}</td><td class="c2">${esc(s.roll)}</td><td class="c3">${esc(s.name)}</td>
        ${cell(s.internal, c.evalWeight)}${cell(s.mid, c.midWeight)}${cell(s.end, c.finalWeight)}${cell(s.total, 100)}
        <td class="${grade === 'F' ? 'low' : ''}"><span class="grade ${grade === 'F' ? 'fail' : ''}">${esc(grade)}</span></td></tr>`;
      }).join('')}</tbody>
    </table></div>
    ${n ? '' : '<p class="empty">Add students on the marks tab to see the lab result.</p>'}`;
  }

  function obeTable(c) {
    const n = c.students.length;
    const withKinds = c.clos.filter(x => x.kinds.length);
    const stats = n ? `<div class="stats">${c.clos.map((ci, idx) =>
      stat(`CLO ${ci.no} achieved`, `${c.students.filter(s => s.clos[idx].achieved === 'Y').length} of ${n}`)).join('')}</div>` : '';
    const head1 = withKinds.map(x =>
      `<th class="grp" colspan="${x.kinds.length + 2}">CLO ${x.no}${x.plo ? ' – ' + esc(x.plo) : ''}</th>`).join('') +
      (c.plos.length ? `<th class="grp" colspan="${c.plos.length}">PLO attainment</th>` : '');
    const head2 = withKinds.map(x =>
      x.kinds.map(k => `<th>${kindName(k.kind)} <span class="sub">${num(k.weight)}%</span></th>`).join('') +
      '<th>Weighted total</th><th>CLO achieved</th>').join('') +
      c.plos.map(p => `<th>${esc(p)}</th>`).join('');
    const rows = c.students.map((s, i) => {
      let cells = '';
      c.clos.forEach((ci, idx) => {
        if (!ci.kinds.length) return;
        const sc = s.clos[idx];
        cells += ci.kinds.map(k => { const p = Math.round((sc.kindPct[k.kind] || 0) * 10) / 10; return `<td class="${k.weight > 0 ? low(p, 100) : ''}">${p}</td>`; }).join('');
        const failed = sc.achieved !== 'Y' ? 'low' : '';
        cells += `<td class="${failed}"><b>${num(sc.weighted)}</b></td><td class="${failed}"><span class="yn ${sc.achieved === 'Y' ? 'y' : 'n'}">${sc.achieved}</span></td>`;
      });
      cells += c.plos.map(p => `<td class="${s.plos[p] < r.template.cloThreshold ? 'low' : ''}">${num(s.plos[p])}</td>`).join('');
      return `<tr data-cid="${calcIds[i]}"><td class="c1">${i + 1}</td><td class="c2">${esc(s.roll)}</td><td class="c3">${esc(s.name)}</td>${cells}</tr>`;
    }).join('');
    return `${stats}<p class="hint" style="margin-bottom:12px">Each type shows the % obtained, with skipped marks left out. Weighted total = sum of (% × weight) ÷ 100, rounded.</p>
      <div class="scroll"><table class="grid">
      <thead><tr><th class="c1" rowspan="2">S #</th><th class="c2" rowspan="2">Roll #</th><th class="c3" rowspan="2">Name</th>${head1}</tr>
      <tr>${head2}</tr></thead><tbody>${rows}</tbody></table></div>
      ${n ? '' : '<p class="empty">Add students on the marks tab to see the OBE sheet.</p>'}`;
  }

  shell();

  const ctx = window.SheetCtx = {
    id, r, items, hold, hl, newCid,
    get editCount() { return edits; },
    rerender() { if (isMarks(tab)) body(); else loadCalc().catch(err => ui.error(err)); },
    markDirty, save,
    snapshot() { return JSON.parse(JSON.stringify(r.students)); },
    restore(snap) { r.students.splice(0, r.students.length, ...snap); hl.clear(); ctx.rerender(); },
    acceptPending: null,
    undoPending: null
  };

  app.oninput = e => {
    hidePeek();
    const el = e.target;
    if (el.dataset.si === undefined) return;
    const s = r.students[+el.dataset.si];
    if (el.dataset.f) { s[el.dataset.f] = el.value; el.classList.remove('hl'); markDirty(); return; }
    const v = el.value.trim();
    const max = +el.dataset.max;
    el.classList.remove('hl');
    if (v === '') { delete s.marks[el.dataset.id]; el.classList.remove('bad'); el.removeAttribute('aria-invalid'); el.title = ''; }
    else {
      const n = Number(v);
      if (Number.isNaN(n) || n < 0 || n > max) {
        el.classList.add('bad'); el.setAttribute('aria-invalid', 'true');
        el.title = Number.isNaN(n) ? 'Marks must be a number' : n < 0 ? 'Marks cannot be negative' : `Above the maximum of ${num(max)}`;
        delete s.marks[el.dataset.id];
      } else { el.classList.remove('bad'); el.removeAttribute('aria-invalid'); s.marks[el.dataset.id] = n; }
    }
    el.classList.remove(...FMT_CLASSES);
    const cls = el.classList.contains('bad') ? '' : low(v, max);
    if (cls) el.classList.add(cls);
    markDirty();
  };

  // Enter moves down the same column
  app.onkeydown = e => {
    if (e.key !== 'Enter' || e.target.dataset.xi === undefined) return;
    e.preventDefault();
    const next = app.querySelector(`input[data-si="${+e.target.dataset.si + 1}"][data-xi="${e.target.dataset.xi}"]`);
    if (next) { next.focus(); next.select(); }
  };

  window.addEventListener('beforeunload', e => {
    if (dirty || saving || hold.pending) { e.preventDefault(); e.returnValue = ''; }
  });

  async function download() {
    const res = await api.get(`/api/results/${id}/download`);   // a Response for files, so errors become toasts
    const blob = await res.blob();
    const m = /filename\*?=(?:UTF-8'')?"?([^";]+)/i.exec(res.headers.get('content-disposition') || '');
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob);
    a.download = m ? decodeURIComponent(m[1]) : 'result.xlsx';
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(a.href), 4000);
  }

  /** Dialog where the teacher edits the colour rules; they are saved with the sheet. */
  function editHighlights() {
    const d = document.createElement('dialog');
    d.className = 'modal fmt-modal';
    let rules = r.highlights.map(x => ({ ...x }));
    const opts = (list, on) => list.map(([v, l]) => `<option value="${v}" ${v === on ? 'selected' : ''}>${l}</option>`).join('');
    const pct = (i, f, v) => `<input type="number" min="0" max="100" step="any" data-i="${i}" data-k="${f}" value="${v ?? ''}" aria-label="Percentage"><span>%</span>`;
    const draw = () => {
      d.innerHTML = `<div class="modal-in"><h2>Highlighting rules</h2>
        <p>Each mark and total is compared with its maximum. The first matching rule wins. Used on this sheet and in its Excel file.</p>
        <div class="fmt-rules">${rules.map((x, i) => `<div class="fmt-rule">
          <select data-i="${i}" data-k="op" aria-label="Condition">${opts([['below', 'Below'], ['atleast', 'At least'], ['between', 'Between']], x.op)}</select>
          ${pct(i, 'from', x.from)}${x.op === 'between' ? '<span>and</span>' + pct(i, 'to', x.to) : ''}
          <select data-i="${i}" data-k="color" class="fmt-${x.color}" aria-label="Colour">${opts(FMT_COLORS.map(c => [c, c[0].toUpperCase() + c.slice(1)]), x.color)}</select>
          <button type="button" class="btn sm danger" data-del="${i}" aria-label="Remove rule">✕</button></div>`).join('') || '<p class="muted">No rules: nothing is highlighted.</p>'}</div>
        <button type="button" class="btn sm" data-fmt="add" ${rules.length >= 8 ? 'disabled' : ''}>Add rule</button>
        <div class="modal-actions"><button type="button" class="btn" data-fmt="cancel">Cancel</button>
        <button type="button" class="btn primary" data-fmt="ok">Apply</button></div></div>`;
    };
    d.addEventListener('input', e => {
      const { i, k } = e.target.dataset;
      if (k === undefined) return;
      rules[i][k] = k === 'from' || k === 'to' ? (e.target.value === '' ? null : +e.target.value) : e.target.value;
      if (k === 'op' && e.target.value === 'between') rules[i].to ??= Math.min(100, (rules[i].from ?? 0) + 10);
      if (k === 'op' || k === 'color') draw();
    });
    d.addEventListener('click', async e => {
      const b = e.target.closest('button');
      if (!b) return;
      if (b.dataset.del !== undefined) { rules.splice(+b.dataset.del, 1); draw(); return; }
      if (b.dataset.fmt === 'add') { rules.push({ op: 'below', from: 50, to: null, color: 'red' }); draw(); return; }
      if (b.dataset.fmt === 'cancel') { d.close(); return; }
      const inRange = v => v !== null && v >= 0 && v <= 100;
      if (!rules.every(x => inRange(x.from) && (x.op !== 'between' || (inRange(x.to) && x.to >= x.from)))) {
        ui.toast('error', 'Percentages must be from 0 to 100, and a "between" rule must go from low to high.');
        return;
      }
      try {
        await api.send('PUT', `/api/results/${id}/highlights`, rules);
        r.highlights = rules;
        d.close();
        body();
      } catch (err) { d.close(); ui.error(err); }
    });
    d.addEventListener('close', () => d.remove());
    draw();
    document.body.appendChild(d);
    d.showModal();
  }

  app.onclick = async e => {
    const b = e.target.closest('[data-act]');
    if (!b) return;
    try {
      switch (b.dataset.act) {
        case 'add-student': {
          r.students.push({ id: '', cid: newCid(), roll: '', name: '', marks: {} });
          body();
          markDirty();
          const first = app.querySelector(`input[data-si="${r.students.length - 1}"][data-f="roll"]`);
          if (first) first.focus();
          break;
        }
        case 'del-student': {
          const s = r.students[+b.dataset.si];
          const label = s.name || s.roll || 'this student';
          if (await ui.confirm(`${label} and all their marks will be removed from the sheet.`, { title: 'Remove student?', confirmText: 'Remove student', danger: true })) {
            r.students.splice(+b.dataset.si, 1); body(); markDirty();
          }
          break;
        }
        case 'peek':
          peekOn = !peekOn;
          try { localStorage.setItem('rs.peek', peekOn ? '1' : '0'); } catch { /* not remembered */ }
          b.textContent = 'Hover summary: ' + (peekOn ? 'On' : 'Off');
          b.classList.toggle('on', peekOn);
          b.setAttribute('aria-pressed', peekOn);
          hidePeek();
          break;
        case 'highlights':
          editHighlights();
          break;
        case 'save':
          if (!await settle()) break;
          await save();
          ui.toast('success', 'Saved.');
          break;
        case 'download':
          if (!await settle()) break;
          await save();
          await download();
          break;
        case 'tab': {
          if (b.dataset.tab === tab) break;
          // Pending assistant changes stay pending, so the teacher can check them on every sheet first.
          if (isMarks(tab) && !hold.pending) await save();
          tab = b.dataset.tab;
          calc = null; shell();
          if (!isMarks(tab)) {
            try { await loadCalc(); }
            catch (err) { tab = TABS[0][0]; shell(); throw err; }
          }
          break;
        }
      }
    } catch (err) { ui.error(err); }
  };

  document.dispatchEvent(new CustomEvent('sheet:ready'));
}

resultEditor(app.dataset.id).catch(showError);
