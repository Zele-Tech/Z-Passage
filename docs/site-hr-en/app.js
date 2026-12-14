const theme=document.querySelector('#theme');theme.value=document.documentElement.dataset.theme||'system';theme.addEventListener('change',()=>{const v=theme.value;if(v==='system')delete document.documentElement.dataset.theme;else document.documentElement.dataset.theme=v;try{localStorage.setItem('zp-theme',v)}catch{}});
const root = new URL('.', document.currentScript.src);
const language = document.querySelector('#language');
language.addEventListener('change', () => {
  if (!['hr', 'en'].includes(language.value)) return;
  try {
    localStorage.setItem('zp-language', language.value);
  } catch {
    // The language switch still works when storage is unavailable.
  }
  const current = new URL(location.href);
  const relative = current.pathname.slice(root.pathname.length)
    .replace(/^(?:hr|en)(?:\/|$)/, '').replace(/(?:^|\/)index\.html$/, '').replace(/\/$/, '');
  const page = ['download', 'privacy', 'terms', 'licenses', 'screenshots'].includes(relative) ? relative + '/' : '';
  const target = new URL(language.value + '/' + page + 'index.html', root);
  target.hash = current.hash;
  location.href = target.href;
});
const capture = document.querySelector('#hmi-capture');
if (capture) {
  const anchor = document.querySelector('#hmi-capture-link');
  const caption = document.querySelector('#hmi-capture-caption');
  const steps = [...document.querySelectorAll('[data-hmi-capture]')];

  function showCapture(step) {
    capture.src = step.dataset.hmiCapture;
    capture.alt = step.dataset.caption;
    anchor.href = step.dataset.hmiCapture;
    caption.textContent = step.dataset.caption;
    for (const item of steps) item.setAttribute('aria-pressed', item === step ? 'true' : 'false');
  }

  for (const step of steps) {
    step.addEventListener('click', () => {
      showCapture(step);
      capture.scrollIntoView({block: 'nearest'});
    });
  }
  document.querySelector('#shortcut').addEventListener('click', () => showCapture(steps[0]));
}
