import { loadI18n, applyStatic, t } from './i18n.js';
import { api } from './api.js';
import { h, clear, loading, showError, money, announce } from './ui.js';
import * as wizard from './views/wizard.js';
import * as today from './views/today.js';
import * as offers from './views/offers.js';
import * as cv from './views/cv.js';
import * as paths from './views/paths.js';
import * as applications from './views/applications.js';
import * as interview from './views/interview.js';
import * as settings from './views/settings.js';

const views = { today, offers, cv, paths, applications, interview, settings };
const main = document.getElementById('main');
let renderId = 0;

async function refreshCredits() {
  const box = document.getElementById('credits');
  try {
    const lic = await api.get('/license');
    box.textContent = lic.activated ? t('credits.remaining', { amount: money(lic.credits.remainingGrosze), included: money(lic.credits.includedGrosze) }) : t('credits.none');
  } catch {
    box.textContent = t('credits.none');
  }
}

export function navigate(hash) {
  if (location.hash === hash) render();
  else location.hash = hash;
}

async function render() {
  const myId = ++renderId;
  const [first, ...args] = location.hash.replace(/^#\/?/, '').split('/').filter(Boolean).map(decodeURIComponent);
  const slot = h('div', { id: 'alert-slot' });
  const view = h('div', { class: 'view' }, loading());
  main.replaceChildren(slot, view);
  try {
    const onboarding = await api.get('/onboarding');
    if (myId !== renderId) return;
    document.body.classList.toggle('onboarding', !onboarding.complete);
    const nav = document.getElementById('nav');
    nav.hidden = !onboarding.complete;
    const name = onboarding.complete ? (views[first] ? first : 'today') : 'wizard';
    for (const a of nav.querySelectorAll('a')) {
      if (a.dataset.route === name) a.setAttribute('aria-current', 'page');
      else a.removeAttribute('aria-current');
    }
    const ctx = { args, onboarding, refreshCredits, navigate };
    clear(view);
    await (name === 'wizard' ? wizard : views[name]).render(view, ctx);
    if (myId !== renderId) return;
    document.title = `${view.querySelector('h1')?.textContent ?? ''} - ${t('app.title')}`;
    view.querySelector('h1')?.focus();
    announce(view.querySelector('h1')?.textContent ?? '');
  } catch (e) {
    if (myId === renderId) { clear(view); showError(e); }
  }
}

async function start() {
  await loadI18n();
  applyStatic(document);
  document.title = t('app.title');
  window.addEventListener('hashchange', render);
  await refreshCredits();
  await render();
}

window.karieraNavigate = navigate;
start();
