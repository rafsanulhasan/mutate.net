import { readFileSync } from 'node:fs';
import { beforeEach, describe, expect, it, vi } from 'vitest';

const flush = () => new Promise(resolve => { setTimeout(resolve, 0); });

/** Runs the two scripts that a page loads, as the browser does. */
describe('theme.js', () => {
  const run = async value => {
    vi.resetModules();
    delete document.documentElement.dataset.theme;
    vi.stubGlobal('localStorage', typeof value === 'function' ? { getItem: value } : { getItem: name => (name === 'theme' ? value : 'dark') });
    await import('../assets/theme.js');
    vi.unstubAllGlobals();
    return document.documentElement.dataset.theme;
  };

  it('sets a theme that was chosen, and nothing else', async () => {
    expect(await run('dark')).toBe('dark');
    expect(await run('light')).toBe('light');
    expect(await run('pink')).toBeUndefined();
    expect(await run(null)).toBeUndefined();
    expect(await run(() => { throw new Error('blocked'); })).toBeUndefined();
  });
});

describe('site.js', () => {
  beforeEach(() => {
    vi.resetModules();
    delete document.documentElement.dataset.theme;
    document.documentElement.dataset.root = '';
    const layout = readFileSync('layout.html', 'utf8');
    document.body.innerHTML = `${layout.slice(layout.indexOf('<body'))}<div id="menu"></div><div class="code"><code>x</code></div>
      <div class="tabs" hidden><button role="tab" aria-controls="p"></button></div><div id="p"></div>
      <div id="demo"><div class="mutants"><button aria-pressed="true" data-line="1" data-unit="" data-all=""></button></div><div class="verdict"><b></b><span></span></div><label hidden><input id="integration" type="checkbox"></label></div>`;
    document.getElementById('search').showModal = () => {};
    vi.stubGlobal('matchMedia', query => ({ matches: query === '(prefers-color-scheme: dark)' }));
  });

  it('sets up everything on the page', async () => {
    const fetch = vi.fn().mockResolvedValue({ ok: true, json: () => Promise.resolve([]) });
    const writeText = vi.fn().mockResolvedValue();
    const setItem = vi.fn();
    vi.stubGlobal('fetch', fetch);
    vi.stubGlobal('localStorage', { setItem });
    vi.stubGlobal('navigator', { clipboard: { writeText } });
    await import('../assets/site.js');

    expect(['theme-button', 'menu-button', 'search-button'].map(id => document.getElementById(id).hidden)).toEqual([false, false, false]);
    expect([document.querySelector('.tabs').hidden, document.querySelector('label').hidden]).toEqual([false, false]);
    expect(document.getElementById('theme-button').textContent).toBe('Light');
    document.getElementById('theme-button').click();
    expect(setItem).toHaveBeenCalledWith('theme', 'light');
    document.querySelector('.copy').click();
    expect(writeText).toHaveBeenCalledWith('x');
    document.getElementById('search-button').click();
    await flush();
    expect(fetch).toHaveBeenCalledWith('search.json');
    expect(document.getElementById('search-status').textContent).toBe('Type a word, such as an option or a language.');
  });

  it('takes an answer that is no success as a failure', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 404, json: () => Promise.resolve([]) }));
    await import('../assets/site.js');
    document.getElementById('search-button').click();
    await flush();
    expect(document.getElementById('search-status').textContent).toBe('The search could not be loaded.');
  });
});
