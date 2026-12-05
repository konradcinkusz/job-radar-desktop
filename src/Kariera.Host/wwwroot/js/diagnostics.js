import { api } from './api.js';
import { t } from './i18n.js';
import { h, clear, btn, check, notice, section, run } from './ui.js';

// The support pack card of Ustawienia. The list of files comes first; saving is possible only after the user has seen it, and the file stays on the computer.
export function diagnosticsSection() {
  const out = h('div', { 'aria-live': 'polite' });
  const list = h('div');
  const proxy = check({ label: t('diagnostics.checkProxy'), checked: true });
  const save = btn(t('diagnostics.save'), () => run(save, async () => {
    const res = await fetch('/api/diagnostics/export', {
      method: 'POST', headers: { 'X-Kariera-Request': '1', 'Content-Type': 'application/json' },
      body: JSON.stringify({ checkProxy: proxy.input.checked }), credentials: 'same-origin',
    });
    clear(out);
    if (!res.ok) { out.append(notice('error', t('diagnostics.saveFailed'))); return; }
    const url = URL.createObjectURL(await res.blob());
    const a = h('a', { href: url, download: fileName(res) });
    document.body.append(a);
    a.click();
    a.remove();
    URL.revokeObjectURL(url);
    out.append(notice('ok', t('diagnostics.saved')));
  }), 'primary');
  save.disabled = true;
  const preview = btn(t('diagnostics.preview'), () => run(preview, async () => {
    const p = await api.get('/diagnostics/preview');
    clear(out);
    clear(list);
    list.append(
      h('p', null, t('diagnostics.included')),
      h('ul', { class: 'plain-list' }, p.items.map((i) => h('li', null,
        h('details', null,
          h('summary', null, itemLabel(i.id), ' (', i.fileName, ')'),
          h('pre', { class: 'muted', tabindex: '0' }, i.content.trim() === '' ? t('diagnostics.empty') : i.content))))),
      h('p', { class: 'muted' }, t('diagnostics.size', { kb: Math.max(1, Math.round(p.zipBytes / 1024)) })));
    save.disabled = false;
  }), 'secondary');
  const del = btn(t('diagnostics.deleteLogs'), () => run(del, async () => {
    await api.del('/diagnostics/logs');
    clear(out);
    out.append(notice('ok', t('diagnostics.logsDeleted')));
  }), 'secondary');
  return section(t('diagnostics.title'), h('p', null, t('diagnostics.explain')), h('p', { class: 'muted' }, t('diagnostics.sendYourself')),
    preview, list, proxy.el, save, h('p', { class: 'muted' }, t('diagnostics.logsExplain')), del, out);
}

function fileName(res) {
  const m = /filename="?([^";]+)"?/.exec(res.headers.get('Content-Disposition') ?? '');
  return m ? m[1] : 'kariera-diagnostics.zip';
}

// Literal keys, so the key scan of the tests can see every text.
function itemLabel(id) {
  return {
    manifest: t('diagnostics.item.manifest'),
    environment: t('diagnostics.item.environment'),
    config: t('diagnostics.item.config'),
    health: t('diagnostics.item.health'),
    credits: t('diagnostics.item.credits'),
    counts: t('diagnostics.item.counts'),
    portals: t('diagnostics.item.portals'),
    log: t('diagnostics.item.log'),
  }[id] ?? id;
}
