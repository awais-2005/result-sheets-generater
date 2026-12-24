'use strict';

// ------------------------------------------------------------------ template builder
// The template is built by assessment type: each section (Quiz, Assignment, Project, Mid, Final) has its own marks,
// the section marks add up to 100, and every item in a section is assigned to a CLO.
// The items of a section may add up to more or less than the section's marks: they are weighted to it automatically
// (four 10-mark quizzes in a 10-mark section: each quiz counts for 2.5).

const SECTIONS = ['Quiz', 'Assignment', 'Project', 'Mid', 'Final'];
const SECTION_LABEL = { Quiz: 'Quizzes', Assignment: 'Assignments', Project: 'Project', Presentation: 'Presentation', Mid: 'Mid term', Final: 'Final term' };
const ITEM_WORD = { Quiz: 'quiz', Assignment: 'assignment', Project: 'project', Presentation: 'presentation', Mid: 'mid question', Final: 'final question' };
const ITEM_PREFIX = { Quiz: 'Quiz', Assignment: 'Assignment', Project: 'Project', Presentation: 'Presentation', Mid: 'Mid Q', Final: 'Final Q' };
const TOTAL_MARKS = 100;

const blankTemplate = () => ({
  id: '', name: '',
  university: 'National University of Modern Languages',
  faculty: 'Faculty of Engineering & Computing',
  department: 'Department of Computer Science',
  className: '', semester: '', batch: '', session: 'Morning', subject: '', teacher: '', crHrs: '',
  evalWeight: 25, midWeight: 25, finalWeight: 50, cloThreshold: 50,
  sectionMarks: { Quiz: 10, Assignment: 10, Project: 5, Mid: 25, Final: 50 },
  clos: [{ no: 1, plo: '', items: [], kindWeights: {} }],
  grades: []
});

const kindsOf = c => KINDS.filter(k => c.items.some(i => i.kind === k));

function autoWeight(c, k) {
  const total = c.items.reduce((a, i) => a + (+i.max || 0), 0);
  if (!total) return 0;
  const mine = c.items.filter(i => i.kind === k).reduce((a, i) => a + (+i.max || 0), 0);
  return Math.round(mine / total * 10000) / 100;
}

async function templateEditor(id) {
  const t = id ? await api.get('/api/templates/' + id) : blankTemplate();
  if (!t.clos.length) t.clos.push({ no: 1, plo: '', items: [], kindWeights: {} });
  t.clos.forEach(c => { c.kindWeights = c.kindWeights || {}; });

  // Templates saved before sections existed: take each section's marks from the items already in it.
  if (!t.sectionMarks || !Object.keys(t.sectionMarks).length) {
    t.sectionMarks = {};
    KINDS.forEach(k => {
      t.sectionMarks[k] = t.clos.reduce((a, c) => a + c.items.filter(i => i.kind === k).reduce((b, i) => b + (+i.max || 0), 0), 0);
    });
  }

  const headerFields = [
    ['name', 'Template name *'], ['university', 'University'], ['faculty', 'Faculty'], ['department', 'Department'],
    ['className', 'Class (e.g. BSCS 4B)'], ['semester', 'Semester or term (e.g. Spring 2026)'], ['batch', 'Batch'],
    ['session', 'Session'], ['subject', 'Subject'], ['teacher', 'Teacher'], ['crHrs', 'Credit hours (e.g. 2 + 0)']
  ];

  const itemsOf = k => {
    const rows = [];
    t.clos.forEach((c, ci) => c.items.forEach((it, ii) => { if (it.kind === k) rows.push({ ci, ii, it }); }));
    return rows;
  };
  const countKind = k => itemsOf(k).length;
  const sectionMarks = k => +t.sectionMarks[k] || 0;
  const assigned = k => itemsOf(k).reduce((a, r) => a + (+r.it.max || 0), 0);
  /** Marks of the department total that one raw mark of this section is worth. */
  const scaleOf = k => { const raw = assigned(k); return raw > 0 ? sectionMarks(k) / raw : 0; };
  // Presentation is no longer offered for new templates, but older templates may still use it.
  const sections = () => (countKind('Presentation') || sectionMarks('Presentation') ? ['Quiz', 'Assignment', 'Project', 'Presentation', 'Mid', 'Final'] : SECTIONS);
  const sectionTotal = () => sections().reduce((a, k) => a + sectionMarks(k), 0);
  const same = (a, b) => Math.abs(a - b) < 1e-9;

  function render() {
    app.innerHTML = `
      <div class="page-head"><div><a class="crumb" href="/sheets">Result sheets</a>
        <h1>${id ? 'Edit template' : 'New template'}</h1>
        <p class="lede">Describe the course once. Every result sheet made from this template reuses it.</p></div>
        <div class="actions"><a class="btn" href="/sheets">Cancel</a><button class="btn primary" data-act="save">Save template</button></div></div>

      <div class="builder">
        <div class="builder-main">
          <section class="panel">
            <div class="panel-head"><h2>Course details</h2><p>Printed at the top of the department and OBE sheets.</p></div>
            <div class="grid2">${headerFields.map(([f, l]) =>
              `<label class="f">${l}<input data-f="${f}" value="${esc(t[f])}"></label>`).join('')}</div>
          </section>

          <section class="panel">
            <div class="panel-head"><h2>Marks distribution</h2>
              <p>Give each section its marks. The sections must add up to ${TOTAL_MARKS}. A section's items can add up to more or less than its marks: they are weighted to fit.</p></div>
            <div class="grid2">${sections().map(k =>
              `<label class="f">${SECTION_LABEL[k]}<input type="number" min="0" step="any" data-sm="${k}" value="${sectionMarks(k)}"></label>`).join('')}
              <label class="f">CLO achieved at weighted total of (%)<input type="number" data-f="cloThreshold" value="${t.cloThreshold}"></label>
            </div>
            <p class="sum-line" id="sum-line"></p>
          </section>

          <div class="section-title"><div><h2>CLOs</h2>
            <p class="hint">Add the course CLOs and map each to a PLO. Quizzes, assignments, and exam questions are assigned to a CLO below.</p></div>
            <button class="btn" data-act="add-clo">Add CLO</button></div>
          ${t.clos.map((c, ci) => cloCard(c, ci)).join('')}

          <div class="section-title"><div><h2>Assessments</h2>
            <p class="hint">Add each item to its section and choose the CLO it belongs to.</p></div></div>
          ${sections().map(k => sectionPanel(k)).join('')}
        </div>

        <aside class="builder-aside"><div class="panel">
          <h3>Marks balance</h3>
          <div id="balance"></div>
        </div></aside>
      </div>`;
    refreshInfo();
  }

  function cloCard(c, ci) {
    const kinds = kindsOf(c);
    return `<div class="clo tone${ci % 4}">
      <div class="clo-head"><span class="clo-badge">CLO ${ci + 1}</span>
        <label class="f">Mapped PLO (e.g. PLO 2)<input data-ci="${ci}" data-f="plo" value="${esc(c.plo)}"></label>
        ${t.clos.length > 1 ? `<button class="btn sm ghost danger" data-act="del-clo" data-ci="${ci}">Remove CLO</button>` : ''}</div>
      ${kinds.length ? `<div class="kw"><b>OBE weight (%)</b> ${kinds.map(k =>
        `<label>${kindName(k)}
          <input type="number" step="any" data-ci="${ci}" data-kw="${k}" placeholder="${autoWeight(c, k)}"
            value="${c.kindWeights[k] ?? ''}"></label>`).join('')}
        <span>Leave empty to calculate from max marks.</span></div>`
        : '<p class="hint">No assessments assigned to this CLO yet.</p>'}
    </div>`;
  }

  function sectionPanel(k) {
    const rows = itemsOf(k);
    return `<section class="panel sec-panel">
      <div class="panel-head split"><h2>${SECTION_LABEL[k]}</h2><span class="sec-marks" id="sm-${k}"></span></div>
      ${rows.length ? `<table class="items"><tr><th></th><th>Name</th><th>CLO</th><th>Max marks</th><th title="What this item is worth in the section's marks">Counts for</th><th></th></tr>
        ${rows.map((r, n) => `<tr>
          <td>${n + 1}</td>
          <td><input data-ci="${r.ci}" data-ii="${r.ii}" data-f="name" value="${esc(r.it.name)}" aria-label="Name"></td>
          <td><select data-ci="${r.ci}" data-ii="${r.ii}" data-f="clo" aria-label="CLO">${t.clos.map((c, i) =>
            `<option value="${i}" ${i === r.ci ? 'selected' : ''}>CLO ${i + 1}${c.plo ? ' (' + esc(c.plo) + ')' : ''}</option>`).join('')}</select></td>
          <td><input type="number" min="0" step="any" data-ci="${r.ci}" data-ii="${r.ii}" data-f="max" value="${r.it.max}" aria-label="Max marks"></td>
          <td class="cf" data-cf data-ci="${r.ci}" data-ii="${r.ii}" data-k="${k}"></td>
          <td><button class="btn sm ghost danger" data-act="del-item" data-ci="${r.ci}" data-ii="${r.ii}" title="Remove" aria-label="Remove">✕</button></td></tr>`).join('')}
      </table>` : `<p class="hint">No ${ITEM_WORD[k]}s yet. Add one below.</p>`}
      <div class="adds"><button class="btn sm" data-act="add-item" data-kind="${k}">Add ${ITEM_WORD[k]}</button></div>
    </section>`;
  }

  function refreshInfo() {
    const secs = sections();
    const total = sectionTotal();
    const pct = Math.min(total / TOTAL_MARKS * 100, 100);
    const ok = same(total, TOTAL_MARKS);
    const note = ok ? 'Balanced' : total < TOTAL_MARKS ? `${num(TOTAL_MARKS - total)} marks left to assign` : `${num(total - TOTAL_MARKS)} marks over`;
    const el = document.getElementById('balance');
    if (el) el.innerHTML =
      `<div class="meter ${ok ? 'ok' : 'warn'}"><div class="meter-top"><span>Sections total</span><b>${num(total)} / ${TOTAL_MARKS}</b></div>
        <div class="meter-bar"><i style="width:${pct}%"></i></div><small>${note}</small></div>
      <ul class="sec-list">${secs.map(k => {
        const n = countKind(k), raw = assigned(k), m = sectionMarks(k);
        const scaled = n > 0 && raw > 0 && m > 0 && !same(raw, m);
        return `<li><span>${SECTION_LABEL[k]}</span><b>${num(m)}</b><small>${n} item${n === 1 ? '' : 's'}${scaled ? ', weighted' : ''}</small></li>`;
      }).join('')}</ul>
      <dl class="facts"><div><dt>CLOs</dt><dd>${t.clos.length}</dd></div>
        <div><dt>Assessments</dt><dd>${secs.reduce((a, k) => a + countKind(k), 0)}</dd></div></dl>`;

    const line = document.getElementById('sum-line');
    if (line) {
      line.className = 'sum-line ' + (ok ? 'ok' : 'warn');
      line.textContent = ok ? `Total ${num(total)} / ${TOTAL_MARKS}`
        : total < TOTAL_MARKS ? `Total ${num(total)} / ${TOTAL_MARKS}: ${num(TOTAL_MARKS - total)} marks left to assign`
        : `Total ${num(total)} / ${TOTAL_MARKS}: ${num(total - TOTAL_MARKS)} marks over`;
    }
    secs.forEach(k => {
      const s = document.getElementById('sm-' + k);
      if (!s) return;
      const n = countKind(k), raw = assigned(k), m = sectionMarks(k);
      let cls = 'ok', text;
      if (n === 0) { text = m > 0 ? `${num(m)} marks, but no items yet` : 'No items'; cls = m > 0 ? 'warn' : 'ok'; }
      else if (m <= 0) { text = `${n} item${n === 1 ? '' : 's'} but 0 marks in the distribution`; cls = 'warn'; }
      else if (raw <= 0) { text = 'Give the items max marks'; cls = 'warn'; }
      else if (same(raw, m)) text = `Items add up to ${num(raw)} marks`;
      else { text = `Items add up to ${num(raw)}, weighted to ${num(m)} marks (x${Math.round(m / raw * 1000) / 1000})`; cls = 'scaled'; }
      s.className = 'sec-marks ' + cls;
      s.textContent = text;
    });
    app.querySelectorAll('[data-cf]').forEach(td => {
      const it = t.clos[+td.dataset.ci].items[+td.dataset.ii];
      td.textContent = num(Math.round((+it.max || 0) * scaleOf(td.dataset.k) * 1000) / 1000);
    });
    app.querySelectorAll('[data-kw]').forEach(inp => {
      inp.placeholder = autoWeight(t.clos[+inp.dataset.ci], inp.dataset.kw);
    });
  }

  render();

  app.oninput = e => {
    const el = e.target;
    const f = el.dataset.f;
    if (el.dataset.sm) {
      t.sectionMarks[el.dataset.sm] = el.value === '' ? 0 : +el.value;
      refreshInfo();
      return;
    }
    if (el.dataset.kw) {
      const c = t.clos[+el.dataset.ci];
      if (el.value === '') delete c.kindWeights[el.dataset.kw];
      else c.kindWeights[el.dataset.kw] = +el.value;
      return;
    }
    if (!f || f === 'clo') return;
    if (el.dataset.ci !== undefined && el.dataset.ii !== undefined) {
      const it = t.clos[+el.dataset.ci].items[+el.dataset.ii];
      it[f] = f === 'max' ? (el.value === '' ? 0 : +el.value) : el.value;
    } else if (el.dataset.ci !== undefined) {
      t.clos[+el.dataset.ci][f] = el.value;
    } else {
      t[f] = el.type === 'number' ? (el.value === '' ? 0 : +el.value) : el.value;
    }
    refreshInfo();
  };

  app.onchange = e => {
    const el = e.target;
    if (el.dataset.f === 'clo') {
      // Move the item to the chosen CLO.
      const from = t.clos[+el.dataset.ci];
      const [it] = from.items.splice(+el.dataset.ii, 1);
      t.clos[+el.value].items.push(it);
      render();
    } else if (el.dataset.f === 'plo') {
      render(); // CLO dropdown labels show the PLO
    }
  };

  app.onclick = async e => {
    const b = e.target.closest('[data-act]');
    if (!b) return;
    const ci = +b.dataset.ci;
    switch (b.dataset.act) {
      case 'add-clo':
        t.clos.push({ no: t.clos.length + 1, plo: '', items: [], kindWeights: {} });
        render();
        break;
      case 'del-clo': {
        const n = t.clos[ci].items.length;
        const msg = n ? `This also removes its ${n} assessment${n > 1 ? 's' : ''}.` : 'This CLO has no assessments.';
        if (await ui.confirm(msg, { title: `Remove CLO ${ci + 1}?`, confirmText: 'Remove CLO', danger: true })) { t.clos.splice(ci, 1); render(); }
        break;
      }
      case 'add-item': {
        const k = b.dataset.kind;
        const rows = itemsOf(k);
        const last = rows.length ? rows[rows.length - 1].ci : 0;
        t.clos[last].items.push({ id: '', kind: k, name: `${ITEM_PREFIX[k]} ${rows.length + 1}`, max: 10 });
        render();
        break;
      }
      case 'del-item':
        t.clos[ci].items.splice(+b.dataset.ii, 1);
        render();
        break;
      case 'save': {
        const problems = [];
        if (!t.name.trim()) problems.push('Enter a template name.');
        const secs = sections();
        const total = sectionTotal();
        if (!same(total, TOTAL_MARKS)) problems.push(`The sections add up to ${num(total)} marks. They must total ${TOTAL_MARKS}.`);
        secs.forEach(k => {
          const n = countKind(k), raw = assigned(k), m = sectionMarks(k);
          if (n > 0 && m <= 0) problems.push(`${SECTION_LABEL[k]} has ${n} item${n === 1 ? '' : 's'} but 0 marks. Give the section some marks or remove its items.`);
          if (n === 0 && m > 0) problems.push(`${SECTION_LABEL[k]} has ${num(m)} marks but no items. Add an item to it.`);
          if (n > 0 && m > 0 && raw <= 0) problems.push(`${SECTION_LABEL[k]}: the items need max marks above 0 so they can be weighted.`);
        });
        if (t.clos.every(c => c.items.length === 0)) problems.push('Add at least one assessment.');
        if (t.clos.some(c => c.items.some(i => !i.name.trim()))) problems.push('Every assessment needs a name.');
        if (problems.length) {
          ui.toast('error', 'Fix these before saving:', { details: problems, title: 'Template not saved' });
          break;
        }
        // Keep the Internal / Mid / End totals in step with the sections.
        const m = k => sectionMarks(k);
        t.evalWeight = m('Quiz') + m('Assignment') + m('Project') + m('Presentation');
        t.midWeight = m('Mid');
        t.finalWeight = m('Final');
        b.disabled = true;
        try {
          await api.send('POST', '/api/templates', t);
          location.href = '/sheets';
        } catch (err) {
          b.disabled = false;
          ui.error(err, 'Template not saved');
        }
        break;
      }
    }
  };
}

templateEditor(app.dataset.id || null).catch(showError);
