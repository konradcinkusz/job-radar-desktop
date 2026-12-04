import { api } from '../api.js';
import { t, td } from '../i18n.js';
import { h, btn, link, notice, badge, section, title, run, scoreBar, fmtDate, loading, clear } from '../ui.js';

export async function render(container, ctx) {
  const [offers, reminders, pending] = await Promise.all([
    api.get('/offers?view=today'), api.get('/applications/reminders'), api.get('/facts?status=proposed'),
  ]);
  const cards = await Promise.all(offers.slice(0, 5).map(offerCard));
  const searchOut = h('div', { 'aria-live': 'polite' });
  const search = btn(t('today.search'), () => run(search, async () => {
    clear(searchOut);
    searchOut.append(loading());
    const r = await api.post('/search/run');
    await ctx.refreshCredits();
    clear(searchOut);
    searchOut.append(notice('info', t('today.searchResult', { portals: r.portalsSearched, found: r.offersFound, fresh: r.newOffers })),
      r.stopped.map((s) => notice('warn', t('today.searchStopped', { portal: s.portalId, reason: td('stopReason', s.reason) }))));
    if (r.newOffers > 0) ctx.navigate('#/today');
  }), 'primary');

  container.append(title(t('today.title')));

  const todo = [];
  if (pending.length > 0) todo.push(h('li', null, t('today.pendingFacts', { count: pending.length }), ' ', link(t('today.checkFacts'), '#/cv/facts')));
  for (const a of reminders) todo.push(h('li', null, t('today.reminder', { title: a.offerTitle, date: fmtDate(a.remindOn) }), ' ', link(t('today.openApplications'), '#/applications')));
  container.append(section(t('today.todoTitle'),
    todo.length ? h('ul', { class: 'big-list' }, todo) : h('p', null, t('today.todoEmpty'))));

  container.append(section(t('today.offersTitle'),
    h('p', { class: 'muted' }, t('today.offersExplain')),
    offers.length === 0 ? h('p', null, t('today.offersEmpty')) : h('ul', { class: 'plain-list' }, cards),
    offers.length > 0 ? link(t('today.allOffers'), '#/offers') : null,
    h('div', { class: 'actions' }, search), searchOut));
}

async function offerCard(o) {
  const detail = await api.get(`/offers/${encodeURIComponent(o.id)}`);
  return h('li', { class: 'card offer' },
    h('h3', null, h('a', { href: `#/offers/${encodeURIComponent(o.id)}` }, o.title)),
    h('p', { class: 'muted' }, [o.company, o.location, o.salary].filter(Boolean).join(' · ')),
    h('p', null, t('offer.score', { score: o.score }), ' ', scoreBar(o.score)),
    detail.why ? h('p', null, h('strong', null, t('offer.why')), ' ', detail.why) : null,
    o.warningCount > 0 ? badge('warn', t('offer.warnings', { count: o.warningCount })) : null);
}
