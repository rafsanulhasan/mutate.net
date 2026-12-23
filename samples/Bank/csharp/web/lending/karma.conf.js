module.exports = (config) => {
  config.set({
    frameworks: ['jasmine'],
    plugins: [require('karma-jasmine'), require('karma-chrome-launcher')],
    reporters: ['dots'],
    browsers: ['HeadlessChrome'],
    customLaunchers: {
      // --no-sandbox lets Chrome run as root, as it does in most containers.
      HeadlessChrome: { base: 'ChromeHeadless', flags: ['--no-sandbox'] },
    },
  });
};
