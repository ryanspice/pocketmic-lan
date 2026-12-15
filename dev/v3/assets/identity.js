(() => {
  'use strict';
  const root = document.documentElement;
  const header = document.querySelector('.pm-head');
  if (!header) return;
  const menu = header.querySelector('.pm-menu');
  const links = header.querySelector('#pm-links');
  const preferences = header.querySelector('#pm-prefs');
  const settings = header.querySelector('#pm-settings');
  const theme = header.querySelector('#pm-appearance');
  const system = matchMedia('(prefers-color-scheme: dark)');
  try {
    const saved = localStorage.getItem('pm-theme');
    if (['light', 'dark', 'auto'].includes(saved)) theme.value = saved;
  } catch {}
  function paint() {
    root.dataset.theme = theme.value === 'auto' ? (system.matches ? 'dark' : 'light') : theme.value;
  }
  theme.addEventListener('change', () => {
    paint();
    try { localStorage.setItem('pm-theme', theme.value); } catch {}
  });
  system.addEventListener('change', paint);
  paint();

  function show(active) {
    for (const button of [menu, preferences]) {
      button.setAttribute('aria-expanded', String(button === active));
    }
    settings.hidden = active !== preferences;
    links.classList.toggle('open', active === menu);
  }
  for (const button of [menu, preferences]) {
    button.addEventListener('click', () => {
      const opening = button.getAttribute('aria-expanded') !== 'true';
      show(opening ? button : null);
      if (opening && button === menu) links.querySelector('a').focus();
    });
  }
  document.addEventListener('click', event => {
    if (!header.contains(event.target) || event.target.closest('a')) show(null);
  });
  document.addEventListener('focusin', event => {
    if (!header.contains(event.target)) show(null);
  });
  document.addEventListener('keydown', event => {
    if (event.key !== 'Escape') return;
    const opener = header.querySelector('button[aria-expanded=true]');
    if (opener) { show(null); opener.focus(); }
  });
  matchMedia('(max-width:900px)').addEventListener('change', () => show(null));
  root.classList.add('pm-ready');
})();
