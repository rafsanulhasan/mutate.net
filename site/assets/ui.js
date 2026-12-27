import { excerpt, search } from './search.js';

/** Everything here only adds to a page that can be read without it, and shows its own buttons, which are hidden until then. */

export function setUpTheme(document, storage, prefersDark) {
  const button = document.getElementById('theme-button');
  const root = document.documentElement;
  const isDark = () => (root.dataset.theme ? root.dataset.theme === 'dark' : prefersDark());
  const label = () => { button.textContent = isDark() ? 'Light' : 'Dark'; };
  button.addEventListener('click', () => {
    root.dataset.theme = isDark() ? 'light' : 'dark';
    label();
    try {
      storage().setItem('theme', root.dataset.theme);
    } catch { /* No storage: the choice lasts for this page. */ }
  });
  label();
  button.hidden = false;
}

export function setUpMenu(document) {
  const button = document.getElementById('menu-button');
  const menu = document.getElementById('menu');
  if (!menu) return;
  button.addEventListener('click', () => button.setAttribute('aria-expanded', String(menu.classList.toggle('open'))));
  button.hidden = false;
}

/** Gives every code block and command a button that copies it. */
export function setUpCopy(document, write) {
  for (const block of document.querySelectorAll('.code')) {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'copy';
    button.textContent = 'Copy';
    block.append(button);
  }
  for (const button of document.querySelectorAll('.copy')) {
    button.hidden = false;
    button.addEventListener('click', async () => {
      try {
        await write(button.parentElement.querySelector('code').textContent.trimEnd());
        button.textContent = 'Copied';
      } catch {
        button.textContent = 'Not copied';
      }
      setTimeout(() => { button.textContent = 'Copy'; }, 2000);
    });
  }
}

export function setUpTabs(document) {
  const list = document.querySelector('.tabs');
  if (!list) return;
  const tabs = [...list.querySelectorAll('[role=tab]')];
  const select = chosen => {
    for (const tab of tabs) {
      tab.setAttribute('aria-selected', String(tab === chosen));
      tab.tabIndex = tab === chosen ? 0 : -1;
      document.getElementById(tab.getAttribute('aria-controls')).hidden = tab !== chosen;
    }
  };
  for (const [index, tab] of tabs.entries()) {
    tab.addEventListener('click', () => select(tab));
    tab.addEventListener('keydown', event => {
      const step = { ArrowRight: 1, ArrowLeft: -1 }[event.key];
      if (!step) return;
      const next = tabs[(index + step + tabs.length) % tabs.length];
      select(next);
      next.focus();
    });
  }
  select(tabs[0]);
  list.hidden = false;
}

/** The mutants of the landing page: a click puts one in the code, and the switch adds the integration tests. */
export function setUpDemo(document) {
  const demo = document.getElementById('demo');
  if (!demo) return;
  const buttons = [...demo.querySelectorAll('.mutants button')];
  const integration = document.getElementById('integration');
  const verdict = demo.querySelector('.verdict');
  const killer = button => (integration.checked ? button.dataset.all : button.dataset.unit);

  const show = () => {
    for (const button of buttons) button.className = killer(button) ? 'killed' : 'survived';
    const chosen = demo.querySelector('[aria-pressed=true]');
    for (const site of demo.querySelectorAll('.site')) {
      if (site.dataset.line !== chosen.dataset.line) {
        site.textContent = site.dataset.original;
        continue;
      }
      const mutated = document.createElement('ins');
      mutated.textContent = chosen.dataset.replacement;
      site.replaceChildren(mutated);
    }
    const test = killer(chosen);
    demo.classList.toggle('is-killed', test !== '');
    demo.classList.toggle('is-explained', test === '');
    verdict.className = `verdict ${test ? 'killed' : 'survived'}`;
    verdict.querySelector('b').textContent = test ? 'Killed' : 'Survived';
    verdict.querySelector('span').textContent = test ? `${test} fails.` : 'Every test that covers it still passes.';
  };

  for (const button of buttons) {
    button.addEventListener('click', () => {
      for (const other of buttons) other.setAttribute('aria-pressed', String(other === button));
      show();
    });
  }
  integration.addEventListener('change', show);
  integration.closest('label').hidden = false;
  show();
}

/** The search dialog. The index is loaded when it opens for the first time. */
export function setUpSearch(document, load) {
  const button = document.getElementById('search-button');
  const dialog = document.getElementById('search');
  const input = document.getElementById('search-text');
  const status = document.getElementById('search-status');
  const list = document.getElementById('search-results');
  const root = document.documentElement.dataset.root;
  let entries;

  const result = (entry, query) => {
    const item = document.createElement('li');
    const link = document.createElement('a');
    link.href = root + entry.url;
    const title = document.createElement('b');
    title.textContent = entry.heading;
    const text = document.createElement('small');
    if (entry.page !== entry.heading) text.append(`${entry.page}: `);
    for (const piece of excerpt(entry.text, query)) {
      const part = document.createElement(piece.hit ? 'mark' : 'span');
      part.textContent = piece.text;
      text.append(part);
    }
    link.append(title, text);
    item.append(link);
    return item;
  };

  const update = () => {
    const query = input.value.trim();
    const found = search(entries, query);
    list.replaceChildren(...found.map(entry => result(entry, query)));
    status.textContent = query === '' ? 'Type a word, such as an option or a language.' : found.length === 0 ? 'Nothing found.' : `${found.length} ${found.length === 1 ? 'result' : 'results'}`;
  };

  const open = async () => {
    if (dialog.open) return;
    dialog.showModal();
    input.select();
    if (entries) return;
    status.textContent = 'Loading …';
    try {
      entries = await load(`${root}search.json`);
      input.addEventListener('input', update);
      update();
    } catch {
      status.textContent = 'The search could not be loaded.';
    }
  };

  button.addEventListener('click', open);
  // Enter opens the first result; the form would close the dialog.
  input.addEventListener('keydown', event => {
    if (event.key !== 'Enter') return;
    event.preventDefault();
    list.querySelector('a')?.click();
  });
  // A link to a heading of the same page does not load anything, so the dialog has to go.
  list.addEventListener('click', () => dialog.close());
  document.addEventListener('keydown', event => {
    const typing = event.target.closest?.('input, textarea, select');
    if ((event.key === '/' && !typing && !event.ctrlKey && !event.metaKey && !event.altKey) || (event.key === 'k' && (event.ctrlKey || event.metaKey))) {
      event.preventDefault();
      open();
    }
  });
  button.hidden = false;
}
