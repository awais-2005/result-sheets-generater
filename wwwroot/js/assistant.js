'use strict';

// Sheet assistant: a minimisable chat sidebar on the result page.
//
// Typing, pasting, attaching or speaking all end the same way: the server asks Gemini for a list of operations,
// this file applies them to the grid (highlighted in yellow), and the teacher accepts or undoes the change.
//
// Voice flow: microphone -> speech to text -> Gemini tidies the transcript -> teacher checks and edits it ->
// the confirmed text goes to Gemini again -> operations come back as JSON -> applied to the sheet -> Accept / Undo.

(function () {
  const OPEN_KEY = 'rsg.assistant.open';
  const LANG_KEY = 'rsg.assistant.lang';
  const ENGINE_KEY = 'rsg.assistant.engine';
  const GUIDE_KEY = 'rsg.assistant.guide';
  const MAX_UPLOAD = 10 * 1024 * 1024;
  const FILE_EXT = ['.csv', '.tsv', '.txt', '.md', '.xlsx', '.pdf', '.png', '.jpg', '.jpeg', '.webp', '.heic'];

  const store = {
    get(k, d) { try { return localStorage.getItem(k) ?? d; } catch { return d; } },
    set(k, v) { try { localStorage.setItem(k, v); } catch { /* private mode: fine */ } }
  };

  function init() {
    const ctx = window.SheetCtx;
    const root = document.getElementById('assistant-root');
    if (!ctx || !root) return;

    const SR = window.SpeechRecognition || window.webkitSpeechRecognition;
    const stack = [];            // changes the teacher can still undo, newest last
    let files = [];
    let busy = false;
    let listening = null;        // { stop() } while recording

    root.innerHTML = `
      <button class="ai-launch" id="ai-launch" type="button" aria-controls="assistant">
        <svg width="18" height="18" viewBox="0 0 24 24" fill="none" aria-hidden="true"><path d="M12 3l1.8 5.2L19 10l-5.2 1.8L12 17l-1.8-5.2L5 10l5.2-1.8L12 3Z" fill="currentColor"/><path d="M19 16l.8 2.2L22 19l-2.2.8L19 22l-.8-2.2L16 19l2.2-.8L19 16Z" fill="currentColor"/></svg>
        Assistant</button>
      <aside class="assistant" id="assistant" aria-label="Sheet assistant" hidden>
        <header class="ai-head">
          <div><h2>Sheet assistant</h2><p>Type, paste, attach a list, or speak.</p></div>
          <div class="ai-head-btns">
            <button class="btn sm ghost" type="button" data-ai="new" title="Forget this conversation">New chat</button>
            <button class="btn sm ghost" type="button" data-ai="min" aria-label="Minimise the assistant" title="Minimise">
              <svg width="16" height="16" viewBox="0 0 16 16" fill="none" aria-hidden="true"><path d="m6 3 5 5-5 5" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/></svg></button>
          </div>
        </header>
        <details class="ai-guide" id="ai-guide">
          <summary>What the assistant can and cannot do</summary>
          <div class="ai-guide-body">
            <h3>It can</h3>
            <ul>
              <li><b>Add or fix students.</b> From a typed list, pasted text, an Excel/CSV file, a PDF or a photo of a list. Rename, correct roll numbers, tidy names (<i>Title Case</i>, UPPER), remove students or repeated roll numbers.</li>
              <li><b>Enter marks.</b> One mark, a whole column, or "full marks" for one student or everyone. Fill all empty cells with 0 (or any value).</li>
              <li><b>Change marks in bulk.</b> Add or subtract marks or a percent of the maximum, or scale by a factor, for everyone, one student, one item or one type such as all quizzes. Marks never go below 0 or above the maximum.</li>
              <li><b>Make students pass.</b> Raises every assessment by the same percent of its maximum, as little as needed, until the overall total, every CLO, every PLO, or all of them reach the pass mark. You can set your own percentage or cap the increase.</li>
              <li><b>Sort and clean.</b> By roll, name or total marks. Clear a column, a student, or the whole sheet.</li>
              <li><b>Answer questions.</b> Who failed, who has no marks, who missed CLO 2, class average, top students.</li>
            </ul>
            <h3>It cannot</h3>
            <ul>
              <li>Change the template: items, maximum marks, weights, CLO threshold or grade bands. Do that in the template editor.</li>
              <li>Invent marks. If a roll number, name or item is unclear it asks you instead of guessing.</li>
              <li>Raise a blank assessment: blank cells stay blank and count as 0 in totals.</li>
              <li>Save without you: every change is highlighted and waits for <b>Accept</b> or <b>Undo</b>.</li>
            </ul>
            <h3>Try saying</h3>
            <div class="ai-chips">
              <button type="button" data-try="Make all failed students pass in overall, all CLOs and all PLOs">Make all failed students pass</button>
              <button type="button" data-try="Make roll 2258001 pass overall, raising every assessment by no more than 10%">Pass one student, at most +10%</button>
              <button type="button" data-try="Enter 0 in all empty cells">Fill empty cells with 0</button>
              <button type="button" data-try="Add 1 mark to every quiz for everyone">Add 1 mark to all quizzes</button>
              <button type="button" data-try="Sort the students by total marks, highest first">Sort by total, highest first</button>
              <button type="button" data-try="Which students failed any CLO?">Who failed a CLO?</button>
            </div>
          </div>
        </details>
        <div class="ai-banner" id="ai-banner" hidden></div>
        <div class="ai-body" id="ai-body" role="log" aria-live="polite" aria-label="Conversation"></div>
        <section class="ai-voice" id="ai-voice" hidden aria-label="Voice input"></section>
        <form class="ai-compose" id="ai-form">
          <div class="ai-files" id="ai-files"></div>
          <textarea id="ai-input" rows="2" maxlength="6000" placeholder="e.g. Add students: 2258001 Ali Khan, 2258002 Sara Ahmed" aria-label="Message to the assistant"></textarea>
          <div class="ai-tools">
            <button class="btn sm ghost" type="button" data-ai="attach" title="Attach a CSV, Excel, PDF or photo of a list">
              <svg width="16" height="16" viewBox="0 0 24 24" fill="none" aria-hidden="true"><path d="m21 11-8.5 8.5a5 5 0 0 1-7-7L14 4a3.3 3.3 0 0 1 4.7 4.7l-8.6 8.6a1.7 1.7 0 0 1-2.4-2.4l7.8-7.8" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/></svg>Attach</button>
            <input type="file" id="ai-file" multiple hidden accept="${FILE_EXT.join(',')}">
            <button class="btn sm" type="button" id="ai-mic" data-ai="mic" aria-pressed="false">
              <svg width="16" height="16" viewBox="0 0 24 24" fill="none" aria-hidden="true"><rect x="9" y="3" width="6" height="11" rx="3" stroke="currentColor" stroke-width="1.8"/><path d="M5 11a7 7 0 0 0 14 0M12 18v3" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"/></svg><span>Speak</span></button>
            <details class="ai-opts"><summary class="btn sm ghost" aria-label="Voice settings">Voice settings</summary>
              <div class="ai-opts-pop">
                <label class="f">Language spoken
                  <select id="ai-lang">
                    <option value="en-US">English (US)</option><option value="en-GB">English (UK)</option><option value="en-IN">English (India)</option>
                    <option value="ur-PK">Urdu (Pakistan)</option><option value="hi-IN">Hindi</option>
                  </select></label>
                <label class="f">Speech to text by
                  <select id="ai-engine">
                    <option value="browser">This browser (free, live)</option>
                    <option value="gemini">Gemini (free, better with names)</option>
                  </select></label>
              </div></details>
            <button class="btn primary sm" type="submit" id="ai-send">Send</button>
          </div>
        </form>
      </aside>`;

    const $ = id => document.getElementById(id);
    const panel = $('assistant'), launch = $('ai-launch'), body = $('ai-body'), input = $('ai-input');

    // ------------------------------------------------------------------ open / minimise
    function setOpen(open) {
      panel.hidden = !open;
      launch.hidden = open;
      document.body.classList.toggle('ai-open', open);
      store.set(OPEN_KEY, open ? '1' : '0');
      if (open) { scrollDown(); setTimeout(() => input.focus(), 50); }
    }
    launch.onclick = () => setOpen(true);
    setOpen(store.get(OPEN_KEY, '0') === '1');

    // ------------------------------------------------------------------ settings
    const lang = $('ai-lang'), engine = $('ai-engine');
    lang.value = store.get(LANG_KEY, 'en-US');
    engine.value = store.get(ENGINE_KEY, SR ? 'browser' : 'gemini');
    if (!SR) { engine.value = 'gemini'; engine.querySelector('[value="browser"]').disabled = true; engine.querySelector('[value="browser"]').textContent = 'This browser (not supported here)'; }
    lang.onchange = () => store.set(LANG_KEY, lang.value);
    engine.onchange = () => store.set(ENGINE_KEY, engine.value);

    // ------------------------------------------------------------------ transcript rendering
    const html = t => esc(t).replace(/\n/g, '<br>');
    function scrollDown() { body.scrollTop = body.scrollHeight; }

    function welcome() {
      body.innerHTML = `<div class="ai-welcome">
        <p><b>What can I do?</b> Fill the sheet from what you tell me, and you stay in control: every change is highlighted and waits for your Accept or Undo.</p>
        <div class="ai-chips">
          <button type="button" data-try="Add these students: 2258001 Ali Khan, 2258002 Sara Ahmed, 2258003 Hira Malik">Add a list of students</button>
          <button type="button" data-try="Give 8 in the first quiz to roll 2258001 and 9 to roll 2258002">Enter marks for a quiz</button>
          <button type="button" data-try="Make all failed students pass in overall, CLOs and PLOs">Make failed students pass</button>
        </div>
        <p class="hint">Paste a list, attach an Excel/CSV file or a photo of one, or press Speak and say it.</p></div>`;
    }

    function addUser(text, atts, voice) {
      body.querySelector('.ai-welcome')?.remove();
      const el = document.createElement('div');
      el.className = 'm user';
      el.innerHTML = `<div class="bubble">${voice ? '<span class="vtag">Spoken</span>' : ''}${html(text)}${atts.length ? `<div class="att">${atts.map(f => `<span class="chip">${esc(f.name)}</span>`).join('')}</div>` : ''}</div>`;
      body.appendChild(el); scrollDown();
    }
    function addAssistant(text, id) {
      body.querySelector('.ai-welcome')?.remove();
      const el = document.createElement('div');
      el.className = 'm model';
      el.dataset.id = id || '';
      el.innerHTML = `<div class="bubble">${html(text)}</div>`;
      body.appendChild(el); scrollDown();
      return el;
    }
    function addProblem(text) {
      const el = document.createElement('div');
      el.className = 'm model';
      el.innerHTML = `<div class="bubble problem" role="alert">${html(text)}</div>`;
      body.appendChild(el); scrollDown();
    }
    function typing(on) {
      body.querySelector('.typing')?.remove();
      if (!on) return;
      const el = document.createElement('div');
      el.className = 'm model typing';
      el.innerHTML = '<div class="bubble"><span class="dots"><i></i><i></i><i></i></span> Working on it</div>';
      body.appendChild(el); scrollDown();
    }

    // ------------------------------------------------------------------ applying operations to the grid
    const norm = s => String(s ?? '').toLowerCase().replace(/\s+/g, ' ').trim();
    const normRoll = s => String(s ?? '').toLowerCase().replace(/[\s\-_]/g, '');
    const normItem = s => String(s ?? '').toLowerCase().replace(/[^a-z0-9]/g, '');
    const plural = (n, w) => `${n} ${w}${n === 1 ? '' : 's'}`;

    function findItem(name) {
      const key = normItem(name);
      if (!key) return null;
      const exact = ctx.items.filter(x => normItem(x.item.name) === key);
      if (exact.length >= 1) return exact[0].item;
      const part = ctx.items.filter(x => normItem(x.item.name).includes(key));
      return part.length === 1 ? part[0].item : null;
    }

    function findStudent(roll, name) {
      const list = ctx.r.students;
      if (roll) {
        const m = list.filter(s => normRoll(s.roll) === normRoll(roll));
        if (m.length === 1) return { s: m[0] };
        if (m.length > 1) return { err: `more than one student has roll ${roll}` };
      }
      if (name) {
        let m = list.filter(s => norm(s.name) === norm(name));
        if (!m.length) m = list.filter(s => norm(s.name).includes(norm(name)));
        if (m.length === 1) return { s: m[0] };
        if (m.length > 1) return { err: `"${name}" matches ${m.length} students` };
      }
      return { err: `no student found for ${roll || name || 'that entry'}` };
    }

    const label = s => s.name || s.roll || 'a student';

    // ------------------------------------------------------------------ results maths
    // Mirror of Services/Calculator.cs. It is only used to plan "make pass" changes and to sort by total;
    // the numbers the teacher sees on the Results tab still come from the server.
    const T = ctx.r.template;
    const KIND_LIST = ['Quiz', 'Assignment', 'Project', 'Presentation', 'Mid', 'Final'];
    const r9 = v => Math.round(v * 1e9) / 1e9;
    const r2 = v => Math.round(v * 100) / 100;
    const round0 = v => Math.floor(v + 0.5);
    const finite = v => v !== null && v !== undefined && v !== '' && Number.isFinite(+v);
    const allItems = () => T.clos.flatMap(c => c.items);

    function scaleOf(kind) {
      const sm = T.sectionMarks || {};
      if (!(kind in sm)) return 1;
      const raw = allItems().filter(i => i.kind === kind).reduce((a, i) => a + i.max, 0);
      return raw > 0 ? sm[kind] / raw : 1;
    }
    function kindWeight(c, kind) {
      if (c.kindWeights && kind in c.kindWeights) return c.kindWeights[kind];
      const total = c.items.reduce((a, i) => a + i.max, 0);
      if (total <= 0) return 0;
      return r2(c.items.filter(i => i.kind === kind).reduce((a, i) => a + i.max, 0) / total * 100);
    }
    function passMark() {
      const band = [...(T.grades || [])].sort((a, b) => a.minTotal - b.minTotal)
        .find(b => String(b.grade || '').trim().toUpperCase() !== 'F' && b.minTotal > 0);
      return band ? band.minTotal : 50;
    }
    const entered = (marks, item) => marks[item.id] !== undefined && marks[item.id] !== null && marks[item.id] !== '';

    /** Total, CLO and PLO results for one student's marks. */
    function evaluate(marks) {
      const scale = {};
      KIND_LIST.forEach(k => scale[k] = scaleOf(k));
      const get = i => entered(marks, i) ? +marks[i.id] : 0;
      const total = r9(allItems().reduce((a, i) => a + get(i) * scale[i.kind], 0));
      const clos = T.clos.map(c => {
        let weighted = 0;
        for (const k of [...new Set(c.items.map(i => i.kind))]) {
          const taken = c.items.filter(i => i.kind === k && entered(marks, i));
          const den = taken.reduce((a, i) => a + i.max, 0);
          const numr = taken.reduce((a, i) => a + get(i), 0);
          weighted += (den > 0 ? numr / den * 100 : 0) / 100 * kindWeight(c, k);
        }
        return { no: c.no, plo: String(c.plo || '').trim(), empty: c.items.length === 0, weighted: round0(weighted) };
      });
      const plos = {};
      for (const p of [...new Set(clos.map(c => c.plo).filter(Boolean))]) {
        const v = clos.filter(c => c.plo === p).map(c => c.weighted);
        plos[p] = round0(v.reduce((a, b) => a + b, 0) / v.length);
      }
      return { total, rounded: round0(total), clos, plos };
    }

    /** What still falls short for the chosen target. Empty array = passes. */
    function shortfalls(ev, target, th) {
      const out = [];
      const cloTh = th ?? T.cloThreshold;
      if (target === 'overall' || target === 'all') if (ev.rounded < (th ?? passMark())) out.push('overall');
      if (target === 'clo' || target === 'all') ev.clos.filter(c => !c.empty && c.weighted < cloTh).forEach(c => out.push('CLO ' + c.no));
      if (target === 'plo' || target === 'all') Object.entries(ev.plos).filter(([, v]) => v < cloTh).forEach(([p]) => out.push(p));
      return out;
    }

    /** Students and items an operation is limited to (roll/name, item, kind). Returns null after warning when the scope is invalid. */
    function scopeOf(op) {
      let students = ctx.r.students;
      if (op.roll || op.name) {
        const f = findStudent(op.roll, op.name);
        if (f.err) { warnScope(`Could not find the student: ${f.err}.`); return null; }
        students = [f.s];
      }
      let items = ctx.items.map(x => x.item);
      if (op.item) {
        const it = findItem(op.item);
        if (!it) { warnScope(`There is no item called "${op.item}".`); return null; }
        items = [it];
      } else if (op.kind) {
        const k = KIND_LIST.find(x => x.toLowerCase() === norm(op.kind));
        if (!k) { warnScope(`"${op.kind}" is not an assessment type. Use Quiz, Assignment, Project, Presentation, Mid or Final.`); return null; }
        items = items.filter(i => i.kind === k);
        if (!items.length) { warnScope(`This sheet has no ${k} items.`); return null; }
      }
      return { students, items };
    }
    let warnScope = () => {};

    function applyOps(ops) {
      const out = { added: 0, marks: 0, cleared: 0, removed: 0, updated: 0, boosted: 0, sorted: false, warnings: [], notes: [] };
      const warn = w => { if (!out.warnings.includes(w)) out.warnings.push(w); };
      warnScope = warn;
      const put = (s, item, v) => {
        if (s.marks[item.id] === v) return false;
        s.marks[item.id] = v; out.marks++; ctx.hl.add(s.cid + '|' + item.id);
        return true;
      };

      function setMark(s, itemName, value) {
        const item = findItem(itemName);
        if (!item) return warn(`There is no item called "${itemName}".`);
        if (value === null || value === undefined || !Number.isFinite(+value)) return warn(`${label(s)}: no valid mark for ${item.name}.`);
        const v = +value;
        if (v < 0 || v > item.max) return warn(`${label(s)}: ${item.name} ${num(v)} is outside 0 to ${num(item.max)}, so it was skipped.`);
        if (s.marks[item.id] === v) return;
        s.marks[item.id] = v; out.marks++;
        ctx.hl.add(s.cid + '|' + item.id);
      }

      function setFull(s, itemName) {
        const list = itemName ? [findItem(itemName)] : ctx.items.map(x => x.item);
        if (itemName && !list[0]) return warn(`There is no item called "${itemName}".`);
        for (const item of list) {
          if (s.marks[item.id] === item.max) continue;
          s.marks[item.id] = item.max; out.marks++;
          ctx.hl.add(s.cid + '|' + item.id);
        }
      }

      for (const op of ops) {
        switch (op.op) {
          case 'add_student': {
            const roll = String(op.roll ?? '').trim(), name = String(op.name ?? '').trim();
            if (!roll && !name) { warn('A student without a roll number or name was skipped.'); break; }
            let s = roll ? ctx.r.students.find(x => normRoll(x.roll) === normRoll(roll)) : null;
            if (s) warn(`${label(s)} (roll ${roll}) was already in the sheet, so they were not added twice.`);
            else {
              s = { id: '', cid: ctx.newCid(), roll, name, marks: {} };
              ctx.r.students.push(s); out.added++;
              ctx.hl.add(s.cid + '|roll'); ctx.hl.add(s.cid + '|name');
            }
            if (op.full_marks || op.fullMarks) setFull(s);
            for (const m of op.marks || []) setMark(s, m.item, m.mark);
            if (!name && out.added) warn(`No name was given for roll ${roll}. Type it into the Name cell.`);
            break;
          }
          case 'set_full_marks': {
            if (!op.roll && !op.name) {
              if (!ctx.r.students.length) warn('There are no students yet, so nobody got full marks.');
              for (const s of ctx.r.students) setFull(s, op.item);
              break;
            }
            const f = findStudent(op.roll, op.name);
            if (f.err) { warn(`Could not give full marks: ${f.err}.`); break; }
            setFull(f.s, op.item);
            break;
          }
          case 'update_student': {
            const f = findStudent(op.roll, op.name);
            if (f.err) { warn(`Could not update: ${f.err}.`); break; }
            const nr = op.newRoll ?? op.new_roll, nn = op.newName ?? op.new_name;
            if (nr != null && String(nr).trim() !== f.s.roll) { f.s.roll = String(nr).trim(); ctx.hl.add(f.s.cid + '|roll'); out.updated++; }
            if (nn != null && String(nn).trim() !== f.s.name) { f.s.name = String(nn).trim(); ctx.hl.add(f.s.cid + '|name'); out.updated++; }
            break;
          }
          case 'remove_student': {
            const f = findStudent(op.roll, op.name);
            if (f.err) { warn(`Could not remove: ${f.err}.`); break; }
            ctx.r.students.splice(ctx.r.students.indexOf(f.s), 1); out.removed++;
            break;
          }
          case 'set_mark': {
            const f = findStudent(op.roll, op.name);
            if (f.err) { warn(`Could not set a mark: ${f.err}.`); break; }
            setMark(f.s, op.item, op.mark);
            break;
          }
          case 'set_mark_all':
            if (!ctx.r.students.length) warn('There are no students yet, so nobody got that mark.');
            for (const s of ctx.r.students) setMark(s, op.item, op.mark);
            break;
          case 'fill_empty': {
            let targets = ctx.r.students;
            if (op.roll || op.name) {
              const f = findStudent(op.roll, op.name);
              if (f.err) { warn(`Could not fill: ${f.err}.`); break; }
              targets = [f.s];
            }
            const one = op.item ? findItem(op.item) : null;
            if (op.item && !one) { warn(`There is no item called "${op.item}".`); break; }
            const items = one ? [one] : ctx.items.map(x => x.item);
            if (!targets.length) warn('There are no students yet.');
            for (const s of targets) for (const item of items)
              if (s.marks[item.id] === undefined || s.marks[item.id] === null || s.marks[item.id] === '') setMark(s, item.name, op.mark);
            break;
          }
          case 'adjust_marks':
          case 'scale_marks': {
            const sc = scopeOf(op);
            if (!sc) break;
            const scaling = op.op === 'scale_marks';
            const val = scaling ? op.factor : op.amount;
            if (!finite(val) || (scaling && +val < 0)) { warn(scaling ? 'scale_marks needs a factor of 0 or more.' : 'adjust_marks needs an amount.'); break; }
            const pct = !scaling && op.unit === 'percent_of_max';
            let touched = 0;
            for (const s of sc.students) for (const item of sc.items) {
              if (!entered(s.marks, item)) continue;
              const cur = +s.marks[item.id];
              const raw = scaling ? cur * +val : pct ? cur + (+val) / 100 * item.max : cur + (+val);
              const next = Math.min(item.max, Math.max(0, r2(raw)));
              if (put(s, item, next)) touched++;
            }
            if (!touched) warn('No entered marks were affected: either nothing matched or the marks were already at the limit.');
            break;
          }
          case 'make_pass': {
            const target = ['overall', 'clo', 'plo', 'all'].includes(norm(op.target)) ? norm(op.target) : 'all';
            const th = finite(op.threshold) ? +op.threshold : null;
            const cap = finite(op.max_boost) && +op.max_boost > 0 ? Math.min(100, +op.max_boost) : 100;
            const sc = scopeOf(op);
            if (!sc) break;
            const named = !!(op.roll || op.name);
            let blank = 0, already = 0;
            for (const s of sc.students) {
              const before = evaluate(s.marks);
              if (!shortfalls(before, target, th).length) { already++; continue; }
              const raiseable = sc.items.filter(i => entered(s.marks, i));
              if (!raiseable.length) { blank++; if (named) warn(`${label(s)}: no marks are entered${op.item || op.kind ? ' in that part of the sheet' : ''}, so there is nothing to raise.`); continue; }
              const trial = p => {
                const m = { ...s.marks };
                for (const i of raiseable) m[i.id] = Math.min(i.max, Math.max(+m[i.id], Math.ceil(r9(+m[i.id] + p / 100 * i.max) * 2) / 2));
                return m;
              };
              let found = null;
              for (let p = 0.5; p <= cap + 1e-9; p += 0.5) {
                const m = trial(p);
                if (!shortfalls(evaluate(m), target, th).length) { found = { p, m }; break; }
              }
              if (!found) {
                const left = shortfalls(evaluate(trial(cap)), target, th);
                warn(cap < 100
                  ? `${label(s)} would need more than +${num(cap)}% on every assessment (still short: ${left.join(', ')}), so they were left unchanged.`
                  : `${label(s)} cannot reach it even with full marks in the assessments that have marks (still short: ${left.join(', ')}). Blank assessments count as 0.`);
                continue;
              }
              let changed = 0;
              for (const i of raiseable) if (put(s, i, found.m[i.id])) changed++;
              out.boosted++;
              const after = evaluate(s.marks);
              out.notes.push(`${label(s)}: +${num(found.p)}% of every assessment's maximum (${changed} marks). Total ${num(before.rounded)} → ${num(after.rounded)}.`);
            }
            if (!out.boosted && !out.warnings.length) warn(already === sc.students.length && already ? 'Everyone already meets the target, so nothing was changed.' : blank ? 'The students who fall short have no marks entered yet, so there is nothing to raise.' : 'Nothing needed changing.');
            else if (blank && !named) warn(`${plural(blank, 'student')} below the target ${blank === 1 ? 'has' : 'have'} no marks entered and ${blank === 1 ? 'was' : 'were'} skipped.`);
            break;
          }
          case 'remove_duplicates': {
            const seen = new Set();
            const keep = [];
            for (const s of ctx.r.students) {
              const k = normRoll(s.roll);
              if (k && seen.has(k)) { out.removed++; continue; }
              if (k) seen.add(k);
              keep.push(s);
            }
            if (!out.removed) warn('No repeated roll numbers were found.');
            else ctx.r.students.splice(0, ctx.r.students.length, ...keep);
            break;
          }
          case 'format_names': {
            const style = ['title', 'upper', 'lower'].includes(norm(op.style)) ? norm(op.style) : 'title';
            let targets = ctx.r.students;
            if (op.roll || op.name) {
              const f = findStudent(op.roll, op.name);
              if (f.err) { warn(`Could not format: ${f.err}.`); break; }
              targets = [f.s];
            }
            const fmt = n => style === 'upper' ? n.toUpperCase()
              : style === 'lower' ? n.toLowerCase()
              : n.toLowerCase().replace(/(^|[\s\-'])(\p{L})/gu, (m, a, b) => a + b.toUpperCase());
            for (const s of targets) {
              const next = fmt(String(s.name || ''));
              if (next !== s.name) { s.name = next; ctx.hl.add(s.cid + '|name'); out.updated++; }
            }
            if (!out.updated) warn('The names were already in that style.');
            break;
          }
          case 'clear_mark': {
            let targets = ctx.r.students;
            if (op.roll || op.name) {
              const f = findStudent(op.roll, op.name);
              if (f.err) { warn(`Could not clear: ${f.err}.`); break; }
              targets = [f.s];
            }
            const item = op.item ? findItem(op.item) : null;
            if (op.item && !item) { warn(`There is no item called "${op.item}".`); break; }
            for (const s of targets) {
              const ids = item ? [item.id] : Object.keys(s.marks);
              for (const id of ids) if (s.marks[id] !== undefined) { delete s.marks[id]; out.cleared++; }
            }
            break;
          }
          case 'sort_students': {
            const by = norm(op.sortBy ?? op.sort_by);
            if (!['roll', 'name', 'total'].includes(by)) { warn('Sorting needs "roll", "name" or "total".'); break; }
            const dir = norm(op.order) === 'desc' ? -1 : 1;
            const before = ctx.r.students.map(s => s.cid).join();
            const key = by === 'total' ? new Map(ctx.r.students.map(s => [s.cid, evaluate(s.marks).total])) : null;
            ctx.r.students.sort((a, b) => dir * (by === 'total'
              ? key.get(a.cid) - key.get(b.cid)
              : String(a[by]).localeCompare(String(b[by]), undefined, { numeric: true, sensitivity: 'base' })));
            if (before !== ctx.r.students.map(s => s.cid).join()) out.sorted = true;
            break;
          }
          default: warn(`Unknown action "${op.op}" was ignored.`);
        }
      }

      const bits = [];
      if (out.added) bits.push(`added ${plural(out.added, 'student')}`);
      if (out.updated) bits.push(`updated ${plural(out.updated, 'detail')}`);
      if (out.marks) bits.push(`set ${plural(out.marks, 'mark')}`);
      if (out.cleared) bits.push(`cleared ${plural(out.cleared, 'mark')}`);
      if (out.boosted) bits.push(`raised ${plural(out.boosted, 'student')} to pass`);
      if (out.removed) bits.push(`removed ${plural(out.removed, 'student')}`);
      if (out.sorted) bits.push('sorted the students');
      out.total = out.added + out.updated + out.marks + out.cleared + out.removed + (out.sorted ? 1 : 0);
      out.summary = bits.length ? bits[0][0].toUpperCase() + bits.join(', ').slice(1) : '';
      return out;
    }

    // ------------------------------------------------------------------ accept / undo
    const outcome = (entry, status) =>
      api.send('POST', `/api/ai/messages/${entry.msgId}/outcome`, { status, summary: entry.summary })
        .catch(e => console.warn('Could not record the outcome', e));

    function renderCard(entry) {
      const topUndoable = stack[stack.length - 1] === entry;
      const stateText = { pending: 'Waiting for your decision', accepted: 'Accepted', undone: 'Undone' }[entry.status];
      entry.card.className = 'change ' + entry.status;
      entry.card.innerHTML = `
        <div class="change-sum"><b>${esc(entry.summary)}</b><span class="state">${stateText}</span></div>
        ${entry.warnings.length ? `<ul class="change-warn">${entry.warnings.map(w => `<li>${esc(w)}</li>`).join('')}</ul>` : ''}
        ${entry.notes && entry.notes.length ? `<ul class="change-notes">${entry.notes.map(w => `<li>${esc(w)}</li>`).join('')}</ul>` : ''}
        ${detailsHtml(entry.ops)}
        ${entry.status !== 'undone' ? `<div class="change-actions">
          <button class="btn sm" type="button" data-chg="undo" ${topUndoable ? '' : 'disabled title="Undo the newer changes first"'}>Undo</button>
          ${entry.status === 'pending' ? '<button class="btn sm primary" type="button" data-chg="accept">Accept</button>' : ''}
        </div>` : ''}`;
    }
    const renderCards = () => stack.forEach(renderCard);

    /** Lets the teacher see exactly what the assistant sent, so a wrong result can be explained and reported. */
    const detailsHtml = ops => `<details class="change-raw"><summary>Show what the assistant sent</summary><pre>${esc(JSON.stringify(ops, null, 1))}</pre></details>`;

    async function accept(entry) {
      if (entry.status !== 'pending') return;
      entry.status = 'accepted';
      ctx.hold.pending = false;
      ctx.hl.clear();
      ctx.rerender();
      renderCards();
      try { await ctx.save(); }
      catch (e) { ui.error(e, 'Accepted, but not saved yet'); }
      entry.editsAt = ctx.editCount;
      outcome(entry, 'accepted');
    }

    async function undo(entry) {
      if (stack[stack.length - 1] !== entry || entry.status === 'undone') return;
      if (entry.status === 'accepted' && ctx.editCount !== entry.editsAt) {
        const ok = await ui.confirm('You edited the sheet by hand after this change. Undoing it also removes those edits.',
          { title: 'Undo the assistant\'s change?', confirmText: 'Undo anyway', danger: true });
        if (!ok) return;
      }
      const wasPending = entry.status === 'pending';
      ctx.restore(entry.snap);
      stack.pop();
      entry.status = 'undone';
      ctx.hold.pending = false;
      renderCard(entry);
      renderCards();
      try { await ctx.save(); }
      catch (e) { ui.error(e, 'Undone, but not saved yet'); ctx.markDirty(); }
      outcome(entry, 'undone');
      ui.toast('info', wasPending ? 'Change undone. The sheet is as it was.' : 'The change was undone.');
    }

    ctx.acceptPending = async () => { const e = stack[stack.length - 1]; if (e && e.status === 'pending') await accept(e); };
    ctx.undoPending = async () => { const e = stack[stack.length - 1]; if (e && e.status === 'pending') await undo(e); };

    const guide = $('ai-guide');
    guide.open = store.get(GUIDE_KEY, '0') === '1';
    guide.addEventListener('toggle', () => store.set(GUIDE_KEY, guide.open ? '1' : '0'));
    guide.addEventListener('click', e => {
      const t = e.target.closest('[data-try]');
      if (t) { input.value = t.dataset.try; input.focus(); guide.open = false; }
    });

    body.addEventListener('click', e => {
      const t = e.target.closest('[data-try]');
      if (t) { input.value = t.dataset.try; input.focus(); return; }
      const b = e.target.closest('[data-chg]');
      if (!b) return;
      const entry = stack.find(x => x.card === b.closest('.change')) || null;
      if (!entry) return;
      (b.dataset.chg === 'accept' ? accept : undo)(entry).catch(err => ui.error(err));
    });

    // ------------------------------------------------------------------ talking to the server
    function setBusy(v) {
      busy = v;
      $('ai-send').disabled = v;
      $('ai-mic').disabled = v;
      input.disabled = v;
    }

    async function send(text, atts, voice) {
      text = text.trim();
      if (busy) return;
      if (!text && !atts.length) { ui.toast('warning', 'Type a message or attach a file first.'); return; }

      // Carrying on with the conversation counts as accepting what is on screen.
      const prev = stack[stack.length - 1];
      if (prev && prev.status === 'pending') await accept(prev);

      addUser(text, atts, voice);
      setBusy(true);
      typing(true);
      try {
        const fd = new FormData();
        fd.append('resultId', ctx.id);
        fd.append('message', text);
        atts.forEach(f => fd.append('files', f, f.name));
        const res = await api.form('/api/ai/chat', fd);
        console.debug('Assistant operations', res.operations);
        typing(false);
        const el = addAssistant(res.reply, res.messageId);

        if (res.operations && res.operations.length) {
          const snap = ctx.snapshot();
          const out = applyOps(res.operations);
          if (out.total === 0) {
            if (out.warnings.length) {
              const card = document.createElement('div');
              card.className = 'change undone';
              card.innerHTML = `<div class="change-sum"><b>Nothing was changed</b></div><ul class="change-warn">${out.warnings.map(w => `<li>${esc(w)}</li>`).join('')}</ul>${detailsHtml(res.operations)}`;
              el.appendChild(card);
            }
            api.send('POST', `/api/ai/messages/${res.messageId}/outcome`, { status: 'undone', summary: 'No changes were applied' }).catch(() => {});
          } else {
            const card = document.createElement('div');
            el.appendChild(card);
            const entry = { snap, msgId: res.messageId, card, status: 'pending', summary: out.summary, warnings: out.warnings, notes: out.notes, ops: res.operations };
            stack.push(entry);
            ctx.hold.pending = true;
            ctx.rerender();
            ctx.markDirty();
            entry.editsAt = ctx.editCount;
            renderCards();
            const firstHl = document.querySelector('input.hl');
            if (firstHl) firstHl.scrollIntoView({ block: 'center', inline: 'center', behavior: 'smooth' });
          }
        }
        scrollDown();
      } catch (err) {
        typing(false);
        addProblem(err.message || 'The assistant could not answer.');
        ui.error(err, 'Assistant');
      } finally {
        setBusy(false);
        input.focus();
      }
    }

    $('ai-form').addEventListener('submit', e => {
      e.preventDefault();
      const text = input.value, atts = files;
      input.value = ''; files = []; renderFiles();
      send(text, atts, false);
    });
    input.addEventListener('keydown', e => {
      if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); $('ai-form').requestSubmit(); }
    });

    // ------------------------------------------------------------------ attachments
    function addFiles(list) {
      for (const f of list) {
        const ext = '.' + f.name.split('.').pop().toLowerCase();
        if (!FILE_EXT.includes(ext)) { ui.toast('warning', `"${f.name}" is not a supported file. Attach CSV, Excel (.xlsx), text, PDF or an image.`); continue; }
        if (files.reduce((a, x) => a + x.size, f.size) > MAX_UPLOAD) { ui.toast('warning', 'Attachments can be 10 MB in total. Send "' + f.name + '" separately.'); continue; }
        files.push(f);
      }
      renderFiles();
    }
    function renderFiles() {
      $('ai-files').innerHTML = files.map((f, i) =>
        `<span class="chip file">${esc(f.name)}<button type="button" data-rm="${i}" aria-label="Remove ${esc(f.name)}">×</button></span>`).join('');
    }
    $('ai-files').addEventListener('click', e => {
      const b = e.target.closest('[data-rm]');
      if (b) { files.splice(+b.dataset.rm, 1); renderFiles(); }
    });
    $('ai-file').onchange = e => { addFiles([...e.target.files]); e.target.value = ''; };
    panel.addEventListener('dragover', e => { e.preventDefault(); panel.classList.add('drop'); });
    panel.addEventListener('dragleave', () => panel.classList.remove('drop'));
    panel.addEventListener('drop', e => { e.preventDefault(); panel.classList.remove('drop'); addFiles([...e.dataTransfer.files]); });

    // ------------------------------------------------------------------ header buttons
    panel.addEventListener('click', async e => {
      const b = e.target.closest('[data-ai]');
      if (!b) return;
      switch (b.dataset.ai) {
        case 'min': setOpen(false); break;
        case 'attach': $('ai-file').click(); break;
        case 'mic': toggleMic(); break;
        case 'new':
          if (!await ui.confirm('The assistant will forget this conversation. The sheet itself is not changed.', { title: 'Start a new chat?', confirmText: 'Start new chat' })) break;
          try {
            await api.del('/api/ai/history/' + ctx.id);
            stack.length = 0;
            if (ctx.hold.pending) { ctx.hold.pending = false; ctx.hl.clear(); ctx.rerender(); ctx.markDirty(); }
            welcome();
          } catch (err) { ui.error(err, 'Could not clear the chat'); }
          break;
      }
    });

    // ------------------------------------------------------------------ voice
    const voice = $('ai-voice');
    const micBtn = $('ai-mic');

    function setMic(on) {
      micBtn.setAttribute('aria-pressed', on ? 'true' : 'false');
      micBtn.classList.toggle('rec', on);
      micBtn.querySelector('span').textContent = on ? 'Stop' : 'Speak';
    }

    function toggleMic() {
      if (listening) { listening.stop(); return; }
      if (busy) return;
      if (!navigator.mediaDevices || !window.isSecureContext) {
        ui.toast('error', 'The microphone only works on https:// or http://localhost. Open the app at its https address and try again.');
        return;
      }
      voice.hidden = false;
      const useBrowser = engine.value === 'browser' && SR;
      (useBrowser ? listenWithBrowser() : listenWithGemini()).catch(err => { stopUi(); ui.error(err, 'Microphone'); });
    }

    function stopUi() { listening = null; setMic(false); }

    const speechErrors = {
      'not-allowed': 'Microphone access is blocked. Click the lock icon in the address bar, allow the microphone for this site, then press Speak again.',
      'service-not-allowed': 'The browser\'s speech service is blocked. Allow the microphone for this site, or switch "Speech to text by" to Gemini in Voice settings.',
      'audio-capture': 'No microphone was found. Plug one in or pick a different input in your system settings.',
      'network': 'Browser speech recognition needs an internet connection. Check it, or switch "Speech to text by" to Gemini in Voice settings.',
      'language-not-supported': 'This browser cannot recognise that language. Pick another in Voice settings, or use Gemini.'
    };

    function liveCard(text, stopLabel) {
      voice.innerHTML = `<div class="ai-voice-in">
        <div class="vhead"><span class="rec-dot"></span><b>Listening…</b><span class="muted">Say roll number, name and marks. Press Stop when done.</span></div>
        <p class="vlive" id="vlive">${text ? esc(text) : '<span class="muted">Waiting for you to speak…</span>'}</p>
        <div class="vbtns"><button class="btn sm" type="button" data-v="cancel">Cancel</button><button class="btn sm primary" type="button" data-v="stop">${stopLabel}</button></div></div>`;
    }
    voice.addEventListener('click', e => {
      const b = e.target.closest('[data-v]');
      if (!b) return;
      if (b.dataset.v === 'stop' && listening) listening.stop();
      if (b.dataset.v === 'cancel') { if (listening) listening.cancel(); else closeVoice(); }
    });
    function closeVoice() { voice.hidden = true; voice.innerHTML = ''; }

    // Option 1: the browser's own speech recognition (free, live text, Chrome / Edge / Safari).
    async function listenWithBrowser() {
      const rec = new SR();
      rec.lang = lang.value; rec.continuous = true; rec.interimResults = true;
      let finalText = '', fatal = null, stopping = false, cancelled = false;
      liveCard('', 'Stop and review');
      setMic(true);
      rec.onresult = ev => {
        let interim = '';
        for (let i = ev.resultIndex; i < ev.results.length; i++) {
          const t = ev.results[i][0].transcript;
          if (ev.results[i].isFinal) finalText += t + ' '; else interim += t;
        }
        const live = document.getElementById('vlive');
        if (live) live.textContent = (finalText + interim).trim() || '…';
      };
      rec.onerror = ev => { if (ev.error !== 'no-speech' && ev.error !== 'aborted') fatal = ev.error; };
      rec.onend = () => {
        // Browsers end the session after a pause; keep going until the teacher presses Stop.
        if (!stopping && !fatal) { try { rec.start(); return; } catch { /* fall through */ } }
        stopUi();
        if (cancelled) return closeVoice();
        if (fatal) { closeVoice(); ui.toast('error', speechErrors[fatal] || `Speech recognition stopped (${fatal}). Try again, or use Gemini in Voice settings.`); return; }
        if (!finalText.trim()) { closeVoice(); ui.toast('info', 'Nothing was heard. Check that the right microphone is selected and try again.'); return; }
        processVoice(finalText.trim());
      };
      listening = { stop() { stopping = true; rec.stop(); }, cancel() { stopping = true; cancelled = true; rec.abort(); } };
      try { rec.start(); } catch (err) { stopUi(); closeVoice(); throw err; }
    }

    // Option 2: record audio and let Gemini transcribe it (works in every browser with a microphone).
    async function listenWithGemini() {
      let stream;
      try { stream = await navigator.mediaDevices.getUserMedia({ audio: true }); }
      catch (err) {
        closeVoice();
        throw new Error(err && err.name === 'NotFoundError'
          ? speechErrors['audio-capture']
          : speechErrors['not-allowed']);
      }
      const rec = new MediaRecorder(stream);
      const chunks = [];
      let cancelled = false;
      liveCard('', 'Stop and review');
      const live = document.getElementById('vlive');
      if (live) live.innerHTML = '<span class="muted">Recording… Gemini will write it out when you press Stop.</span>';
      setMic(true);
      rec.ondataavailable = ev => { if (ev.data.size) chunks.push(ev.data); };
      rec.onstop = async () => {
        stream.getTracks().forEach(t => t.stop());
        stopUi();
        if (cancelled) return closeVoice();
        voice.innerHTML = '<div class="ai-voice-in"><p class="vlive"><span class="dots"><i></i><i></i><i></i></span> Transcribing…</p></div>';
        try {
          const fd = new FormData();
          const blob = new Blob(chunks, { type: rec.mimeType || 'audio/webm' });
          fd.append('audio', blob, 'speech.webm');
          fd.append('language', lang.value);
          const res = await api.form('/api/ai/transcribe', fd);
          processVoice(res.text);
        } catch (err) { closeVoice(); ui.error(err, 'Could not transcribe the recording'); }
      };
      listening = { stop() { rec.stop(); }, cancel() { cancelled = true; rec.stop(); } };
      rec.start();
    }

    // Step 2 and 3: Gemini tidies the transcript, the teacher checks and edits it.
    async function processVoice(raw) {
      voice.hidden = false;
      voice.innerHTML = '<div class="ai-voice-in"><p class="vlive"><span class="dots"><i></i><i></i><i></i></span> Tidying up what I heard…</p></div>';
      let text = raw, note = '';
      try {
        const res = await api.send('POST', '/api/ai/clean', { resultId: ctx.id, text: raw });
        text = res.text;
      } catch (err) {
        note = `Could not tidy it up (${err.message}) You can still edit your original words and send them.`;
      }
      voice.innerHTML = `<div class="ai-voice-in">
        <div class="vhead"><b>Check what I heard</b><span class="muted">Edit anything that is wrong, then send it.</span></div>
        ${note ? `<p class="vnote" role="alert">${esc(note)}</p>` : ''}
        <textarea id="vtext" rows="5" aria-label="Transcript to confirm">${esc(text)}</textarea>
        <div class="vbtns">
          <button class="btn sm ghost" type="button" data-vc="discard">Discard</button>
          ${text !== raw ? '<button class="btn sm ghost" type="button" data-vc="raw">Use my original words</button>' : ''}
          <button class="btn sm primary" type="button" data-vc="send">Send to assistant</button>
        </div></div>`;
      const ta = document.getElementById('vtext');
      ta.focus();
      voice.onclick = e => {
        const b = e.target.closest('[data-vc]');
        if (!b) return;
        if (b.dataset.vc === 'discard') { closeVoice(); voice.onclick = null; }
        if (b.dataset.vc === 'raw') ta.value = raw;
        if (b.dataset.vc === 'send') {
          const confirmed = ta.value.trim();
          if (!confirmed) { ui.toast('warning', 'The text is empty. Type what you want to say, or discard.'); return; }
          closeVoice(); voice.onclick = null;
          send(confirmed, [], true);
        }
      };
    }

    // ------------------------------------------------------------------ start
    welcome();
    api.get('/api/ai/status').then(s => {
      if (s.configured) return;
      const b = $('ai-banner');
      b.hidden = false;
      b.innerHTML = '<b>Not set up yet.</b> Add a free Gemini API key as <code>Gemini:ApiKey</code> and restart the app (README, step 3). Until then the assistant cannot answer.';
    }).catch(() => {});

    api.get('/api/ai/history/' + ctx.id).then(list => {
      if (!list.length) return;
      body.innerHTML = '';
      for (const m of list) {
        if (m.role === 'user') addUser(m.text, [], false);
        else {
          const el = addAssistant(m.text, m.id);
          if (m.changeSummary && m.changeStatus) {
            const state = { accepted: 'Accepted', undone: 'Undone' }[m.changeStatus] || 'Not applied';
            const c = document.createElement('div');
            c.className = 'change ' + (m.changeStatus === 'accepted' ? 'accepted' : 'undone');
            c.innerHTML = `<div class="change-sum"><b>${esc(m.changeSummary)}</b><span class="state">${state}</span></div>`;
            el.appendChild(c);
          }
        }
      }
      scrollDown();
    }).catch(err => ui.toast('warning', 'Could not load the earlier conversation: ' + err.message));
  }

  if (window.SheetCtx) init();
  else document.addEventListener('sheet:ready', init, { once: true });
})();
