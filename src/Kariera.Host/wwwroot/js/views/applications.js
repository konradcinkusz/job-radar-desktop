import { api } from '../api.js';
import { t, td } from '../i18n.js';
import { h, btn, link, field, notice, section, title, run, fmtDate, badge } from '../ui.js';

const STATUSES = ['planned', 'sent', 'interview', 'offer', 'rejected', 'withdrawn'];

export async function render(container, ctx) {
  const [apps, reminders, offers] = await Promise.all([api.get('/applications'), api.get('/applications/reminders'), api.get('/offers?view=all')]);
  const again = () => ctx.navigate('#/applications');
  container.append(title(t('apps.title')));

  container.append(section(t('apps.remindersTitle'),
    reminders.length === 0 ? h('p', null, t('apps.remindersEmpty')) : h('ul', { class: 'big-list' }, reminders.map((a) => h('li', null,
      h('strong', null, a.offerTitle), ' ', t('apps.reminderDue', { date: fmtDate(a.remindOn) }))))));

  container.append(h('div', { class: 'board' }, STATUSES.map((status) => {
    const items = apps.filter((a) => a.status === status);
    const hid = `col-${status}`;
    return h('section', { class: 'column', 'aria-labelledby': hid },
      h('h2', { id: hid }, td('appStatus', status), ' ', h('span', { class: 'count' }, `(${items.length})`)),
      items.length === 0 ? h('p', { class: 'muted' }, t('apps.columnEmpty')) : h('ul', { class: 'plain-list' }, items.map((a) => h('li', null, card(a, again)))));
  })));

  container.append(addForm(offers, again));
}

function card(a, again) {
  const status = field({ label: t('apps.status'), options: STATUSES.map((s) => ({ value: s, label: td('appStatus', s) })), value: a.status });
  status.input.addEventListener('change', () => run(status.input, async () => { await api.put(`/applications/${encodeURIComponent(a.id)}`, { status: status.input.value }); again(); }));
  const remind = field({ label: t('apps.remindOn'), type: 'date', value: a.remindOn ?? '' });
  remind.input.addEventListener('change', () => run(remind.input, async () => {
    await api.put(`/applications/${encodeURIComponent(a.id)}`, remind.input.value ? { remindOn: remind.input.value } : { clearReminder: true });
    again();
  }));
  const del = btn(t('apps.delete'), () => { if (window.confirm(t('apps.confirmDelete', { title: a.offerTitle }))) run(del, async () => { await api.del(`/applications/${encodeURIComponent(a.id)}`); again(); }); }, 'danger');
  return h('article', { class: 'card app' },
    h('h3', null, h('a', { href: `#/offers/${encodeURIComponent(a.offerId)}` }, a.offerTitle)),
    h('p', { class: 'muted' }, [a.company, t('apps.appliedOn', { date: fmtDate(a.appliedOn) })].filter(Boolean).join(' · ')),
    a.reminderDue ? badge('warn', t('apps.reminderBadge')) : null,
    a.note ? h('p', null, a.note) : null,
    a.status === 'rejected' ? h('p', null, t('apps.rejectedHint'), ' ', link(t('apps.rejectedLink'), '#/paths')) : null,
    status.el, remind.el,
    h('div', { class: 'actions' }, link(t('apps.prepare'), `#/interview/${encodeURIComponent(a.offerId)}`), del));
}

function addForm(offers, again) {
  const offer = field({ label: t('apps.add.offer'), options: offers.map((o) => ({ value: o.id, label: o.title })) });
  const status = field({ label: t('apps.status'), options: STATUSES.map((s) => ({ value: s, label: td('appStatus', s) })) });
  const note = field({ label: t('apps.add.note'), rows: 2 });
  const remind = field({ label: t('apps.remindOn'), type: 'date' });
  const add = btn(t('apps.add.submit'), () => run(add, async () => {
    await api.post('/applications', { offerId: offer.input.value, status: status.input.value, note: note.input.value || null, remindOn: remind.input.value || null });
    again();
  }), 'primary');
  return h('details', { class: 'card' }, h('summary', null, t('apps.add.summary')),
    offers.length === 0 ? notice('info', t('apps.add.noOffers')) : [offer.el, status.el, note.el, remind.el, add]);
}
