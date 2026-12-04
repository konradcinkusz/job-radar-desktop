// Polish UI texts live in /i18n/pl.json only. Static markup uses data-i18n="key" (text), data-i18n-<attr>="key" (attribute).
// In code: t('key', {name: value}) for a literal key; td('family', value) for a key built from a value ("family.value").
let dict = {};

export async function loadI18n() {
  const res = await fetch('/i18n/pl.json', { credentials: 'same-origin' });
  dict = await res.json();
}

function lookup(key) {
  return Object.prototype.hasOwnProperty.call(dict, key) ? dict[key] : undefined;
}

function fill(text, params) {
  return text.replace(/\{(\w+)\}/g, (m, name) => (params && params[name] !== undefined ? String(params[name]) : m));
}

/** A visible marker for a missing key, so a gap is noticed in tests and by eye. */
export function t(key, params) {
  const text = lookup(key);
  return text === undefined ? `[${key}]` : fill(text, params);
}

/** A key made of a family and a value, e.g. td('factKind', 'skill'). Falls back to family.unknown. */
export function td(family, value, params) {
  const text = lookup(`${family}.${value}`) ?? lookup(`${family}.unknown`);
  return text === undefined ? `[${family}.${value}]` : fill(text, params);
}

export function applyStatic(root) {
  for (const el of root.querySelectorAll('*')) {
    for (const attr of Array.from(el.attributes)) {
      if (!attr.name.startsWith('data-i18n')) continue;
      if (attr.name === 'data-i18n') el.textContent = t(attr.value);
      else el.setAttribute(attr.name.slice('data-i18n-'.length), t(attr.value));
    }
  }
}

export function locale() {
  return t('meta.locale');
}
