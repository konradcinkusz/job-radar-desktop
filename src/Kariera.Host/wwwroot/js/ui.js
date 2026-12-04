import { t, td, locale } from './i18n.js';

/** Builds an element. Children may be strings, nodes, arrays or nothing; text is always inserted as text, never as HTML. */
export function h(tag, props, ...children) {
  const el = document.createElement(tag);
  for (const [k, v] of Object.entries(props || {})) {
    if (v === null || v === undefined || v === false) continue;
    if (k === 'class') el.className = v;
    else if (k.startsWith('on')) el.addEventListener(k.slice(2), v);
    else if (k === 'value' || k === 'checked') el[k] = v;
    else if (v === true) el.setAttribute(k, '');
    else el.setAttribute(k, v);
  }
  for (const c of children.flat(Infinity)) {
    if (c === null || c === undefined || c === false) continue;
    el.append(c instanceof Node ? c : document.createTextNode(String(c)));
  }
  return el;
}

export function clear(el) {
  el.replaceChildren();
  return el;
}

/** The page title of a screen: focused after navigation so a screen reader starts at the top. */
export function title(text) {
  return h('h1', { tabindex: '-1', class: 'screen-title' }, text);
}

export function btn(label, onclick, kind = 'primary', extra = {}) {
  return h('button', { type: 'button', class: `btn ${kind}`, onclick, ...extra }, label);
}

export function link(label, href, kind = 'secondary') {
  return h('a', { class: `btn ${kind}`, href }, label);
}

let fieldSeq = 0;

/** A labelled control. `label` and `hint` are already-translated texts. Returns { el, input }. */
export function field({ label, hint, type = 'text', value = '', rows, options, required, min, max, accept, placeholder, id }) {
  const fid = id || `f${++fieldSeq}`;
  const hintId = hint ? `${fid}-hint` : null;
  const common = { id: fid, 'aria-describedby': hintId, required: required || null };
  let input;
  if (rows) input = h('textarea', { ...common, rows, placeholder, value });
  else if (options) {
    input = h('select', common, options.map((o) => h('option', { value: o.value }, o.label)));
    input.value = value;
  } else input = h('input', { ...common, type, value, min, max, accept, placeholder });
  const el = h('div', { class: 'field' },
    h('label', { for: fid }, label),
    hint ? h('p', { class: 'hint', id: hintId }, hint) : null,
    input);
  return { el, input };
}

/** A checkbox with a label; with `asSwitch` it is announced as a switch. */
export function check({ label, checked = false, asSwitch = false, id, onchange, disabled = false }) {
  const cid = id || `c${++fieldSeq}`;
  const input = h('input', { type: 'checkbox', id: cid, checked, role: asSwitch ? 'switch' : null, disabled: disabled || null, onchange });
  const el = h('div', { class: 'check' }, input, h('label', { for: cid }, label));
  return { el, input };
}

export function section(heading, ...children) {
  const hid = `s${++fieldSeq}`;
  return h('section', { class: 'card', 'aria-labelledby': hid }, h('h2', { id: hid }, heading), children);
}

export function notice(kind, ...content) {
  return h('div', { class: `notice ${kind}`, role: kind === 'error' ? 'alert' : null }, content);
}

export function badge(kind, text) {
  return h('span', { class: `badge ${kind}` }, text);
}

export function announce(text) {
  const live = document.getElementById('live');
  live.textContent = '';
  setTimeout(() => { live.textContent = text; }, 30);
}

export function errorText(e) {
  return e && e.code ? td('error', e.code) : td('error', 'internal_error');
}

/** Shows an error at the top of the screen (role=alert) and moves focus to it. */
export function showError(e) {
  const slot = document.getElementById('alert-slot');
  if (!slot) return;
  const box = notice('error', errorText(e));
  box.setAttribute('tabindex', '-1');
  slot.replaceChildren(box);
  box.focus();
}

export function clearError() {
  document.getElementById('alert-slot')?.replaceChildren();
}

/** Runs an action from a button: disables it meanwhile and shows API errors. Returns the result or undefined on failure. */
export async function run(button, action) {
  clearError();
  if (button) button.disabled = true;
  try {
    return await action();
  } catch (e) {
    showError(e);
    return undefined;
  } finally {
    if (button) button.disabled = false;
  }
}

export function money(grosze) {
  return new Intl.NumberFormat(locale(), { style: 'currency', currency: 'PLN' }).format(grosze / 100);
}

export function fmtDate(iso) {
  if (!iso) return '';
  const [y, m, d] = iso.slice(0, 10).split('-').map(Number);
  return new Intl.DateTimeFormat(locale(), { dateStyle: 'long' }).format(new Date(y, m - 1, d));
}

export function fmtMonth(iso) {
  if (!iso) return '';
  const [y, m] = iso.slice(0, 10).split('-').map(Number);
  return new Intl.DateTimeFormat(locale(), { year: 'numeric', month: 'long' }).format(new Date(y, m - 1, 1));
}

/** Only http(s) addresses become links: an offer must never be able to inject a javascript: URL. */
export function safeUrl(url) {
  try {
    const u = new URL(url);
    return u.protocol === 'http:' || u.protocol === 'https:' ? u.href : null;
  } catch {
    return null;
  }
}

export function loading() {
  return h('p', { class: 'loading' }, t('common.loading'));
}

export function quote(text, sourceText) {
  return h('blockquote', { class: 'quote' }, h('p', null, text), sourceText ? h('footer', null, sourceText) : null);
}

export function scoreBar(score) {
  return h('meter', { min: '0', max: '100', value: String(score), 'aria-label': t('offer.score', { score }) }, String(score));
}

export function readFileBase64(file) {
  return new Promise((resolve, reject) => {
    const r = new FileReader();
    r.onload = () => resolve(String(r.result).split(',')[1] ?? '');
    r.onerror = () => reject(r.error);
    r.readAsDataURL(file);
  });
}

export function readFileText(file) {
  return file.text();
}
