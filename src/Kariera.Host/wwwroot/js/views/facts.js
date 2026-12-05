import { api } from '../api.js';
import { t, td } from '../i18n.js';
import { h, clear, btn, field, notice, quote, run, fmtMonth, title } from '../ui.js';

/** One fact per screen: the fact, the verbatim quote it comes from, and three choices. Calls onDone when nothing is left to review. */
export async function renderFactReview(container, { onDone, heading = true }) {
  const all = await api.get('/facts');
  const pending = all.filter((f) => f.status === 'proposed');
  clear(container);
  if (heading) container.append(title(t('facts.title')));
  if (pending.length === 0) {
    container.append(notice('ok', t('facts.allReviewed')), btn(t('facts.continue'), onDone));
    return;
  }
  const fact = pending[0];
  const reviewed = all.length - pending.length;
  const reload = () => renderFactReview(container, { onDone, heading });
  const editBox = field({ label: t('facts.editLabel'), rows: 3, value: fact.text });
  editBox.el.hidden = true;
  const approve = btn(t('facts.approve'), () => run(approve, async () => { await api.post(`/facts/${encodeURIComponent(fact.id)}/approve`); await reload(); }), 'primary big');
  const reject = btn(t('facts.reject'), () => run(reject, async () => { await api.post(`/facts/${encodeURIComponent(fact.id)}/reject`); await reload(); }), 'danger');
  const save = btn(t('facts.saveEdit'), () => run(save, async () => { await api.put(`/facts/${encodeURIComponent(fact.id)}`, { text: editBox.input.value }); await reload(); }), 'primary');
  save.hidden = true;
  const edit = btn(t('facts.edit'), () => { editBox.el.hidden = false; save.hidden = false; edit.hidden = true; editBox.input.focus(); }, 'secondary');
  container.append(
    h('p', { class: 'step-count' }, t('facts.progress', { current: reviewed + 1, total: all.length })),
    h('progress', { max: all.length, value: reviewed, 'aria-label': t('facts.progressLabel') }),
    h('article', { class: 'card fact' },
      h('p', { class: 'kind' }, td('factKind', fact.kind)),
      h('p', { class: 'fact-text' }, fact.text),
      fact.from ? h('p', { class: 'muted' }, t('facts.period', { from: fmtMonth(fact.from), to: fact.to ? fmtMonth(fact.to) : t('facts.untilNow') })) : null,
      h('p', { class: 'muted' }, t('facts.quoteHeading', { source: fact.sourceName })),
      quote(fact.quote),
      editBox.el,
      h('div', { class: 'actions' }, approve, edit, save, reject)),
    notice('info', t('facts.explain')));
}

/** A list of facts with a given status, each with its quote, for the CV screen. */
export function factList(facts, { actions } = {}) {
  return h('ul', { class: 'plain-list' }, facts.map((f) => h('li', { class: 'card fact-row' },
    h('p', { class: 'kind' }, td('factKind', f.kind)),
    h('p', { class: 'fact-text' }, f.text),
    h('details', null, h('summary', null, t('facts.showQuote')), quote(f.quote, f.sourceName)),
    actions ? h('div', { class: 'actions' }, actions(f)) : null)));
}
