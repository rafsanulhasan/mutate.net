import { setUpCopy, setUpDemo, setUpMenu, setUpSearch, setUpTabs, setUpTheme } from './ui.js';

setUpTheme(document, () => localStorage, () => matchMedia('(prefers-color-scheme: dark)').matches);
setUpMenu(document);
setUpTabs(document);
setUpDemo(document);
setUpCopy(document, text => navigator.clipboard.writeText(text));
setUpSearch(document, async address => {
  const response = await fetch(address);
  return response.ok ? response.json() : Promise.reject(response);
});
