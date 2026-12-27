import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { setUpCopy, setUpDemo, setUpMenu, setUpSearch, setUpTabs, setUpTheme } from '../assets/ui.js';

const byId = id => document.getElementById(id);
const click = element => element.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true }));
const press = (target, key, more = {}) => {
  const event = new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true, ...more });
  target.dispatchEvent(event);
  return event;
};

beforeEach(() => {
  delete document.documentElement.dataset.theme;
  document.documentElement.dataset.root = '../';
});

describe('theme', () => {
  const start = (stored, dark) => {
    document.body.innerHTML = '<button id="theme-button" hidden>Dark</button>';
    const setItem = vi.fn();
    setUpTheme(document, stored ?? (() => ({ setItem })), () => dark);
    return { button: byId('theme-button'), setItem };
  };

  it('starts with the theme of the system and remembers a change', () => {
    const { button, setItem } = start(undefined, false);
    expect([button.hidden, button.textContent]).toEqual([false, 'Dark']);
    click(button);
    expect([document.documentElement.dataset.theme, button.textContent]).toEqual(['dark', 'Light']);
    expect(setItem).toHaveBeenLastCalledWith('theme', 'dark');
    click(button);
    expect([document.documentElement.dataset.theme, button.textContent]).toEqual(['light', 'Dark']);
    expect(setItem).toHaveBeenLastCalledWith('theme', 'light');
  });

  it('goes to light first on a dark system', () => {
    const { button } = start(undefined, true);
    expect(button.textContent).toBe('Light');
    click(button);
    expect(document.documentElement.dataset.theme).toBe('light');
  });

  it('prefers the chosen theme over the system', () => {
    document.documentElement.dataset.theme = 'light';
    expect(start(undefined, true).button.textContent).toBe('Dark');
  });

  it('works without storage', () => {
    const { button } = start(() => { throw new Error('blocked'); }, false);
    click(button);
    expect(document.documentElement.dataset.theme).toBe('dark');
  });
});

describe('menu', () => {
  it('opens and closes', () => {
    document.body.innerHTML = '<button id="menu-button" aria-expanded="false" hidden></button><nav id="menu"></nav>';
    setUpMenu(document);
    const button = byId('menu-button');
    expect(button.hidden).toBe(false);
    click(button);
    expect([button.getAttribute('aria-expanded'), byId('menu').classList.contains('open')]).toEqual(['true', true]);
    click(button);
    expect([button.getAttribute('aria-expanded'), byId('menu').classList.contains('open')]).toEqual(['false', false]);
  });

  it('has no button on a page without a menu', () => {
    document.body.innerHTML = '<button id="menu-button" hidden></button>';
    setUpMenu(document);
    expect(byId('menu-button').hidden).toBe(true);
  });
});

describe('copy', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    document.body.innerHTML = '<div class="code"><pre><code>dotnet <b>mutate</b>\n</code></pre></div><div class="command"><code>other</code><button class="copy" hidden>Copy</button></div>';
  });
  afterEach(() => vi.useRealTimers());

  it('adds a button to each block and shows the ones of the page', () => {
    setUpCopy(document, vi.fn());
    const [first, second] = document.querySelectorAll('.copy');
    expect([first.type, first.textContent, first.hidden, first.parentElement.className]).toEqual(['button', 'Copy', false, 'code']);
    expect([second.textContent, second.hidden, document.querySelectorAll('.copy').length]).toEqual(['Copy', false, 2]);
  });

  it('copies the text, says so and goes back', async () => {
    const write = vi.fn().mockResolvedValue();
    setUpCopy(document, write);
    const button = document.querySelector('.code .copy');
    click(button);
    await vi.advanceTimersByTimeAsync(0);
    expect(write.mock.calls).toEqual([['dotnet mutate']]);
    expect(button.textContent).toBe('Copied');
    await vi.advanceTimersByTimeAsync(1999);
    expect(button.textContent).toBe('Copied');
    await vi.advanceTimersByTimeAsync(1);
    expect(button.textContent).toBe('Copy');
  });

  it('says when the browser refuses', async () => {
    setUpCopy(document, vi.fn().mockRejectedValue(new Error('no')));
    const button = document.querySelector('.command .copy');
    click(button);
    await vi.advanceTimersByTimeAsync(0);
    expect(button.textContent).toBe('Not copied');
    await vi.advanceTimersByTimeAsync(2000);
    expect(button.textContent).toBe('Copy');
  });
});

describe('tabs', () => {
  const state = () => [...document.querySelectorAll('[role=tab]')].map(tab => [tab.getAttribute('aria-selected'), tab.tabIndex, byId(tab.getAttribute('aria-controls')).hidden]);
  const only = index => [0, 1, 2].map(i => (i === index ? ['true', 0, false] : ['false', -1, true]));

  beforeEach(() => {
    document.body.innerHTML = `<div class="tabs" hidden>${[0, 1, 2].map(i => `<button role="tab" id="t${i}" aria-controls="p${i}"></button>`).join('')}</div>${[0, 1, 2].map(i => `<div id="p${i}"></div>`).join('')}`;
    setUpTabs(document);
  });

  it('shows the first panel, then the one clicked', () => {
    expect(document.querySelector('.tabs').hidden).toBe(false);
    expect(state()).toEqual(only(0));
    click(byId('t2'));
    expect(state()).toEqual(only(2));
  });

  it('moves with the arrow keys, around the ends', () => {
    press(byId('t0'), 'ArrowLeft');
    expect(state()).toEqual(only(2));
    expect(document.activeElement).toBe(byId('t2'));
    press(byId('t2'), 'ArrowRight');
    expect(state()).toEqual(only(0));
    press(byId('t0'), 'ArrowRight');
    expect(state()).toEqual(only(1));
    press(byId('t1'), 'a');
    expect(state()).toEqual(only(1));
    expect(document.activeElement).toBe(byId('t1'));
  });

  it('does nothing on a page without tabs', () => {
    document.body.innerHTML = '';
    expect(() => setUpTabs(document)).not.toThrow();
  });
});

describe('demo', () => {
  const button = (line, replacement, unit, all, pressed) => `<button aria-pressed="${pressed}" data-line="${line}" data-replacement="${replacement}" data-unit="${unit}" data-all="${all}"></button>`;
  const site = line => document.querySelector(`.site[data-line="${line}"]`);
  const verdict = () => document.querySelector('.verdict');

  beforeEach(() => {
    document.body.innerHTML = `<div id="demo"><span class="site" data-line="1" data-original="Sin">Sin</span><span class="site" data-line="2" data-original="Cos">Cos</span>
      <div class="mutants">${button(1, 'Tan', 'Calls(sin)', 'Calls(sin)', false)}${button(2, 'Cosh', '', 'Triangle', true)}</div>
      <div class="verdict"><b></b><span></span></div><label hidden><input type="checkbox" id="integration"></label></div>`;
    setUpDemo(document);
  });

  it('starts with the survivor', () => {
    expect(site(1).innerHTML).toBe('Sin');
    expect(site(2).innerHTML).toBe('<ins>Cosh</ins>');
    expect(verdict().className).toBe('verdict survived');
    expect([...verdict().children].map(e => e.textContent)).toEqual(['Survived', 'Every test that covers it still passes.']);
    expect(byId('demo').className).toBe('is-explained');
    expect([...document.querySelectorAll('button')].map(b => b.className)).toEqual(['killed', 'survived']);
    expect(document.querySelector('label').hidden).toBe(false);
  });

  it('puts the mutant that is clicked in the code and takes the other out', () => {
    click(document.querySelector('button'));
    expect(site(1).innerHTML).toBe('<ins>Tan</ins>');
    expect(site(2).innerHTML).toBe('Cos');
    expect(verdict().className).toBe('verdict killed');
    expect([...verdict().children].map(e => e.textContent)).toEqual(['Killed', 'Calls(sin) fails.']);
    expect(byId('demo').className).toBe('is-killed');
    expect([...document.querySelectorAll('button')].map(b => b.getAttribute('aria-pressed'))).toEqual(['true', 'false']);
  });

  it('kills the survivor with the integration tests, and back', () => {
    const box = byId('integration');
    click(box);
    expect([...verdict().children].map(e => e.textContent)).toEqual(['Killed', 'Triangle fails.']);
    expect([...document.querySelectorAll('button')].map(b => b.className)).toEqual(['killed', 'killed']);
    click(box);
    expect(verdict().className).toBe('verdict survived');
  });

  it('does nothing on the other pages', () => {
    document.body.innerHTML = '';
    expect(() => setUpDemo(document)).not.toThrow();
  });
});

describe('search', () => {
  const entries = [
    { page: 'Budgets', heading: 'Budgets', url: 'docs/budgets.html#budgets', text: 'Stop after a time' },
    { page: 'Go', heading: 'Time <b>limits</b>', url: 'docs/go.html#time', text: 'x' },
  ];
  let opened;
  let load;
  // A document of its own for each test: the keyboard handler stays on the document.
  let page;
  const at = id => page.getElementById(id);
  const type = text => {
    at('search-text').value = text;
    at('search-text').dispatchEvent(new Event('input'));
  };
  const settle = () => new Promise(resolve => { setTimeout(resolve, 0); });

  beforeEach(() => {
    page = document.implementation.createHTMLDocument('');
    page.documentElement.dataset.root = '../';
    page.body.innerHTML = '<button id="search-button" hidden></button><dialog id="search"><input id="search-text"><p id="search-status"></p><ul id="search-results"></ul></dialog><textarea></textarea><p id="text"></p>';
    opened = 0;
    at('search').showModal = () => { opened++; at('search').setAttribute('open', ''); };
    at('search').close = () => at('search').removeAttribute('open');
    load = vi.fn().mockResolvedValue(entries);
    setUpSearch(page, address => load(address));
  });

  it('opens from the button and loads the index once', async () => {
    const select = vi.spyOn(at('search-text'), 'select');
    expect(at('search-button').hidden).toBe(false);
    click(at('search-button'));
    expect([opened, at('search-status').textContent, select.mock.calls.length]).toEqual([1, 'Loading …', 1]);
    await settle();
    expect(at('search-status').textContent).toBe('Type a word, such as an option or a language.');
    click(at('search-button'));
    expect(opened).toBe(1);
    at('search').close();
    click(at('search-button'));
    await settle();
    expect(opened).toBe(2);
    expect(load.mock.calls).toEqual([['../search.json']]);
  });

  it('shows results as text, with the page they are on and the words marked', async () => {
    click(at('search-button'));
    await settle();
    type(' time ');
    expect(at('search-status').textContent).toBe('2 results');
    expect(at('search-results').innerHTML).toBe(
      '<li><a href="../docs/go.html#time"><b>Time &lt;b&gt;limits&lt;/b&gt;</b><small>Go: <span>x</span></small></a></li>'
      + '<li><a href="../docs/budgets.html#budgets"><b>Budgets</b><small><span>Stop after a </span><mark>time</mark></small></a></li>');
    type('budgets');
    expect([at('search-status').textContent, at('search-results').children.length]).toEqual(['1 result', 1]);
    type('   ');
    expect(at('search-status').textContent).toBe('Type a word, such as an option or a language.');
    type('nothing');
    expect([at('search-status').textContent, at('search-results').children.length]).toEqual(['Nothing found.', 0]);
  });

  it('searches for what was typed while the index was loading', async () => {
    click(at('search-button'));
    type('budgets');
    expect([at('search-status').textContent, at('search-results').children.length]).toEqual(['Loading …', 0]);
    await settle();
    expect(at('search-results').children.length).toBe(1);
  });

  it('says when the index cannot be loaded, and tries again', async () => {
    load.mockRejectedValueOnce(new Error('offline'));
    click(at('search-button'));
    await settle();
    expect(at('search-status').textContent).toBe('The search could not be loaded.');
    at('search').close();
    click(at('search-button'));
    await settle();
    expect(load).toHaveBeenCalledTimes(2);
    expect(at('search-status').textContent).toBe('Type a word, such as an option or a language.');
  });

  it('opens the first result with Enter and closes', async () => {
    click(at('search-button'));
    await settle();
    const failed = vi.fn(event => event.preventDefault());
    addEventListener('error', failed);
    expect(press(at('search-text'), 'Enter').defaultPrevented).toBe(true);
    removeEventListener('error', failed);
    expect(failed).not.toHaveBeenCalled();
    expect(at('search').hasAttribute('open')).toBe(true);
    type('time');
    const followed = vi.fn(event => event.preventDefault());
    at('search-results').addEventListener('click', followed);
    expect(press(at('search-text'), 'x').defaultPrevented).toBe(false);
    expect(followed).not.toHaveBeenCalled();
    press(at('search-text'), 'Enter');
    expect(followed.mock.calls[0][0].target).toBe(at('search-results').querySelector('a'));
    expect(at('search').hasAttribute('open')).toBe(false);
  });

  it.each([
    ['/', {}, 1], ['k', { ctrlKey: true }, 1], ['k', { metaKey: true }, 1],
    ['k', {}, 0], ['/', { ctrlKey: true }, 0], ['/', { metaKey: true }, 0], ['/', { altKey: true }, 0], ['a', {}, 0], ['a', { ctrlKey: true }, 0],
  ])('key %s with %o opens it %i times', (key, more, times) => {
    const event = press(at('text'), key, more);
    expect([opened, event.defaultPrevented]).toEqual([times, times === 1]);
  });

  it('leaves / to a field that is typed in, and takes keys of the document itself', () => {
    press(page.querySelector('textarea'), '/');
    expect(opened).toBe(0);
    press(page.querySelector('textarea'), 'k', { ctrlKey: true });
    expect(opened).toBe(1);
    at('search').close();
    press(page, '/');
    expect(opened).toBe(2);
  });
});
