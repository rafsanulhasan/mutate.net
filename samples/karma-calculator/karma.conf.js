module.exports = (config) => {
  config.set({
    frameworks: ['jasmine'],
    files: ['test/**/*.test.ts'],
    preprocessors: { 'test/**/*.test.ts': ['esbuild'] },
    reporters: ['progress'],
    browsers: ['HeadlessChrome'],
    customLaunchers: {
      // --no-sandbox lets Chrome run as root, as it does in most containers.
      HeadlessChrome: { base: 'ChromeHeadless', flags: ['--no-sandbox'] },
    },
    singleRun: true,
  });
};
