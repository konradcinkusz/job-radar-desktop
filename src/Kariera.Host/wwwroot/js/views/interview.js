import { api } from '../api.js';
import { t } from '../i18n.js';
import { h, btn, link, field, notice, section, title, run, quote, clear } from '../ui.js';

export async function render(container, ctx) {
  const offers = await api.get('/offers?view=all');
  container.append(title(t('prep.title')), h('p', { class: 'lead' }, t('prep.lead')), notice('info', t('prep.noScore')));
  if (offers.length === 0) { container.append(notice('info', t('prep.noOffers'))); return; }
  const chosen = ctx.args[0] && offers.some((o) => o.id === ctx.args[0]) ? ctx.args[0] : offers[0].id;
  const select = field({ label: t('prep.offer'), options: offers.map((o) => ({ value: o.id, label: o.title })), value: chosen });
  select.input.addEventListener('change', () => ctx.navigate(`#/interview/${encodeURIComponent(select.input.value)}`));
  container.append(select.el);
  const prep = await api.get(`/prep/${encodeURIComponent(chosen)}`);

  const cov = prep.coverage;
  container.append(section(t('prep.coverageTitle'),
    h('p', { class: 'lead' }, t('prep.coverage', { covered: cov.covered, total: cov.requirementsTotal })),
    h('progress', { max: cov.requirementsTotal || 1, value: cov.covered, 'aria-label': t('prep.coverageLabel') }),
    cov.uncovered.length ? [h('p', null, t('prep.uncovered')), h('ul', null, cov.uncovered.map((u) => h('li', null, u))), link(t('prep.addFacts'), '#/cv', 'secondary')] : h('p', null, t('prep.allCovered'))));

  container.append(h('ul', { class: 'plain-list' }, prep.questions.map((q) => h('li', null, question(q, chosen, ctx)))));
}

function question(q, offerId, ctx) {
  const answer = field({ label: t('prep.yourAnswer'), rows: 4, value: q.userAnswer ?? '' });
  const saved = h('span', { class: 'muted', 'aria-live': 'polite' });
  const save = btn(t('prep.save'), () => run(save, async () => {
    await api.put(`/prep/${encodeURIComponent(offerId)}/answers/${encodeURIComponent(q.id)}`, { answer: answer.input.value });
    clear(saved);
    saved.append(t('prep.saved'));
  }), 'secondary');
  return h('article', { class: 'card', 'aria-label': q.question },
    h('h2', null, q.question),
    h('p', { class: 'muted' }, t('prep.requirement', { text: q.requirement })),
    q.suggestedAnswer
      ? h('div', null, h('p', null, h('strong', null, t('prep.suggested')), ' ', q.suggestedAnswer), quote(q.quote, t('offer.fact', { id: q.factId })))
      : notice('warn', t('prep.noFact')),
    answer.el, h('div', { class: 'actions' }, save, saved));
}
