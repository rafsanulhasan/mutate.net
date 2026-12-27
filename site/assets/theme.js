// Runs before the page is drawn, so that a chosen theme does not flash. ui.js has the button.
try {
  const theme = localStorage.getItem('theme');
  if (theme === 'dark' || theme === 'light') document.documentElement.dataset.theme = theme;
} catch { /* No storage: the system's theme is used. */ }
