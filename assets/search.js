/** Search over search.json, which has an entry for each heading of the documentation: { page, heading, url, text }. */

const words = query => query.toLowerCase().match(/\S+/g) ?? [];

/** How well a text has a word: 3 for the whole text, 2 for the start of a word in it, 1 anywhere, 0 not at all. */
export function match(text, word) {
  const lower = text.toLowerCase();
  if (lower === word) return 3;
  for (let at = lower.indexOf(word); at >= 0; at = lower.indexOf(word, at + 1)) {
    if (at === 0 || !/[\p{L}\p{N}]/u.test(lower[at - 1])) return 2;
  }
  return lower.includes(word) ? 1 : 0;
}

/** The entries that have every word of the query, best first. A heading counts more than a page's title, and that more than the text. */
export function search(entries, query, limit = 12) {
  const wanted = words(query);
  if (wanted.length === 0) return [];
  const found = [];
  for (const entry of entries) {
    let score = 0;
    const all = wanted.every(word => {
      const points = match(entry.heading, word) * 9 + match(entry.page, word) * 4 + match(entry.text, word);
      score += points;
      return points > 0;
    });
    if (all) found.push({ entry, score });
  }
  return found.sort((a, b) => b.score - a.score).slice(0, limit).map(result => result.entry);
}

/** The part of the text around the first word found, as pieces: { text, hit }. */
export function excerpt(text, query, length = 140) {
  const wanted = words(query);
  const lower = text.toLowerCase();
  const hits = wanted.map(word => lower.indexOf(word)).filter(at => at >= 0);
  const first = hits.length > 0 ? Math.min(...hits) : 0;
  const start = first <= 40 ? 0 : text.lastIndexOf(' ', first - 30) + 1;
  const part = text.slice(start, start + length);
  const pieces = [];
  let from = 0;
  while (from < part.length) {
    const next = wanted.map(word => ({ word, at: part.toLowerCase().indexOf(word, from) })).filter(hit => hit.at >= 0)
      .sort((a, b) => a.at - b.at || b.word.length - a.word.length)[0];
    const at = next ? next.at : part.length;
    if (at > from) pieces.push({ text: part.slice(from, at), hit: false });
    if (next) pieces.push({ text: part.slice(at, at + next.word.length), hit: true });
    from = next ? at + next.word.length : part.length;
  }
  if (start > 0) pieces.unshift({ text: '… ', hit: false });
  if (start + length < text.length) pieces.push({ text: ' …', hit: false });
  return pieces;
}
