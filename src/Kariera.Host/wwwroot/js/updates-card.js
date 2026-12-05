import { api } from './api.js';
import { t } from './i18n.js';
import { h, clear, btn, check, notice, section, run } from './ui.js';

/** The "Aktualizacje" card of the settings screen. The installer is started only after the confirmation box is ticked and the button is pressed. */
export async function updatesSection(ctx) {
  const status = await api.get('/updates/status');
  const body = h('div', { 'aria-live': 'polite' });
  const card = section(t('updates.title'), h('p', { class: 'muted' }, t('updates.explain')),
    h('p', null, t('updates.current', { version: status.installedVersion })), body);

  const show = (s) => {
    clear(body);
    if (!s.enabled) { body.append(notice('info', t('updates.disabled'))); return; }
    body.append(stateNotice(s));
    if (s.state === 'available') body.append(installBlock(s));
    body.append(btn(t('updates.check'), (e) => run(e.currentTarget, async () => show(await api.post('/updates/check'))), 'secondary'));
  };

  const installBlock = (s) => {
    const sure = check({ label: t('updates.confirm') });
    const out = h('div', { 'aria-live': 'polite' });
    const go = btn(t('updates.install'), () => run(go, async () => {
      await api.post('/updates/install', { confirm: sure.input.checked });
      clear(out);
      out.append(notice('ok', t('updates.started')));
      go.remove(); // one launch per confirmation
      sure.el.remove();
    }), 'primary');
    go.disabled = true;
    sure.input.addEventListener('change', () => { go.disabled = !sure.input.checked; });
    return h('div', null,
      s.notes ? h('div', null, h('h3', null, t('updates.notes')), h('p', null, s.notes)) : null,
      s.size ? h('p', { class: 'muted' }, t('updates.size', { size: (s.size / 1048576).toFixed(1) })) : null,
      sure.el, go, out);
  };

  show(status);
  return card;
}

function stateNotice(s) {
  switch (s.state) {
    case 'available': return notice('ok', t('updates.available', { version: s.latestVersion }));
    case 'intermediateRequired': return notice('warn', t('updates.intermediate', { version: s.latestVersion }));
    case 'upToDate': return notice('ok', t('updates.upToDate'));
    case 'rejected': return notice('error', t('updates.rejected'));
    case 'failed': return notice('warn', t('updates.failed'));
    default: return notice('info', t('updates.notChecked'));
  }
}
