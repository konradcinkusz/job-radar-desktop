import { api } from '../api.js';
import { t, td } from '../i18n.js';
import { h, btn, link, field, notice, badge, section, title, run, scoreBar, safeUrl, fmtDate } from '../ui.js';

const VIEWS = ['today', 'all', 'dismissed'];

export async function render(container, ctx) {
  if (ctx.args[0]) return renderDetail(container, ctx, ctx.args[0]);
  const view = VIEWS.includes(ctx.args[0]) ? ctx.args[0] : (sessionStorageGet('offersView') || 'today');
  const offers = await api.get(`/offers?view=${view}`);
  container.append(title(t('offers.title')));

  const tabs = h('div', { class: 'segmented', role: 'group', 'aria-label': t('offers.viewLabel') }, VIEWS.map((v) => {
    const b = btn(td('offerView', v), () => { sessionStorageSet('offersView', v); ctx.navigate('#/offers'); }, 'secondary');
    b.setAttribute('aria-pressed', String(v === view));
    return b;
  }));
  container.append(tabs);

  container.append(offers.length === 0
    ? notice('info', t('offers.empty'))
    : h('ul', { class: 'plain-list' }, offers.map((o) => h('li', { class: 'card offer' },
      h('h2', null, h('a', { href: `#/offers/${encodeURIComponent(o.id)}` }, o.title)),
      h('p', { class: 'muted' }, [o.company, o.location, o.salary].filter(Boolean).join(' · ')),
      h('p', null, t('offer.score', { score: o.score }), ' ', scoreBar(o.score)),
      h('p', { class: 'muted' }, t('offer.source', { source: o.source, date: fmtDate(o.firstSeen) })),
      o.warningCount > 0 ? badge('warn', t('offer.warnings', { count: o.warningCount })) : null))));

  container.append(importForm(ctx));
}

function importForm(ctx) {
  const text = field({ label: t('offers.import.textLabel'), hint: t('offers.import.textHint'), rows: 8 });
  const url = field({ label: t('offers.import.urlLabel'), type: 'url' });
  const add = btn(t('offers.import.add'), () => run(add, async () => {
    const offer = await api.post('/offers/import', { text: text.input.value, url: url.input.value || null });
    await ctx.refreshCredits();
    ctx.navigate(`#/offers/${encodeURIComponent(offer.summary.id)}`);
  }), 'primary');
  return h('details', { class: 'card' }, h('summary', null, t('offers.import.summary')), h('p', { class: 'muted' }, t('offers.import.explain')), text.el, url.el, add);
}

async function renderDetail(container, ctx, id) {
  const o = await api.get(`/offers/${encodeURIComponent(id)}`);
  const s = o.summary;
  container.append(link(t('offers.back'), '#/offers', 'secondary'), title(s.title),
    h('p', { class: 'muted' }, [s.company, s.location, s.salary].filter(Boolean).join(' · ')));

  if (o.warnings.length > 0) {
    container.append(h('section', { class: 'notice warn', 'aria-labelledby': 'warn-h' },
      h('h2', { id: 'warn-h' }, t('offer.warningsTitle')),
      h('ul', { class: 'big-list' }, o.warnings.map((w) => h('li', null,
        h('strong', null, td('warning', w.code)), ': ', w.detail,
        w.provision ? h('span', { class: 'muted' }, ' ', t('offer.provision', { text: w.provision })) : null)))));
  }

  container.append(section(t('offer.evaluationTitle'),
    h('p', { class: 'lead' }, t('offer.score', { score: s.score }), ' ', scoreBar(s.score)),
    h('p', { class: 'muted' }, t('offer.aboutOffer')),
    o.why ? h('p', null, o.why) : null,
    h('p', { class: 'muted' }, t('offer.confidence', { percent: Math.round(o.confidence * 100) }))));

  if (o.requirements.length > 0) container.append(section(t('offer.requirementsTitle'), requirementsTable(o.requirements)));

  const url = o.url ? safeUrl(o.url) : null;
  container.append(h('details', { class: 'card' }, h('summary', null, t('offer.descriptionTitle')),
    h('p', { class: 'muted' }, t('offer.descriptionNote')),
    h('p', { class: 'pre' }, o.description),
    url ? h('p', null, h('a', { href: url, target: '_blank', rel: 'noopener noreferrer' }, t('offer.openOriginal'))) : null));

  const apply = btn(t('offer.addApplication'), () => run(apply, async () => {
    await api.post('/applications', { offerId: s.id, status: 'planned', note: null, remindOn: null });
    ctx.navigate('#/applications');
  }), 'primary');
  const doc = btn(t('offer.makeCv'), () => run(doc, async () => {
    const d = await api.post('/documents', { kind: 'cv', templateId: 'classic', directionId: null, offerId: s.id });
    await ctx.refreshCredits();
    ctx.navigate(`#/cv/doc/${encodeURIComponent(d.summary.id)}`);
  }), 'secondary');
  const dismiss = btn(t('offer.dismiss'), () => run(dismiss, async () => { await api.post(`/offers/${encodeURIComponent(s.id)}/dismiss`); ctx.navigate('#/offers'); }), 'danger');
  container.append(h('div', { class: 'actions' }, apply, doc, link(t('offer.prepare'), `#/interview/${encodeURIComponent(s.id)}`), dismiss));
}

function requirementsTable(requirements) {
  const stateKind = { met: 'ok', missing: 'bad', unknown: 'warn' };
  const head = [t('offer.col.requirement'), t('offer.col.evidence'), t('offer.col.gap')].map((x) => h('th', { scope: 'col' }, x));
  const rows = requirements.map((r) => {
    const evidence = r.quote
      ? h('blockquote', { class: 'quote' }, h('p', null, r.quote), h('footer', null, t('offer.fact', { id: r.factId })))
      : h('span', { class: 'muted' }, t('offer.noEvidence'));
    return h('tr', null,
      h('td', null, h('p', null, r.requirement), badge(stateKind[r.state] ?? 'warn', td('matchState', r.state))),
      h('td', null, evidence),
      h('td', null, r.gap ?? ''));
  });
  return h('div', { class: 'table-wrap' }, h('table', null,
    h('caption', { class: 'sr-only' }, t('offer.requirementsCaption')),
    h('thead', null, h('tr', null, head)),
    h('tbody', null, rows)));
}

function sessionStorageGet(key) {
  try { return sessionStorage.getItem(key); } catch { return null; }
}

function sessionStorageSet(key, value) {
  try { sessionStorage.setItem(key, value); } catch { /* storage may be blocked; the view then resets to the default */ }
}
