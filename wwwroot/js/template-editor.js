'use strict';

// ------------------------------------------------------------------ template builder
// The template is built by assessment type: each section (Quiz, Assignment, Project, Mid, Final) has its own marks,
// the section marks add up to 100, and every item in a section is assigned to a CLO.
// The items of a section may add up to more or less than the section's marks: they are weighted to it automatically
// (four 10-mark quizzes in a 10-mark section: each quiz counts for 2.5).

const SECTIONS = ['Quiz', 'Assignment', 'Project', 'Mid', 'Final'];
const LAB_SECTIONS = ['LabTask', 'OpenEnded', 'LabFinal'];
const SECTION_LABEL = { Quiz: 'Quizzes', Assignment: 'Assignments', Project: 'Project', Presentation: 'Presentation', Mid: 'Mid term', Final: 'Final term', LabTask: 'Lab tasks', OpenEnded: 'Open ended lab / project', LabFinal: 'Final lab' };
const ITEM_WORD = { Quiz: 'quiz', Assignment: 'assignment', Project: 'project', Presentation: 'presentation', Mid: 'mid question', Final: 'final question', LabTask: 'lab task', OpenEnded: 'open ended lab', LabFinal: 'final lab item' };
const ITEM_PREFIX = { Quiz: 'Quiz', Assignment: 'Assignment', Project: 'Project', Presentation: 'Presentation', Mid: 'Mid Q', Final: 'Final Q', LabTask: 'Lab Task', OpenEnded: 'Open Ended Lab', LabFinal: 'Final Lab' };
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
  grades: [], isLab: false, labShare: 25
});

/** A ready-made lab in the department's shape: 3 CLOs with 4 lab tasks each (60), open ended lab (15), final lab (25). */
function blankLab(course) {
  const item = (kind, name, max) => ({ id: '', kind, name, max });
  const clos = [0, 1, 2].map(c => ({ no: c + 1, plo: '', kindWeights: {},
    items: [1, 2, 3, 4].map(n => item('LabTask', `Lab Task ${c * 4 + n}`, 5)) }));
  clos[0].items.push(item('OpenEnded', 'Open Ended Lab', 15));
  clos[2].items.push(item('LabFinal', 'Final Lab', 25));
  const lab = { ...blankTemplate(), isLab: true, sectionMarks: { LabTask: 60, OpenEnded: 15, LabFinal: 25 }, clos,
    evalWeight: 60, midWeight: 15, finalWeight: 25 };
  if (course) {
    for (const f of ['university', 'faculty', 'department', 'className', 'semester', 'batch', 'session', 'subject', 'crHrs']) lab[f] = course[f];
    lab.name = course.name ? `${course.name} Lab` : '';
  }
  return lab;
}

const kindsOf = c => KINDS.filter(k => c.items.some(i => i.kind === k));

function autoWeight(c, k) {
  const total = c.items.reduce((a, i) => a + (+i.max || 0), 0);
  if (!total) return 0;
  const mine = c.items.filter(i => i.kind === k).reduce((a, i) => a + (+i.max || 0), 0);
  return Math.round(mine / total * 10000) / 100;
}

async function templateEditor(id) {
  const main = id ? await api.get('/api/templates/' + id) : app.dataset.lab ? blankLab() : blankTemplate();
  const tidy = x => {
    if (!x.clos.length) x.clos.push({ no: 1, plo: '', items: [], kindWeights: {} });
    x.clos.forEach(c => { c.kindWeights = c.kindWeights || {}; });
    return x;
  };
  tidy(main);
  if (main.lab) tidy(main.lab);
  const labTemplates = main.isLab ? [] : await api.get('/api/templates/labs');
  let hasLab = !!main.lab;
  let asCopy = false;
  let t = main;            // the template being edited on screen: the course, or its lab

  // Templates saved before sections existed: take each section's marks from the items already in it.
  if (!t.isLab && (!t.sectionMarks || !Object.keys(t.sectionMarks).length)) {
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
  const sections = () => t.isLab ? LAB_SECTIONS : (countKind('Presentation') || sectionMarks('Presentation') ? ['Quiz', 'Assignment', 'Project', 'Presentation', 'Mid', 'Final'] : SECTIONS);
  const sectionTotal = () => sections().reduce((a, k) => a + sectionMarks(k), 0);
  const same = (a, b) => Math.abs(a - b) < 1e-9;

  // ---- theory / lab
  const labPanel = () => `
    <section class="panel">
      <div class="panel-head"><h2>Lab</h2><p>A course with a lab gets its own lab marks, lab OBE and lab result sheets in the same workbook.</p></div>
      <label class="check"><input type="checkbox" data-lab="on" ${hasLab ? 'checked' : ''}> This course has a lab</label>
      ${hasLab ? `<div class="grid2">
        <label class="f">Lab template
          <select data-lab="pick">
            <option value="">${main.lab && !main.lab.id ? 'New lab template (edit it in the Lab tab)' : 'Create a new lab template'}</option>
            ${labTemplates.map(l => `<option value="${l.id}" ${main.lab && main.lab.id === l.id ? 'selected' : ''}>${esc(l.name)}</option>`).join('')}
          </select></label>
        <label class="f">Lab share of the course total (%)<input type="number" min="0" max="100" step="any" data-main="labShare" value="${main.labShare}"></label>
      </div>
      <p class="hint">The department sheet counts theory as ${num(100 - main.labShare)}% and the lab as ${num(+main.labShare)}% of the course total.</p>
      ${main.lab && main.lab.id ? `<label class="check"><input type="checkbox" data-lab="copy" ${asCopy ? 'checked' : ''}> Save my lab edits as a new copy (leave the original lab template unchanged)</label>
        <p class="hint">Without this, edits in the Lab tab also change this lab template for other courses that use it.</p>` : ''}` : ''}
    </section>`;

  const partTabs = () => !main.isLab && hasLab ? `<div class="tabs" role="tablist">
    ${[[main, 'Theory'], [main.lab, 'Lab']].map(([x, l]) =>
      `<button type="button" class="tab ${t === x ? 'on' : ''}" role="tab" aria-selected="${t === x}" data-act="part" data-part="${l}">${l}</button>`).join('')}</div>` : '';

  const fieldsNow = () => !t.isLab ? headerFields
    : t === main ? headerFields
    : [['name', 'Lab template name *'], ['teacher', 'Lab instructor (empty = course teacher)']];

  function render() {
    app.innerHTML = `
      <div class="page-head"><div><a class="crumb" href="/sheets">Result sheets</a>
        <h1>${id ? 'Edit' : 'New'} ${main.isLab ? 'lab template' : 'template'}</h1>
        <p class="lede">Describe the course once. Every result sheet made from this template reuses it.</p></div>
        <div class="actions"><a class="btn" href="/sheets">Cancel</a><button class="btn primary" data-act="save">Save template</button></div></div>

      ${partTabs()}
      <div class="builder">
        <div class="builder-main">
          <section class="panel">
            <div class="panel-head"><h2>${t === main ? 'Course details' : 'Lab details'}</h2><p>Printed at the top of the department and OBE sheets.</p></div>
            <div class="grid2">${fieldsNow().map(([f, l]) =>
              `<label class="f">${l}<input data-f="${f}" value="${esc(t[f])}"></label>`).join('')}</div>
          </section>

          ${t === main && !main.isLab ? labPanel() : ''}

          <section class="panel">
            <div class="panel-head"><h2>Marks distribution</h2>
              <p>Give each section its marks. The sections must add up to ${TOTAL_MARKS}. A section's items can add up to more or less than its marks: they are weighted to fit.</p></div>
            <div class="grid2">${sections().map(k =>
              `<label class="f">${SECTION_LABEL[k]}<input type="number" min="0" step="any" data-sm="${k}" value="${sectionMarks(k)}"></label>`).join('')}
              ${t === main ? `<label class="f">CLO achieved at weighted total of (%)<input type="number" data-f="cloThreshold" value="${t.cloThreshold}"></label>` : ''}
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
      ${t.isLab ? '' : kinds.length ? `<div class="kw"><b>OBE weight (%)</b> ${kinds.map(k =>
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
          <td>${k === 'OpenEnded' ? '<span class="hint">Split across CLOs</span>' : `<select data-ci="${r.ci}" data-ii="${r.ii}" data-f="clo" aria-label="CLO">${t.clos.map((c, i) =>
            `<option value="${i}" ${i === r.ci ? 'selected' : ''}>CLO ${i + 1}${c.plo ? ' (' + esc(c.plo) + ')' : ''}</option>`).join('')}</select>`}</td>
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
    if (el.dataset.main) { main[el.dataset.main] = el.value === '' ? 0 : +el.value; return; }
    if (el.dataset.lab) return;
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

  app.onchange = async e => {
    const el = e.target;
    if (el.dataset.main) { render(); return; }
    if (el.dataset.lab === 'on') {
      hasLab = el.checked;
      if (hasLab && !main.lab) main.lab = blankLab(main);
      render();
      return;
    }
    if (el.dataset.lab === 'copy') { asCopy = el.checked; return; }
    if (el.dataset.lab === 'pick') {
      try {
        main.lab = el.value ? tidy(await api.get('/api/templates/' + el.value)) : blankLab(main);
        asCopy = false;
      } catch (err) { ui.error(err, 'Lab template not loaded'); }
      render();
      return;
    }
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
      case 'part':
        t = b.dataset.part === 'Lab' ? main.lab : main;
        render();
        break;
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
        const current = t;
        const problems = [];
        const parts = main.isLab ? [main] : hasLab ? [main, main.lab] : [main];
        for (const part of parts) {
          t = part;
          const pre = part !== main ? 'Lab: ' : '';
          const found = [];
          if (!t.name.trim()) found.push('Enter a template name.');
          const total = sectionTotal();
          if (!same(total, TOTAL_MARKS)) found.push(`The sections add up to ${num(total)} marks. They must total ${TOTAL_MARKS}.`);
          sections().forEach(k => {
            const n = countKind(k), raw = assigned(k), m = sectionMarks(k);
            if (n > 0 && m <= 0) found.push(`${SECTION_LABEL[k]} has ${n} item${n === 1 ? '' : 's'} but 0 marks. Give the section some marks or remove its items.`);
            if (n === 0 && m > 0) found.push(`${SECTION_LABEL[k]} has ${num(m)} marks but no items. Add an item to it.`);
            if (n > 0 && m > 0 && raw <= 0) found.push(`${SECTION_LABEL[k]}: the items need max marks above 0 so they can be weighted.`);
          });
          if (t.clos.every(c => c.items.length === 0)) found.push('Add at least one assessment.');
          if (t.clos.some(c => c.items.some(i => !i.name.trim()))) found.push('Every assessment needs a name.');
          problems.push(...found.map(p => pre + p));
          // Keep the Internal / Mid / End totals in step with the sections.
          const m = k => sectionMarks(k);
          t.evalWeight = m('Quiz') + m('Assignment') + m('Project') + m('Presentation') + m('LabTask');
          t.midWeight = m('Mid') + m('OpenEnded');
          t.finalWeight = m('Final') + m('LabFinal');
        }
        t = current;
        if (problems.length) {
          ui.toast('error', 'Fix these before saving:', { details: problems, title: 'Template not saved' });
          break;
        }
        const payload = { ...main, lab: null };
        if (!main.isLab && hasLab) {
          const lab = { ...main.lab, cloThreshold: main.cloThreshold };
          if (asCopy && lab.id) {
            lab.id = '';
            if (labTemplates.some(x => x.name === lab.name)) lab.name += ' (copy)';
          }
          payload.lab = lab;
        }
        b.disabled = true;
        try {
          await api.send('POST', '/api/templates', payload);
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
