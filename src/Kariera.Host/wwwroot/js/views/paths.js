import { api } from '../api.js';
import { t } from '../i18n.js';
import { h, btn, notice, section, title, run, quote, badge, scoreBar } from '../ui.js';

export async function render(container, ctx) {
  const directions = await api.get('/directions');
  container.append(title(t('paths.title')), h('p', { class: 'lead' }, t('paths.lead')), notice('info', t('paths.choiceIsYours')));

  container.append(h('ul', { class: 'plain-list' }, directions.map((d) => h('li', null, direction(d, ctx)))));

  const refresh = btn(t('paths.refresh'), () => run(refresh, async () => {
    await api.post('/directions/refresh');
    await ctx.refreshCredits();
    ctx.navigate('#/paths');
  }), 'secondary');
  container.append(h('p', { class: 'muted' }, t('paths.refreshNote')), refresh);
}

function direction(d, ctx) {
  const choose = btn(d.chosen ? t('paths.chosen') : t('paths.choose'), () => run(choose, async () => { await api.post(`/directions/${encodeURIComponent(d.id)}/choose`); ctx.navigate('#/paths'); }), d.chosen ? 'primary' : 'secondary');
  choose.setAttribute('aria-pressed', String(d.chosen));
  return h('article', { class: 'card direction', 'aria-labelledby': `dir-${d.id}` },
    h('h2', { id: `dir-${d.id}` }, d.title, d.chosen ? [' ', badge('ok', t('paths.chosenBadge'))] : null),
    h('p', null, t('paths.fit', { fit: d.fit }), ' ', scoreBar(d.fit)),
    d.explanation ? h('p', null, d.explanation) : null,
    h('h3', null, t('paths.evidenceTitle')),
    h('ul', { class: 'plain-list' }, d.evidence.map((e) => h('li', null, quote(e.quote, t('offer.fact', { id: e.factId }))))),
    h('h3', null, t('paths.gapsTitle')),
    d.gaps.length ? h('ul', null, d.gaps.map((g) => h('li', null, g))) : h('p', null, t('paths.noGaps')),
    d.demandNote ? h('p', null, h('strong', null, t('paths.demandTitle')), ' ', d.demandNote, ' ', h('span', { class: 'muted' }, t('paths.source', { source: d.demandSource }))) : null,
    d.trainings.length ? [h('h3', null, t('paths.trainingsTitle')), h('ul', null, d.trainings.map((x) => h('li', null, x.title, x.provider ? ` (${x.provider})` : '', ' ', h('span', { class: 'muted' }, t('paths.source', { source: x.source })))))] : null,
    d.supportNote ? h('p', null, h('strong', null, t('paths.supportTitle')), ' ', d.supportNote, ' ', h('span', { class: 'muted' }, t('paths.source', { source: d.supportSource }))) : null,
    h('div', { class: 'actions' }, choose));
}
