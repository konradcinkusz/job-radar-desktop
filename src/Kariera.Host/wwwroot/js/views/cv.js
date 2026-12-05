import { api } from '../api.js';
import { t, td } from '../i18n.js';
import { h, clear, btn, link, field, notice, section, title, run, fmtDate, badge, quote } from '../ui.js';
import { renderFactReview, factList } from './facts.js';
import { contactForm } from '../contact-form.js';

export async function render(container, ctx) {
  const [sub, id] = ctx.args;
  if (sub === 'facts') return renderFactReview(container, { onDone: () => ctx.navigate('#/cv') });
  if (sub === 'doc' && id) return renderDocument(container, ctx, id);
  return renderOverview(container, ctx);
}

async function renderOverview(container, ctx) {
  const [facts, docs, templates, directions, offers, contact] = await Promise.all([
    api.get('/facts'), api.get('/documents'), api.get('/documents/templates'), api.get('/directions'), api.get('/offers?view=all'), api.get('/profile/contact'),
  ]);
  const pending = facts.filter((f) => f.status === 'proposed');
  const approved = facts.filter((f) => f.status === 'approved');
  const rejected = facts.filter((f) => f.status === 'rejected');
  container.append(title(t('cv.title')), h('p', { class: 'lead' }, t('cv.lead')));

  container.append(section(t('cv.docsTitle'),
    docs.length === 0 ? h('p', null, t('cv.docsEmpty')) : h('ul', { class: 'plain-list' }, docs.map((d) => h('li', { class: 'card' },
      h('h3', null, h('a', { href: `#/cv/doc/${encodeURIComponent(d.id)}` }, d.title)),
      h('p', { class: 'muted' }, t('cv.docMeta', { kind: td('docKind', d.kind), version: d.version, date: fmtDate(d.updatedAt) })),
      d.pendingChanges > 0 ? badge('warn', t('cv.pendingChanges', { count: d.pendingChanges })) : null))),
    newDocumentForm(ctx, templates, directions, offers, approved.length)));

  container.append(section(t('contact.title'), h('p', { class: 'muted' }, t('contact.explainCv')), contactForm(contact).el));

  container.append(section(t('cv.factsTitle'),
    pending.length > 0 ? notice('warn', t('cv.pendingFacts', { count: pending.length }), ' ', link(t('cv.reviewFacts'), '#/cv/facts', 'primary')) : null,
    h('p', { class: 'muted' }, t('cv.factsExplain')),
    approved.length === 0 ? h('p', null, t('cv.factsEmpty')) : factList(approved, {
      actions: (f) => { const b = btn(t('facts.reject'), () => run(b, async () => { await api.post(`/facts/${encodeURIComponent(f.id)}/reject`); ctx.navigate('#/cv'); }), 'danger'); return b; },
    })));

  if (rejected.length > 0) {
    container.append(h('details', { class: 'card' }, h('summary', null, t('cv.rejectedTitle', { count: rejected.length })),
      factList(rejected, { actions: (f) => { const b = btn(t('cv.restore'), () => run(b, async () => { await api.post(`/facts/${encodeURIComponent(f.id)}/approve`); ctx.navigate('#/cv'); }), 'secondary'); return b; } })));
  }
}

function newDocumentForm(ctx, templates, directions, offers, approvedCount) {
  const kind = field({ label: t('cv.new.kind'), options: [{ value: 'cv', label: td('docKind', 'cv') }, { value: 'coverLetter', label: td('docKind', 'coverLetter') }] });
  const template = field({ label: t('cv.new.template'), options: templates.map((x) => ({ value: x.id, label: x.name })) });
  const target = field({
    label: t('cv.new.target'), hint: t('cv.new.targetHint'),
    options: [{ value: '', label: t('cv.new.general') },
      ...directions.map((d) => ({ value: `d:${d.id}`, label: t('cv.new.forDirection', { title: d.title }) })),
      ...offers.map((o) => ({ value: `o:${o.id}`, label: t('cv.new.forOffer', { title: o.title }) }))],
  });
  const create = btn(t('cv.new.create'), () => run(create, async () => {
    const v = target.input.value;
    const doc = await api.post('/documents', {
      kind: kind.input.value, templateId: template.input.value,
      directionId: v.startsWith('d:') ? v.slice(2) : null, offerId: v.startsWith('o:') ? v.slice(2) : null,
    });
    await ctx.refreshCredits();
    ctx.navigate(`#/cv/doc/${encodeURIComponent(doc.summary.id)}`);
  }), 'primary');
  return h('details', { class: 'card' }, h('summary', null, t('cv.new.summary')),
    approvedCount === 0 ? notice('info', t('cv.new.needFacts')) : null, kind.el, template.el, target.el, create);
}

async function renderDocument(container, ctx, id) {
  const p = await api.get(`/documents/${encodeURIComponent(id)}`);
  const s = p.summary;
  const reload = () => ctx.navigate(`#/cv/doc/${encodeURIComponent(id)}`);
  container.append(link(t('doc.back'), '#/cv', 'secondary'), title(s.title),
    h('p', { class: 'muted' }, t('doc.meta', { kind: td('docKind', s.kind), version: s.version, pages: p.pageEstimate })),
    notice('info', t('doc.onlyFacts')));

  if (p.pendingChanges.length > 0) {
    container.append(section(t('doc.changesTitle'), h('ul', { class: 'plain-list' }, p.pendingChanges.map((c) => h('li', null, changeCard(c, id, reload))))));
  }
  if (p.quality.length > 0) {
    container.append(notice('warn', h('strong', null, t('doc.qualityTitle')), h('ul', null, p.quality.map((q) => h('li', null, t('doc.qualityIssue', { text: td('quality', q.code), fact: q.detail }))))));
  }

  container.append(h('article', { class: 'card paper', 'aria-label': t('doc.previewLabel') },
    p.sections.map((sec) => h('section', null, h('h2', null, td('docSection', sec.section)),
      h('ul', null, sec.items.map((i) => h('li', null, i.text, ' ', h('span', { class: 'src' }, t('doc.source', { id: i.factId })))))))));

  container.append(h('div', { class: 'actions' },
    h('a', { class: 'btn primary', href: `/api/documents/${encodeURIComponent(id)}/download?format=pdf`, download: '' }, t('doc.downloadPdf')),
    h('a', { class: 'btn secondary', href: `/api/documents/${encodeURIComponent(id)}/download?format=docx`, download: '' }, t('doc.downloadDocx'))));
}

function changeCard(c, docId, reload) {
  const base = `/documents/${encodeURIComponent(docId)}/changes/${encodeURIComponent(c.id)}`;
  const approve = btn(t('doc.approveChange'), () => run(approve, async () => { await api.post(`${base}/approve`); reload(); }), 'primary');
  const reject = btn(t('doc.rejectChange'), () => run(reject, async () => { await api.post(`${base}/reject`); reload(); }), 'secondary');
  return h('div', { class: 'card' }, h('p', null, c.description), quote(c.quote, t('offer.fact', { id: c.factId })), h('div', { class: 'actions' }, approve, reject));
}
