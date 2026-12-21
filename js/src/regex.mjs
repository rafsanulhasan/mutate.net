// Mutations of a JavaScript regular expression pattern: anchors, quantifiers, character classes, shorthands (\d),
// Unicode properties, capture groups and lookarounds, the same set as the C# regex mutators
// (src/Mutate.CSharp/Mutators/RegexPatternMutations.cs). Each one is a text edit of the pattern, so everything it does
// not touch stays as written; a result that is not a valid regular expression with the same flags is dropped.
//
// The Rust engine has the same algorithm in rust/mutate-js-core/src/regex.rs: keep the two in step, as both engines
// must find the same mutants. The pattern is walked by code point in both.

export const regexCatalog = [
  { id: 'regex.anchor-removal', description: 'remove an anchor (^, $, \\b, \\B)' },
  { id: 'regex.quantifier-removal', description: 'remove a quantifier (a+ to a)' },
  { id: 'regex.quantifier-to-lazy', description: 'greedy quantifier to lazy (a+ to a+?)' },
  { id: 'regex.quantifier-quantity', description: "change a quantifier's bounds (a{1,3} to a{2,3}, a+ to a{2,})" },
  { id: 'regex.class-negation', description: '[abc] to [^abc] and back' },
  { id: 'regex.class-child-removal', description: 'remove one member of a character class ([abc] to [bc])' },
  { id: 'regex.class-to-any', description: '[abc] to [\\w\\W]' },
  { id: 'regex.class-range', description: 'narrow or widen a range ([a-z] to [b-z])' },
  { id: 'regex.shorthand-negation', description: '\\d to \\D, \\w to \\W, \\s to \\S and back' },
  { id: 'regex.shorthand-to-any', description: '\\d to [\\d\\D]' },
  { id: 'regex.shorthand-nullification', description: '\\d to d' },
  { id: 'regex.unicode-negation', description: '\\p{L} to \\P{L} and back (u and v flags)' },
  { id: 'regex.group-to-noncapturing', description: '(a) to (?:a)' },
  { id: 'regex.lookaround-negation', description: '(?=a) to (?!a), (?<=a) to (?<!a) and back' },
];

class Unsupported extends Error {}

function parses(pattern, flags) {
  try {
    new RegExp(pattern, flags);
    return true;
  } catch {
    return false;
  }
}

const isDigit = (c) => c !== undefined && c >= '0' && c <= '9';
const isHex = (c) => c !== undefined && /^[0-9A-Fa-f]$/.test(c);
const isAsciiAlphanumeric = (cp) => (cp >= 0x30 && cp <= 0x39) || (cp >= 0x41 && cp <= 0x5a) || (cp >= 0x61 && cp <= 0x7a);

/**
 * Every mutation of `pattern` that is still a valid regular expression with `flags`, as { id, pattern } in pattern
 * order. `literal` is true for the body of a /regex/ literal, which cannot be empty or start with `*`.
 * Patterns the parser does not follow (modifiers, v-flag set operations, duplicate group names) give none.
 */
export function mutatePattern(pattern, flags, literal) {
  const result = [];
  if (pattern.length === 0 || !parses(pattern, flags)) return result;
  const chars = Array.from(pattern);
  const edits = parse(chars, flags.includes('u') || flags.includes('v'), flags.includes('v'));
  if (!edits) return result;

  const seen = new Set([pattern]);
  for (const edit of edits) {
    const mutated = chars.slice(0, edit.start).join('') + edit.text + chars.slice(edit.start + edit.length).join('');
    if (literal && (mutated.length === 0 || mutated.startsWith('*'))) continue;
    if (seen.has(mutated)) continue;
    seen.add(mutated);
    if (parses(mutated, flags)) result.push({ id: edit.id, pattern: mutated });
  }

  return result;
}

/** A single pass over the pattern (an array of code points) that records edits as it recognizes each construct. */
function parse(cs, unicode, sets) {
  const edits = [];
  const names = new Set();
  let pos = 0;
  const at = (text) => cs.slice(pos, pos + text.length).join('') === text;
  const slice = (start, end) => cs.slice(start, end).join('');
  const add = (start, length, text, id) => edits.push({ start, length, text, id });
  const indexOf = (c, from) => {
    for (let i = from; i < cs.length; i++) if (cs[i] === c) return i;
    return -1;
  };

  function sequence(topLevel) {
    while (pos < cs.length) {
      const c = cs[pos];
      if (c === ')') {
        if (topLevel) throw new Unsupported();
        return;
      }

      if (c === '|') {
        pos++;
        continue;
      }

      if (c === '^' || c === '$') {
        add(pos, 1, '', 'regex.anchor-removal');
        pos++;
        continue;
      }

      if (!atom()) continue; // an anchor: nothing to quantify
      quantifier();
    }
  }

  /** Parses one atom; false when it cannot take a quantifier. */
  function atom() {
    switch (cs[pos]) {
      case '\\':
        return escape(false);
      case '[':
        characterClass();
        return true;
      case '(':
        group();
        return true;
      default:
        pos++;
        return true;
    }
  }

  function group() {
    const start = pos;
    pos++; // (
    if (cs[pos] === '?') {
      pos++;
      if (pos >= cs.length) throw new Unsupported();
      const c = cs[pos];
      if (c === '=' || c === '!') {
        add(pos, 1, c === '=' ? '!' : '=', 'regex.lookaround-negation');
        pos++;
      } else if (at('<=') || at('<!')) {
        add(pos + 1, 1, cs[pos + 1] === '=' ? '!' : '=', 'regex.lookaround-negation');
        pos += 2;
      } else if (c === '<') {
        // A named group: its name is how the code reads it, so it stays.
        const end = indexOf('>', pos + 1);
        if (end < 0) throw new Unsupported();
        const name = slice(pos + 1, end);
        if (names.has(name)) throw new Unsupported();
        names.add(name);
        pos = end + 1;
      } else if (c === ':') {
        pos++;
      } else {
        throw new Unsupported(); // modifiers, (?i:...)
      }
    } else {
      add(start, 1, '(?:', 'regex.group-to-noncapturing');
    }

    sequence(false);
    if (pos >= cs.length) throw new Unsupported();
    pos++; // )
  }

  /** Parses an escape; false for the anchors \b and \B. */
  function escape(inClass) {
    const start = pos;
    pos++;
    if (pos >= cs.length) throw new Unsupported();
    const c = cs[pos];
    pos++;
    switch (c) {
      case 'b':
      case 'B':
        if (inClass) return true;
        add(start, 2, '', 'regex.anchor-removal');
        return false;
      case 'd': case 'D': case 'w': case 'W': case 's': case 'S': {
        const flipped = c === c.toLowerCase() ? c.toUpperCase() : c.toLowerCase();
        add(start, 2, '\\' + flipped, 'regex.shorthand-negation');
        add(start, 2, c, 'regex.shorthand-nullification');
        if (!inClass) add(start, 2, `[\\${c}\\${flipped}]`, 'regex.shorthand-to-any');
        return true;
      }
      case 'p':
      case 'P': {
        if (!unicode) return true; // without u or v, \p is the letter p
        const end = cs[pos] === '{' ? indexOf('}', pos) : -1;
        if (end < 0) throw new Unsupported();
        pos = end + 1;
        add(start, end + 1 - start, (c === 'p' ? '\\P' : '\\p') + slice(start + 2, end + 1), 'regex.unicode-negation');
        return true;
      }
      case 'k':
        if (cs[pos] === '<') {
          const end = indexOf('>', pos + 1);
          if (end < 0) throw new Unsupported();
          pos = end + 1;
        }

        return true;
      case 'x':
        if (isHex(cs[pos]) && isHex(cs[pos + 1])) pos += 2;
        return true;
      case 'u':
        if (unicode && cs[pos] === '{') {
          const end = indexOf('}', pos);
          if (end < 0) throw new Unsupported();
          pos = end + 1;
        } else if ([0, 1, 2, 3].every((i) => isHex(cs[pos + i]))) {
          pos += 4;
        }

        return true;
      case 'c':
        if (cs[pos] !== undefined && /^[A-Za-z]$/.test(cs[pos])) pos++;
        return true;
      default:
        if (isDigit(c)) {
          while (isDigit(cs[pos])) pos++;
        }

        return true;
    }
  }

  function characterClass() {
    const start = pos;
    pos++; // [
    const negated = cs[pos] === '^';
    if (negated) pos++;
    const children = [];
    for (;;) {
      if (pos >= cs.length) throw new Unsupported();
      if (cs[pos] === ']') break;
      // v-flag nested classes, set operations and string literals are not followed.
      if (sets && (cs[pos] === '[' || at('&&') || at('--') || at('\\q'))) throw new Unsupported();
      const itemStart = pos;
      const low = classCharacter();
      if (low !== null && pos + 1 < cs.length && cs[pos] === '-' && cs[pos + 1] !== ']') {
        if (sets && cs[pos + 1] === '-') throw new Unsupported();
        const highStart = pos + 1;
        pos++;
        const high = classCharacter();
        if (high !== null) rangeEdits(itemStart, low, highStart, high);
      }

      children.push([itemStart, pos - itemStart]);
    }

    pos++; // ]
    const text = slice(start, pos);
    add(start + 1, negated ? 1 : 0, negated ? '' : '^', 'regex.class-negation');
    if (children.length > 1) {
      for (const [childStart, childLength] of children) add(childStart, childLength, '', 'regex.class-child-removal');
    }

    if (text !== '[\\w\\W]' && text !== '[\\W\\w]') add(start, pos - start, '[\\w\\W]', 'regex.class-to-any');
  }

  /** Parses one class member; its code point when it is a single literal character, else null. */
  function classCharacter() {
    const c = cs[pos];
    if (c !== '\\') {
      pos++;
      return c.codePointAt(0);
    }

    // Escapes (\d, \-, \x41, ...) are kept out of range edits, which change one character of text.
    escape(true);
    return null;
  }

  /** a-z to b-z, a-y, ...: each end moves by one, to an ASCII letter or digit, as long as the range stays valid. */
  function rangeEdits(lowStart, low, highStart, high) {
    for (const offset of [-1, 1]) {
      const newLow = low + offset;
      if (newLow <= high && isAsciiAlphanumeric(newLow)) add(lowStart, 1, String.fromCodePoint(newLow), 'regex.class-range');
      const newHigh = high + offset;
      if (low <= newHigh && isAsciiAlphanumeric(newHigh)) add(highStart, 1, String.fromCodePoint(newHigh), 'regex.class-range');
    }
  }

  /** Reads ASCII digits at `pos`; their value, or null when there are none or too many to change safely. */
  function number() {
    const start = pos;
    while (isDigit(cs[pos])) pos++;
    return pos === start || pos - start > 9 ? null : Number(slice(start, pos));
  }

  /** The bounds of a {n}, {n,} or {n,m} quantifier at `pos`, or null when the brace is a literal. */
  function braces() {
    const saved = pos;
    pos++; // {
    const min = number();
    let max = min;
    let comma = false;
    if (min !== null && cs[pos] === ',') {
      comma = true;
      pos++;
      max = isDigit(cs[pos]) ? number() : undefined;
    }

    if (min === null || max === null || cs[pos] !== '}') {
      pos = saved;
      return null;
    }

    pos++; // }
    return { min, max: max ?? null, comma };
  }

  function quantifier() {
    if (pos >= cs.length) return;
    const start = pos;
    let min;
    let max = null;
    let bounded = false;
    let comma = false;
    switch (cs[pos]) {
      case '*':
        min = 0;
        pos++;
        break;
      case '+':
        min = 1;
        pos++;
        break;
      case '?':
        min = 0;
        max = 1;
        pos++;
        break;
      case '{': {
        const b = braces();
        if (!b) return; // a literal '{'
        ({ min, max, comma } = b);
        bounded = true;
        break;
      }
      default:
        return;
    }

    const quantifierLength = pos - start;
    const lazy = cs[pos] === '?';
    if (lazy) pos++;
    add(start, pos - start, '', 'regex.quantifier-removal');
    if (!lazy) add(pos, 0, '?', 'regex.quantifier-to-lazy');

    // {n} has one count: its neighbours would change what it means, not its bounds.
    if (bounded && !comma) return;
    const variants = [];
    if (max === null) {
      if (min > 0) variants.push([min - 1, null]);
      variants.push([min + 1, null]);
    } else {
      for (const [l, h] of [[min - 1, max], [min + 1, max], [min, max - 1], [min, max + 1]]) {
        if (l >= 0 && h >= 0 && l <= h) variants.push([l, h]);
      }
    }

    for (const [l, h] of variants) add(start, quantifierLength, h === null ? `{${l},}` : `{${l},${h}}`, 'regex.quantifier-quantity');
  }

  try {
    sequence(true);
    return pos === cs.length ? edits : null;
  } catch (error) {
    if (error instanceof Unsupported) return null;
    throw error;
  }
}

/** The source text of a string literal holding `value`, quoted with `quote` (' or "). */
export function quoteString(value, quote) {
  let out = quote;
  for (const ch of value) {
    const cp = ch.codePointAt(0);
    if (ch === '\\') out += '\\\\';
    else if (ch === quote) out += '\\' + quote;
    else if (ch === '\n') out += '\\n';
    else if (ch === '\r') out += '\\r';
    else if (ch === '\t') out += '\\t';
    else if (cp === 0x2028 || cp === 0x2029) out += '\\u' + cp.toString(16).toUpperCase();
    else if (cp < 0x20 || cp === 0x7f) out += '\\x' + cp.toString(16).toUpperCase().padStart(2, '0');
    else out += ch;
  }

  return out + quote;
}
