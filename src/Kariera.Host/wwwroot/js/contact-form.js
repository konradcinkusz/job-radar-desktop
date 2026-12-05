import { api } from './api.js';
import { t } from './i18n.js';
import { h, clear, btn, field, notice, run } from './ui.js';

/**
 * The form with the user's own contact details. They stay on this computer: they head the CV and cover letter, and they are masked in everything that goes to the AI.
 * `onSaved(state)` runs after a successful save; `onSkip` (wizard only) adds a "skip" button.
 */
export function contactForm(state, { onSaved, onSkip } = {}) {
  const name = field({ label: t('contact.name'), hint: t('contact.nameHint'), required: true, value: state.fullName ?? '', placeholder: t('contact.namePlaceholder') });
  const email = field({ label: t('contact.email'), hint: t('contact.emailHint'), type: 'email', value: state.email ?? '' });
  const phone = field({ label: t('contact.phone'), hint: t('contact.phoneHint'), type: 'tel', value: state.phone ?? '' });
  const city = field({ label: t('contact.city'), hint: t('contact.cityHint'), value: state.city ?? '' });
  const links = field({ label: t('contact.links'), hint: t('contact.linksHint'), rows: 3, value: (state.links ?? []).join('\n') });
  const saved = h('span', { class: 'muted', 'aria-live': 'polite' });
  const lines = (s) => s.split('\n').map((x) => x.trim()).filter(Boolean);
  const save = btn(t('contact.save'), () => run(save, async () => {
    const result = await api.put('/profile/contact', {
      fullName: name.input.value, email: email.input.value || null, phone: phone.input.value || null, city: city.input.value || null, links: lines(links.input.value),
    });
    clear(saved);
    saved.append(t('contact.saved'));
    if (onSaved) await onSaved(result);
  }), 'primary big');
  const skip = onSkip ? btn(t('contact.skip'), () => run(skip, async () => { await api.post('/profile/contact/skip'); await onSkip(); }), 'secondary') : null;
  const form = h('form', { onsubmit: (e) => { e.preventDefault(); save.click(); } },
    notice('info', t('contact.privacy')), name.el, email.el, phone.el, city.el, links.el, h('div', { class: 'actions' }, save, skip, saved));
  return { el: form, focus: () => name.input.focus() };
}
