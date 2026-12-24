'use strict';

// Ask in a dialog before deleting, and ask for a name before starting a result sheet.
document.addEventListener('submit', async function (e) {
  const form = e.target;
  const wantsConfirm = form.dataset.confirm;
  const wantsName = form.hasAttribute('data-use');
  if (!wantsConfirm && !wantsName) return;
  if (form.dataset.ok === '1') return;
  e.preventDefault();

  if (wantsConfirm) {
    const ok = await ui.confirm(form.dataset.confirm, {
      title: form.dataset.confirmTitle || 'Are you sure?',
      confirmText: form.dataset.confirmButton || 'Delete',
      danger: true
    });
    if (!ok) return;
  }
  if (wantsName) {
    const input = form.querySelector('input[name="title"]');
    const title = await ui.prompt('For example: BSCS 4B, Spring 2026', input.value,
      { title: 'Name this result sheet', confirmText: 'Create sheet' });
    if (title === null) return;
    if (!title.trim()) { ui.toast('warning', 'Give the sheet a name so you can find it later.'); return; }
    input.value = title.trim();
  }
  form.dataset.ok = '1';
  form.submit();
});
