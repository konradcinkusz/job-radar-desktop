import { api } from '../api.js';
import { t, td } from '../i18n.js';
import { h, clear, btn, field, check, notice, run, title, readFileBase64, readFileText, errorText } from '../ui.js';
import { renderFactReview } from './facts.js';
import { contactForm } from '../contact-form.js';

const STEPS = ['intro', 'license', 'consent', 'interview', 'contact', 'cv', 'facts'];
let introSeen = false;

export async function render(container, ctx) {
  const next = ctx.onboarding.nextStep;
  const step = next === 'license' && !introSeen ? 'intro' : next;
  const again = () => ctx.navigate('#/start');
  const frame = (body) => {
    clear(container);
    container.append(h('p', { class: 'step-count', 'aria-hidden': 'true' }, t('wizard.step', { current: STEPS.indexOf(step) + 1, total: STEPS.length })), body);
    return container;
  };
  const steps = {
    intro: () => intro(frame, () => { introSeen = true; again(); }),
    license: () => license(frame, ctx, again),
    consent: () => consent(frame, ctx, again),
    interview: () => interview(frame, ctx, again),
    contact: () => contactStep(frame, again),
    cv: () => cvStep(frame, ctx, again),
    facts: () => facts(frame, container, ctx),
  };
  await steps[step]();
}

function intro(frame, onNext) {
  const start = btn(t('wizard.intro.start'), onNext, 'primary big');
  frame(h('div', null,
    title(t('wizard.intro.title')),
    h('p', { class: 'lead' }, t('wizard.intro.lead')),
    h('ul', { class: 'big-list' }, [t('wizard.intro.point1'), t('wizard.intro.point2'), t('wizard.intro.point3')].map((x) => h('li', null, x))),
    start));
}

function license(frame, ctx, again) {
  const key = field({ label: t('wizard.license.label'), hint: t('wizard.license.hint'), required: true, placeholder: t('wizard.license.placeholder') });
  const go = btn(t('wizard.license.activate'), () => run(go, async () => {
    await api.post('/license/activate', { key: key.input.value });
    await ctx.refreshCredits();
    again();
  }), 'primary big');
  frame(h('div', null, title(t('wizard.license.title')), h('p', { class: 'lead' }, t('wizard.license.lead')), key.el, go));
  key.input.addEventListener('keydown', (e) => { if (e.key === 'Enter') go.click(); });
}

function consent(frame, ctx, again) {
  const agree = check({ label: t('wizard.consent.checkbox') });
  const declined = h('div', { 'aria-live': 'polite' });
  const accept = btn(t('wizard.consent.accept'), () => {
    if (!agree.input.checked) { clear(declined); declined.append(notice('error', t('wizard.consent.tickFirst'))); agree.input.focus(); return; }
    run(accept, async () => { await api.put('/consent', { aiProcessing: true }); again(); });
  }, 'primary big');
  const decline = btn(t('wizard.consent.decline'), () => { clear(declined); declined.append(notice('info', t('wizard.consent.declined'))); }, 'secondary');
  frame(h('div', null,
    title(t('wizard.consent.title')),
    h('p', { class: 'lead' }, t('wizard.consent.lead')),
    h('div', { class: 'two-col' },
      h('section', { class: 'card', 'aria-labelledby': 'leaves' }, h('h2', { id: 'leaves' }, t('wizard.consent.leavesTitle')),
        h('ul', null, [t('wizard.consent.leaves1'), t('wizard.consent.leaves2'), t('wizard.consent.leaves3')].map((x) => h('li', null, x)))),
      h('section', { class: 'card', 'aria-labelledby': 'stays' }, h('h2', { id: 'stays' }, t('wizard.consent.staysTitle')),
        h('ul', null, [t('wizard.consent.stays1'), t('wizard.consent.stays2'), t('wizard.consent.stays3'), t('wizard.consent.stays4')].map((x) => h('li', null, x))))),
    h('p', null, t('wizard.consent.withdraw')),
    agree.el,
    h('div', { class: 'actions' }, accept, decline),
    declined));
}

async function interview(frame, ctx, again) {
  const state = await api.get('/interview');
  if (!state.started) {
    const withCv = btn(t('wizard.interview.withCv'), () => run(withCv, async () => { await api.post('/interview/start', { fromScratch: false }); again(); }), 'primary big');
    const noCv = btn(t('wizard.interview.noCv'), () => run(noCv, async () => { await api.post('/interview/start', { fromScratch: true }); again(); }), 'secondary big');
    frame(h('div', null, title(t('wizard.interview.title')), h('p', { class: 'lead' }, t('wizard.interview.lead')), h('div', { class: 'actions stack' }, withCv, noCv)));
    return;
  }
  const q = state.next;
  const { el: answerEl, read, focus } = questionControl(q);
  const send = async (skip) => {
    const result = await api.post('/interview/answer', { questionId: q.id, text: skip ? null : read(), skip });
    await ctx.refreshCredits();
    if (result.safetyNotice) { frame(safety(result.safetyNotice, () => again())).querySelector('h1')?.focus(); return; }
    again();
  };
  const next = btn(t('wizard.interview.next'), () => run(next, () => send(false)), 'primary big');
  const skip = btn(t('wizard.interview.skip'), () => run(skip, () => send(true)), 'secondary');
  frame(h('div', null,
    h('p', { class: 'step-count' }, t('wizard.interview.progress', { current: q.index, total: q.total })),
    h('progress', { max: q.total, value: q.index - 1, 'aria-label': t('wizard.interview.progressLabel') }),
    title(td('module', q.module)),
    answerEl,
    h('div', { class: 'actions' }, next, skip)));
  focus();
}

/** One control per kind of question: a list for a single choice, check boxes for several, a number box or free text. Answers travel as option ids (comma separated) or text. */
function questionControl(q) {
  if (q.kind === 'choice' && q.options?.length) {
    const f = field({ label: q.text, hint: q.hint, options: q.options.map((o) => ({ value: o.id, label: o.label })), value: q.options[0].id });
    f.el.querySelector('label').classList.add('question');
    return { el: f.el, read: () => f.input.value, focus: () => f.input.focus() };
  }
  if (q.kind === 'multi' && q.options?.length) {
    const boxes = q.options.map((o) => check({ label: o.label }));
    const el = h('fieldset', { class: 'field' },
      h('legend', { class: 'question' }, q.text),
      q.hint ? h('p', { class: 'hint' }, q.hint) : null,
      boxes.map((b) => b.el));
    return { el, read: () => q.options.filter((_, i) => boxes[i].input.checked).map((o) => o.id).join(','), focus: () => boxes[0].input.focus() };
  }
  const f = q.kind === 'number'
    ? field({ label: q.text, hint: q.hint, type: 'number', min: 0 })
    : field({ label: q.text, hint: q.hint, rows: 5 });
  f.el.querySelector('label').classList.add('question');
  return { el: f.el, read: () => f.input.value, focus: () => f.input.focus() };
}

/** The fixed help card of the crisis protocol: shown instead of the question, nothing about the answer is stored. */
function safety(code, onBack) {
  return h('div', null,
    title(td('safety', `${code}.title`)),
    h('div', { class: 'notice warn', role: 'alert' },
      h('p', { class: 'lead' }, td('safety', `${code}.lead`)),
      h('ul', { class: 'big-list' }, [`${code}.line1`, `${code}.line2`, `${code}.line3`].map((k) => h('li', null, td('safety', k)))),
      h('p', null, td('safety', `${code}.note`))),
    btn(t('safety.back'), onBack, 'secondary'));
}

async function contactStep(frame, again) {
  const form = contactForm(await api.get('/profile/contact'), { onSaved: again, onSkip: again });
  frame(h('div', null, title(t('wizard.contact.title')), h('p', { class: 'lead' }, t('wizard.contact.lead')), form.el));
  form.focus();
}

function cvStep(frame, ctx, again) {
  const file = field({ label: t('wizard.cv.fileLabel'), hint: t('wizard.cv.fileHint'), type: 'file', accept: '.pdf,.docx,.txt' });
  const paste = field({ label: t('wizard.cv.pasteLabel'), hint: t('wizard.cv.pasteHint'), rows: 8 });
  const msg = h('div', { 'aria-live': 'polite' });
  const add = btn(t('wizard.cv.add'), () => {
    const f = file.input.files[0];
    const text = paste.input.value.trim();
    if (!f && !text) { clear(msg); msg.append(notice('error', errorText({ code: 'input_missing' }))); return; }
    run(add, async () => {
      const body = f
        ? (f.name.toLowerCase().endsWith('.txt') ? { name: f.name, text: await readFileText(f) } : { name: f.name, contentBase64: await readFileBase64(f) })
        : { name: t('wizard.cv.pastedName'), text };
      await api.post('/cv/import', body);
      await ctx.refreshCredits();
      again();
    });
  }, 'primary big');
  frame(h('div', null, title(t('wizard.cv.title')), h('p', { class: 'lead' }, t('wizard.cv.lead')), file.el, h('p', { class: 'or' }, t('wizard.cv.or')), paste.el, msg, add));
}

async function facts(frame, container, ctx) {
  const holder = h('div');
  frame(holder);
  await renderFactReview(holder, { onDone: () => { ctx.navigate('#/today'); } });
}
