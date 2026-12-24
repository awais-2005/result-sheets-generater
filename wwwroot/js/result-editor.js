'use strict';

// ------------------------------------------------------------------ result editor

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
  const items = orderedItems(r.template);
  let tab = 'marks';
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

  /** Before leaving the marks tab or downloading: the assistant's pending changes must be accepted or undone. */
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
    const raw = items.filter(x => x.item.kind === k).reduce((a, x) => a + (+x.item.max || 0), 0);
    const target = (r.template.sectionMarks || {})[k];
    return raw > 0 && target != null ? target / raw : 1;
  };
  const anyScaled = () => items.some(x => Math.abs(scaleOf(x.item.kind) - 1) > 1e-9);

  // ---- views
  function shell() {
    app.innerHTML = `
      <div class="page-head"><div><a class="crumb" href="/sheets">Result sheets</a><h1>${esc(r.title)}</h1>
        <div class="meta">${[r.template.subject, r.template.className, r.template.semester].filter(Boolean).map(x => `<span>${esc(x)}</span>`).join('')}</div></div>
        <div class="actions"><span id="status" class="status saved" aria-live="polite">All changes saved</span>
        <button class="btn" data-act="save">Save</button>
        <button class="btn primary" data-act="download">Download Excel</button></div></div>
      <div class="tabs" role="tablist">
        ${[['marks', 'Marks entry'], ['dept', 'Department sheet'], ['obe', 'OBE sheet']].map(([k, l]) =>
          `<button class="tab ${tab === k ? 'on' : ''}" role="tab" aria-selected="${tab === k}" data-act="tab" data-tab="${k}">${l}</button>`).join('')}
      </div>
      <div id="body"></div>`;
    body();
  }

  function body() {
    const el = document.getElementById('body');
    if (tab === 'marks') el.innerHTML = marksGrid();
    else if (!calc) el.innerHTML = '<p class="muted">Calculating…</p>';
    else el.innerHTML = tab === 'dept' ? deptTable() : obeTable();
  }

  const stat = (label, value) => `<div class="stat"><span>${label}</span><b>${value}</b></div>`;

  function marksGrid() {
    if (!items.length) return '<p class="empty">This template has no assessments. Edit the template to add some.</p>';
    const spans = [];
    items.forEach(x => {
      const g = group(x.item.kind);
      const last = spans[spans.length - 1];
      if (last && last.g === g) last.n++; else spans.push({ g, n: 1 });
    });
    const gName = { Internal: 'Quizzes, assignments, project', Mid: 'Mid term', Final: 'End term' };
    const tone = x => 'tone' + ((x.clo.no - 1) % 4);
    return `<div class="hint-bar"><p class="hint">Leave a cell empty to skip it (absent or not taken). Marks above the maximum turn red. Changes save automatically. Yellow cells were just changed by the assistant.</p>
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
        ${r.students.map((s, si) => `<tr>
          <td class="c1">${si + 1}</td>
          <td class="c2"><input class="roll ${hl.has(s.cid + '|roll') ? 'hl' : ''}" data-si="${si}" data-f="roll" value="${esc(s.roll)}" aria-label="Roll number"></td>
          <td class="c3"><input class="txt ${hl.has(s.cid + '|name') ? 'hl' : ''}" data-si="${si}" data-f="name" value="${esc(s.name)}" aria-label="Student name"></td>
          ${items.map((x, xi) => {
            const v = s.marks[x.item.id];
            return `<td><input class="${hl.has(s.cid + '|' + x.item.id) ? 'hl' : ''}" data-si="${si}" data-xi="${xi}" data-id="${x.item.id}" data-max="${x.item.max}" inputmode="decimal" value="${v ?? ''}" aria-label="${esc(x.item.name)}" title="${esc(x.item.name)} (max ${num(x.item.max)})"></td>`;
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
    return `${stats}<div class="scroll"><table class="grid">
      <thead><tr><th class="c1">S #</th><th class="c2">Roll #</th><th class="c3">Name</th>
        ${head('Total evaluation', c.evalWeight)}${head('Mid term', c.midWeight)}${head('End term', c.finalWeight)}
        <th>Total marks</th><th>Total (rounded)</th><th>Grade</th></tr></thead>
      <tbody>${c.students.map((s, i) => `<tr><td class="c1">${i + 1}</td><td class="c2">${esc(s.roll)}</td><td class="c3">${esc(s.name)}</td>
        <td>${num(s.internal)}</td><td>${num(s.mid)}</td><td>${num(s.end)}</td>
        <td>${num(s.total)}</td><td>${num(s.totalRounded)}</td>
        <td><span class="grade ${s.grade === 'F' ? 'fail' : ''}">${esc(s.grade)}</span></td></tr>`).join('')}</tbody>
    </table></div>
    ${n ? '' : '<p class="empty">Add students on the Marks entry tab to see the department sheet.</p>'}`;
  }

  function obeTable() {
    const c = calc;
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
        cells += ci.kinds.map(k => `<td>${Math.round((sc.kindPct[k.kind] || 0) * 10) / 10}</td>`).join('');
        cells += `<td><b>${num(sc.weighted)}</b></td><td><span class="yn ${sc.achieved === 'Y' ? 'y' : 'n'}">${sc.achieved}</span></td>`;
      });
      cells += c.plos.map(p => `<td>${num(s.plos[p])}</td>`).join('');
      return `<tr><td class="c1">${i + 1}</td><td class="c2">${esc(s.roll)}</td><td class="c3">${esc(s.name)}</td>${cells}</tr>`;
    }).join('');
    return `${stats}<p class="hint" style="margin-bottom:12px">Each type shows the % obtained, with skipped marks left out. Weighted total = sum of (% × weight) ÷ 100, rounded.</p>
      <div class="scroll"><table class="grid">
      <thead><tr><th class="c1" rowspan="2">S #</th><th class="c2" rowspan="2">Roll #</th><th class="c3" rowspan="2">Name</th>${head1}</tr>
      <tr>${head2}</tr></thead><tbody>${rows}</tbody></table></div>
      ${n ? '' : '<p class="empty">Add students on the Marks entry tab to see the OBE sheet.</p>'}`;
  }

  shell();

  const ctx = window.SheetCtx = {
    id, r, items, hold, hl, newCid,
    get editCount() { return edits; },
    rerender() { if (tab === 'marks') body(); },
    markDirty, save,
    snapshot() { return JSON.parse(JSON.stringify(r.students)); },
    restore(snap) { r.students.splice(0, r.students.length, ...snap); hl.clear(); ctx.rerender(); },
    acceptPending: null,
    undoPending: null
  };

  app.oninput = e => {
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
          if (tab === 'marks') { if (!await settle()) break; await save(); }
          tab = b.dataset.tab;
          if (tab !== 'marks') {
            calc = null; shell();
            try { calc = await api.get(`/api/results/${id}/preview`); }
            catch (err) { tab = 'marks'; shell(); throw err; }
          }
          shell();
          break;
        }
      }
    } catch (err) { ui.error(err); }
  };

  document.dispatchEvent(new CustomEvent('sheet:ready'));
}

resultEditor(app.dataset.id).catch(showError);
