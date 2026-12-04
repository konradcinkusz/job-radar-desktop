import { api } from '../api.js';
import { t, td } from '../i18n.js';
import { h, clear, btn, field, check, notice, section, title, run, money, fmtDate, readFileText, badge } from '../ui.js';

const CONTRACTS = ['uop', 'uz', 'uod', 'b2b'];

export async function render(container, ctx) {
  const [lic, consent, criteria, portals, challenge] = await Promise.all([
    api.get('/license'), api.get('/consent'), api.get('/settings/criteria'), api.get('/search/portals'), api.get('/wipe/challenge'),
  ]);
  container.append(title(t('settings.title')),
    accountSection(lic), consentSection(consent, ctx), criteriaSection(criteria), portalsSection(portals), dataSection(ctx), wipeSection(challenge.phrase));
}

function accountSection(lic) {
  const c = lic.credits;
  return section(t('settings.accountTitle'),
    h('dl', null,
      h('dt', null, t('settings.licenseId')), h('dd', null, lic.licenseId ?? t('settings.none')),
      h('dt', null, t('settings.expires')), h('dd', null, lic.expires ? fmtDate(lic.expires) : t('settings.none')),
      h('dt', null, t('settings.credits')), h('dd', null, t('credits.remaining', { amount: money(c.remainingGrosze), included: money(c.includedGrosze) }))),
    h('meter', { min: '0', max: String(c.includedGrosze), value: String(c.remainingGrosze), 'aria-label': t('settings.creditsMeter') }),
    h('p', { class: 'muted' }, t('settings.creditsExplain')));
}

function consentSection(consent, ctx) {
  const sw = check({
    label: t('settings.consentSwitch'), checked: consent.aiProcessing, asSwitch: true,
    onchange: () => run(sw.input, async () => { await api.put('/consent', { aiProcessing: sw.input.checked }); ctx.navigate('#/settings'); }),
  });
  return section(t('settings.consentTitle'), h('p', null, t('settings.consentExplain')), sw.el,
    consent.aiProcessing ? null : notice('warn', t('settings.consentOff')));
}

function criteriaSection(c) {
  const keywords = field({ label: t('criteria.keywords'), hint: t('criteria.listHint'), value: c.keywords.join(', ') });
  const exclude = field({ label: t('criteria.exclude'), hint: t('criteria.listHint'), value: c.excludeKeywords.join(', ') });
  const region = field({ label: t('criteria.region'), value: c.region ?? '' });
  const city = field({ label: t('criteria.city'), value: c.city ?? '' });
  const remote = check({ label: t('criteria.remote'), checked: c.remoteOk });
  const contracts = CONTRACTS.map((k) => ({ k, box: check({ label: td('contract', k), checked: c.contractTypes.includes(k) }) }));
  const salary = field({ label: t('criteria.minSalary'), type: 'number', min: 0, value: c.minMonthlyGross ?? '' });
  const threshold = field({ label: t('criteria.threshold'), hint: t('criteria.thresholdHint'), type: 'number', min: 0, max: 100, value: c.threshold });
  const saved = h('span', { class: 'muted', 'aria-live': 'polite' });
  const list = (s) => s.split(',').map((x) => x.trim()).filter(Boolean);
  const save = btn(t('criteria.save'), () => run(save, async () => {
    await api.put('/settings/criteria', {
      keywords: list(keywords.input.value), excludeKeywords: list(exclude.input.value), region: region.input.value || null, city: city.input.value || null,
      remoteOk: remote.input.checked, contractTypes: contracts.filter((x) => x.box.input.checked).map((x) => x.k),
      minMonthlyGross: salary.input.value === '' ? null : Number(salary.input.value), threshold: Number(threshold.input.value),
    });
    clear(saved);
    saved.append(t('criteria.saved'));
  }), 'primary');
  return section(t('criteria.title'), h('p', { class: 'muted' }, t('criteria.explain')), keywords.el, exclude.el, region.el, city.el, remote.el,
    h('fieldset', null, h('legend', null, t('criteria.contracts')), contracts.map((x) => x.box.el)), salary.el, threshold.el,
    h('div', { class: 'actions' }, save, saved));
}

function portalsSection(portals) {
  return section(t('portals.title'), h('p', { class: 'muted' }, t('portals.explain')),
    h('ul', { class: 'plain-list' }, portals.map((p) => {
      const sw = check({
        label: p.name, checked: p.enabled, asSwitch: true, disabled: p.disabledByVendor,
        onchange: () => run(sw.input, async () => {
          try { await api.put(`/search/portals/${encodeURIComponent(p.id)}`, { enabled: sw.input.checked }); } catch (e) { sw.input.checked = !sw.input.checked; throw e; }
        }),
      });
      return h('li', { class: 'card portal' }, sw.el,
        h('p', { class: 'muted' }, td('legal', p.legalStatus), ' ', p.disabledByVendor ? badge('bad', t('portals.vendorOff')) : null),
        p.legalStatus === 'browserLocal' ? h('p', { class: 'muted' }, t('portals.terms')) : null);
    })));
}

function dataSection(ctx) {
  const file = field({ label: t('data.importLabel'), hint: t('data.importHint'), type: 'file', accept: '.json,application/json' });
  const out = h('div', { 'aria-live': 'polite' });
  const imp = btn(t('data.import'), () => {
    const f = file.input.files[0];
    if (!f) { clear(out); out.append(notice('error', t('data.pickFile'))); return; }
    run(imp, async () => {
      const text = await readFileText(f);
      const res = await fetch('/api/settings/import', { method: 'POST', headers: { 'X-Kariera-Request': '1', 'Content-Type': 'application/octet-stream' }, body: text, credentials: 'same-origin' });
      clear(out);
      out.append(res.ok ? notice('ok', t('data.imported')) : notice('error', t('data.importFailed')));
      if (res.ok) await ctx.refreshCredits();
    });
  }, 'secondary');
  return section(t('data.title'), h('p', { class: 'muted' }, t('data.explain')),
    h('p', null, h('a', { class: 'btn secondary', href: '/api/settings/export', download: '' }, t('data.export'))), file.el, imp, out);
}

function wipeSection(phrase) {
  const input = field({ label: t('wipe.label', { phrase }), hint: t('wipe.hint') });
  const go = btn(t('wipe.button'), () => run(go, async () => {
    await api.post('/wipe', { confirmation: input.input.value });
    location.hash = '';
    location.reload();
  }), 'danger');
  go.disabled = true;
  input.input.addEventListener('input', () => { go.disabled = input.input.value.trim() !== phrase; });
  return h('section', { class: 'card danger-zone', 'aria-labelledby': 'wipe-h' }, h('h2', { id: 'wipe-h' }, t('wipe.title')),
    h('p', null, t('wipe.explain')), input.el, go);
}
