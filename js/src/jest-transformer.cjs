// Wraps each of the project's Jest transformers (babel-jest, ts-jest, ...): files under mutation get their
// instrumented code (every mutant in place behind the runtime switch) before the project's transformer compiles it.
// Its options are { base, baseOptions }: the wrapped transformer and its own options.
'use strict';

const { createHash } = require('node:crypto');

const state = globalThis[Symbol.for('mutate-net')];
if (!state) {
  throw new Error('The mutate.net Jest transformer only runs inside mutate-js.');
}

function createBase(modulePath, options) {
  const loaded = require(modulePath);
  const factory = loaded.createTransformer ?? loaded.default?.createTransformer;
  return typeof factory === 'function' ? factory.call(loaded.default ?? loaded, options) : (loaded.default ?? loaded);
}

function withBaseOptions(options, baseOptions) {
  return { ...options, transformerConfig: baseOptions };
}

module.exports = {
  createTransformer(options = {}) {
    // ts-jest type-checks each file; a mutant can be a type error (a literal type, say) while still being valid
    // JavaScript, and the check would fail the whole file. Mutation testing judges behaviour, not types.
    const baseOptions = /[\\/]ts-jest[\\/]/.test(options.base) ? { ...options.baseOptions, diagnostics: false } : options.baseOptions;
    const base = createBase(options.base, baseOptions);
    const instrument = (source, filename) => state.instrument(filename) ?? source;
    const transformer = {
      canInstrument: base.canInstrument,
      getCacheKey(source, filename, transformOptions) {
        const key = typeof base.getCacheKey === 'function'
          ? base.getCacheKey(source, filename, withBaseOptions(transformOptions, baseOptions))
          : createHash('sha256').update(source).update(filename).digest('hex');
        // The instrumented code depends on every file's mutants (ids are numbered across the project).
        return createHash('sha256').update(String(key)).update(state.salt).update(String(state.instrument(filename) !== undefined)).digest('hex');
      },
    };
    if (typeof base.process === 'function') {
      transformer.process = (source, filename, transformOptions) =>
        base.process(instrument(source, filename), filename, withBaseOptions(transformOptions, baseOptions));
    }

    if (typeof base.processAsync === 'function') {
      transformer.processAsync = (source, filename, transformOptions) =>
        base.processAsync(instrument(source, filename), filename, withBaseOptions(transformOptions, baseOptions));
    }

    return transformer;
  },
};
