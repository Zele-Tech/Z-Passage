(() => {
  const current = new URL(location.href);
  let savedLanguage;
  try {
    savedLanguage = localStorage.getItem('zp-language');
  } catch {
    // Language detection still works when storage is unavailable.
  }

  const requestedLanguage = current.searchParams.get('lang');
  const browserLanguage = navigator.languages?.[0] || navigator.language || '';
  const browserDefault = /^(hr|bs|sr)(-|$)/i.test(browserLanguage) ? 'hr' : 'en';
  const language = [requestedLanguage, savedLanguage].find(value => value === 'hr' || value === 'en') ?? browserDefault;
  const page = current.protocol === 'file:' ? `${language}/index.html` : `${language}/`;
  const target = new URL(page, current);
  target.search = current.search;
  target.hash = current.hash;
  location.replace(target.href);
})();
