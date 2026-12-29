<?php
// Runs PHPUnit for mutate.net. Written by mutate.net for each run; do not edit.
//
//   coverage <result file>               runs every test once and writes, per test, the mutants it reached
//   once <request file> <result file>    runs one request in this process
//   measure <request file> <result file> runs the tests once with PHPUnit's code coverage: the request is
//                                        {"tests": [ids] or null for all, "sources": [paths], "branches": bool}
//   serve <class list>                   loads the classes in the list, then answers requests: one JSON line each on
//                                        standard input, run in a fork of this process, one line back
//
// A request is {"mutant": id, "tests": [ids] or null for all, "hitLimit": n, "timeout": seconds,
// "strict": whether PHPUnit's exit code counts, since it was 0 without a mutant}, an answer
// {"status": "killed|survived|hit-limit|timeout|crashed", "test": id or null}. A test's id is Class::method.

error_reporting(E_ALL);
if ($argv[1] === 'measure' && function_exists('xdebug_set_filter')) {
    // Before any file is loaded: Xdebug follows a file for good, or never, as the filter was then. PHPUnit sets its own only after it
    // has loaded most of itself, and following every way through PHPUnit takes far longer than the tests.
    $sources = [];
    foreach (json_decode((string) file_get_contents($argv[2]), true)['sources'] as $source) {
        if (($source = realpath($source)) !== false) {
            $sources[] = is_dir($source) ? rtrim($source, DIRECTORY_SEPARATOR) . DIRECTORY_SEPARATOR : $source;
        }
    }

    if ($sources !== []) {
        xdebug_set_filter(XDEBUG_FILTER_CODE_COVERAGE, XDEBUG_PATH_INCLUDE, $sources);
    }
}

// PHPUnit loads this too, for a test in a process of its own.
define('PHPUNIT_COMPOSER_INSTALL', getcwd() . '/' . (getenv('MUTATE_AUTOLOAD') ?: 'vendor/autoload.php'));
require PHPUNIT_COMPOSER_INSTALL;

/** What happened in a PHPUnit run, for every version of PHPUnit. */
final class MutateNetRun
{
    /** @var array<string, array{class: string, method: string, file: string, passed: bool, duration: float, hits: array<int, int>, needs: list<string>, groups: list<string>}> */
    public array $tests = [];
    /** @var array<int, int> reached outside any test class */
    public array $static = [];
    /** @var array<string, array<int, int>> reached in setUpBeforeClass and tearDownAfterClass */
    public array $classes = [];
    public ?string $failed = null;
    public bool $broken = false;
    /** Called at the first failure. */
    public ?Closure $onFailure = null;
    private ?string $current = null;
    private ?string $class = null;
    private float $started = 0;

    public function enterClass(?string $class): void
    {
        $this->collect();
        $this->class = $class;
    }

    /**
     * @param list<string> $needs
     * @param list<string> $groups
     */
    public function start(string $class, string $method, string $file, array $needs, array $groups): void
    {
        $this->collect();
        $this->class = $class;
        $this->current = $class . '::' . $method;
        $this->tests[$this->current] ??= [
            'class' => $class, 'method' => $method, 'file' => $file, 'passed' => true, 'duration' => 0.0, 'hits' => [], 'needs' => $needs, 'groups' => $groups,
        ];
        $this->started = hrtime(true) / 1e9;
    }

    public function finish(): void
    {
        if ($this->current !== null) {
            $this->tests[$this->current]['duration'] += hrtime(true) / 1e9 - $this->started;
        }

        $this->collect();
        $this->current = null;
    }

    public function fail(?string $test): void
    {
        $this->broken = true;
        if ($test !== null && isset($this->tests[$test])) {
            $this->tests[$test]['passed'] = false;
        }

        $this->failed ??= $test;
        if ($this->onFailure !== null) {
            ($this->onFailure)();
        }
    }

    public function current(): ?string
    {
        return $this->current;
    }

    /** Gives what was reached since the last call to the test, the class or nobody. */
    private function collect(): void
    {
        $directory = getenv('MUTATE_COVERAGE_DIR');
        if ($directory === false || $directory === '') {
            return;
        }

        $all = [MutateNet::$hits];
        MutateNet::$hits = [];
        foreach (glob($directory . '/*.json') ?: [] as $file) {
            $all[] = json_decode((string) file_get_contents($file), true) ?: [];
            unlink($file);
        }

        foreach ($all as $hits) {
            foreach ($hits as $mutant => $count) {
                if ($this->current !== null) {
                    $into = &$this->tests[$this->current]['hits'];
                } elseif ($this->class !== null) {
                    $into = &$this->classes[$this->class];
                } else {
                    $into = &$this->static;
                }

                $into[$mutant] = ($into[$mutant] ?? 0) + $count;
                unset($into);
            }
        }
    }
}

if (class_exists(PHPUnit\TextUI\Application::class) && class_exists(PHPUnit\Event\Facade::class)) {
    /** PHPUnit 10 and later. */
    final class MutateNetTracer implements PHPUnit\Event\Tracer\Tracer
    {
        public function __construct(private MutateNetRun $run)
        {
        }

        public function trace(PHPUnit\Event\Event $event): void
        {
            if ($event instanceof PHPUnit\Event\Test\PreparationStarted) {
                $test = $event->test();
                if ($test instanceof PHPUnit\Event\Code\TestMethod) {
                    $needs = [];
                    $groups = [];
                    foreach ([...$test->metadata(), ...PHPUnit\Metadata\Parser\Registry::parser()->forClass($test->className())] as $metadata) {
                        if ($metadata->isGroup()) {
                            $groups[] = $metadata->groupName();
                        }

                        if ($metadata->isDependsOnMethod()) {
                            $needs[] = $metadata->className() . '::' . $metadata->methodName();
                        }
                    }

                    $this->run->start($test->className(), $test->methodName(), $test->file(), $needs, array_values(array_unique($groups)));
                }
            } elseif ($event instanceof PHPUnit\Event\Test\Finished) {
                $this->run->finish();
            } elseif ($event instanceof PHPUnit\Event\Test\Failed || $event instanceof PHPUnit\Event\Test\Errored) {
                $test = $event->test();
                $this->run->fail($test instanceof PHPUnit\Event\Code\TestMethod ? $test->className() . '::' . $test->methodName() : $test->id());
            } elseif ($event instanceof PHPUnit\Event\Test\BeforeFirstTestMethodErrored) {
                $this->run->fail(null);
            } elseif ($event instanceof PHPUnit\Event\TestSuite\Started && $event->testSuite() instanceof PHPUnit\Event\TestSuite\TestSuiteForTestClass) {
                $this->run->enterClass($event->testSuite()->className());
            } elseif ($event instanceof PHPUnit\Event\TestSuite\Finished && $event->testSuite() instanceof PHPUnit\Event\TestSuite\TestSuiteForTestClass) {
                $this->run->enterClass(null);
            }
        }
    }

    /** Which ways the code went, by Xdebug. */
    final class MutateNetWays
    {
        /** @var array<string, array<string, array{branches: array<int, array<string, mixed>>, paths: array{}}>> the functions, by file */
        public static array $functions = [];
        /** @var array<string, array<string, array<int, array<int, true>>>> the ways that were taken, by file, function, from and to */
        public static array $taken = [];

        /**
         * Adds what a test did.
         *
         * @param array<string, array<string, mixed>> $files what Xdebug tells
         */
        public static function add(array $files): void
        {
            foreach ($files as $file => $data) {
                foreach ($data['functions'] ?? [] as $function => $found) {
                    self::$functions[$file][$function] ??= ['branches' => [], 'paths' => []];
                    $known = &self::$functions[$file][$function]['branches'];
                    foreach ($found['branches'] as $id => $block) {
                        if (!isset($known[$id]) || $block['hit']) {
                            $known[$id] = $block;
                        }

                        foreach ($block['out_hit'] as $way => $hit) {
                            if ($hit) {
                                self::$taken[$file][$function][$id][$block['out'][$way]] = true;
                            }
                        }
                    }

                    unset($known);
                }
            }
        }

        /** The functions, for PHPUnit. It changes the names of closures and of methods from traits, which end in a brace. */
        public static function functions(string $file): array
        {
            $functions = [];
            foreach (self::$functions[$file] ?? [] as $function => $found) {
                $functions[str_ends_with($function, '}') ? $function . '#' : $function] = $found;
            }

            return $functions;
        }
    }

    /**
     * Xdebug for PHPUnit, which is told only the lines after each test. Given the ways too, it goes through every path of every function
     * after every test, which takes longer than the tests, and still keeps no ways.
     */
    final class MutateNetDriver extends SebastianBergmann\CodeCoverage\Driver\Driver
    {
        public function nameAndVersion(): string
        {
            return 'Xdebug ' . phpversion('xdebug');
        }

        public function canDetectDeadCode(): bool
        {
            return true;
        }

        public function isXdebug(): bool
        {
            return true;
        }

        public function start(): void
        {
            xdebug_start_code_coverage(XDEBUG_CC_UNUSED | XDEBUG_CC_DEAD_CODE | XDEBUG_CC_BRANCH_CHECK);
        }

        public function stop(): SebastianBergmann\CodeCoverage\Data\RawCodeCoverageData
        {
            $files = xdebug_get_code_coverage();
            xdebug_stop_code_coverage();
            MutateNetWays::add($files);
            return SebastianBergmann\CodeCoverage\Data\RawCodeCoverageData::fromXdebugWithoutPathCoverage(array_map(static fn (array $data): array => $data['lines'], $files));
        }
    }

    /** Puts MutateNetDriver in the place of PHPUnit's own driver, before the first test. */
    final class MutateNetDriverTracer implements PHPUnit\Event\Tracer\Tracer
    {
        public function trace(PHPUnit\Event\Event $event): void
        {
            if (!$event instanceof PHPUnit\Event\TestRunner\ExecutionStarted || !PHPUnit\Runner\CodeCoverage::instance()->isActive()) {
                return;
            }

            try {
                $runner = PHPUnit\Runner\CodeCoverage::instance();
                $theirs = $runner->codeCoverage();
                $ours = new SebastianBergmann\CodeCoverage\CodeCoverage(new MutateNetDriver(), $theirs->filter());
                foreach ((new ReflectionClass($ours))->getProperties() as $property) {
                    if (!$property->isStatic() && !$property->isReadOnly() && $property->isInitialized($theirs)) {
                        $property->setValue($ours, $property->getValue($theirs));
                    }
                }

                (new ReflectionProperty($runner, 'codeCoverage'))->setValue($runner, $ours);
            } catch (Throwable) {
                // A PHPUnit that is built another way keeps its driver, which tells no ways.
            }
        }
    }

    function mutate_net_phpunit(MutateNetRun $run, array $arguments): int
    {
        PHPUnit\Event\Facade::instance()->registerTracer(new MutateNetTracer($run));
        return (new PHPUnit\TextUI\Application())->run(['phpunit', '--do-not-cache-result', '--no-coverage', '--no-logging', '--no-output', ...$arguments]);
    }
} else {
    /** PHPUnit 9. */
    final class MutateNetListener implements PHPUnit\Framework\TestListener
    {
        public function __construct(private MutateNetRun $run)
        {
        }

        public function addError(PHPUnit\Framework\Test $test, Throwable $t, float $time): void
        {
            $this->run->fail($this->run->current());
        }

        public function addFailure(PHPUnit\Framework\Test $test, PHPUnit\Framework\AssertionFailedError $e, float $time): void
        {
            $this->run->fail($this->run->current());
        }

        public function addWarning(PHPUnit\Framework\Test $test, PHPUnit\Framework\Warning $e, float $time): void
        {
        }

        public function addIncompleteTest(PHPUnit\Framework\Test $test, Throwable $t, float $time): void
        {
        }

        public function addRiskyTest(PHPUnit\Framework\Test $test, Throwable $t, float $time): void
        {
        }

        public function addSkippedTest(PHPUnit\Framework\Test $test, Throwable $t, float $time): void
        {
        }

        public function startTestSuite(PHPUnit\Framework\TestSuite $suite): void
        {
            if (class_exists($suite->getName(), false)) {
                $this->run->enterClass($suite->getName());
            }
        }

        public function endTestSuite(PHPUnit\Framework\TestSuite $suite): void
        {
            if (class_exists($suite->getName(), false)) {
                $this->run->enterClass(null);
            }
        }

        public function startTest(PHPUnit\Framework\Test $test): void
        {
            if ($test instanceof PHPUnit\Framework\TestCase) {
                $needs = [];
                foreach ($test->requires() as $needed) {
                    if ($needed->isValid() && !$needed->targetIsClass()) {
                        $needs[] = $needed->getTarget();
                    }
                }

                $this->run->start(get_class($test), $test->getName(false), (string) (new ReflectionClass($test))->getFileName(), $needs, array_values(array_filter($test->getGroups(), static fn (string $group): bool => $group !== 'default')));
            }
        }

        public function endTest(PHPUnit\Framework\Test $test, float $time): void
        {
            $this->run->finish();
        }
    }

    final class MutateNetPrinter extends PHPUnit\TextUI\DefaultResultPrinter
    {
        public function write(string $buffer): void
        {
        }
    }

    final class MutateNetCommand extends PHPUnit\TextUI\Command
    {
        public function __construct(private MutateNetListener $listener)
        {
        }

        protected function createRunner(): PHPUnit\TextUI\TestRunner
        {
            $this->arguments['listeners'] = [$this->listener];
            return parent::createRunner();
        }
    }

    function mutate_net_phpunit(MutateNetRun $run, array $arguments): int
    {
        $command = new MutateNetCommand(new MutateNetListener($run));
        return $command->run(['phpunit', '--do-not-cache-result', '--no-coverage', '--no-logging', '--printer', 'MutateNetPrinter', ...$arguments], false);
    }
}

/**
 * A --filter for some tests, or for their classes when there are too many to name; null for all.
 *
 * @param list<string>|null $tests
 */
function mutate_net_filter(?array $tests): ?string
{
    if ($tests === null) {
        return null;
    }

    $classes = [];
    foreach ($tests as $test) {
        [$class, $method] = explode('::', $test, 2);
        $classes[$class][] = preg_quote($method, '/');
    }

    $named = [];
    foreach ($classes as $class => $methods) {
        $named[] = preg_quote($class, '/') . '::(?:' . implode('|', $methods) . ')';
    }

    $pattern = '/^(?:' . implode('|', $named) . ')(?: with data set .*)?$/s';
    if (strlen($pattern) > 30000) {
        $pattern = '/^(?:' . implode('|', array_map(static fn (string $class): string => preg_quote($class, '/'), array_keys($classes))) . ')::/';
    }

    return strlen($pattern) > 30000 ? null : $pattern;
}

/** Runs a request in this process and gives each answer to $answer; the first one counts. */
function mutate_net_request(array $request, Closure $answer): void
{
    $run = new MutateNetRun();
    $run->onFailure = static fn () => $answer(['status' => 'killed', 'test' => $run->failed]);
    MutateNet::$limit = $request['hitLimit'];
    MutateNet::$count = 0;
    MutateNet::$atLimit = static fn () => $answer(['status' => 'hit-limit', 'test' => null]);
    MutateNet::$active = $request['mutant'];
    putenv('MUTATE_ACTIVE=' . $request['mutant']);
    putenv('MUTATE_HIT_LIMIT=' . $request['hitLimit']);
    $arguments = ['--stop-on-error', '--stop-on-failure'];
    if (($filter = mutate_net_filter($request['tests'])) !== null) {
        array_push($arguments, '--filter', $filter);
    }

    $exit = mutate_net_phpunit($run, $arguments);
    // PHPUnit also fails a run for its warnings and the like, as the project's configuration has it; a mutant that leaves
    // no test to run broke a data provider.
    $broken = $run->broken || ($request['strict'] && $exit !== 0) || $run->tests === [];
    $answer(['status' => $broken ? 'killed' : 'survived', 'test' => $run->failed]);
}

/** Runs a request in a fork of this process. */
function mutate_net_fork(array $request): array
{
    [$ours, $theirs] = stream_socket_pair(STREAM_PF_UNIX, STREAM_SOCK_STREAM, 0);
    $child = pcntl_fork();
    if ($child === -1) {
        return ['status' => 'crashed', 'test' => null];
    }

    if ($child === 0) {
        fclose($ours);
        posix_setsid();
        // What the tests print must not mix with the answers.
        ob_start(static fn (): string => '', 1);
        mutate_net_request($request, static function (array $answer) use ($theirs): void {
            fwrite($theirs, json_encode($answer, JSON_INVALID_UTF8_SUBSTITUTE) . "\n");
            // At once: no destructors, no shutdown functions.
            posix_kill(getmypid(), SIGKILL);
        });
        exit(0);
    }

    fclose($theirs);
    $seconds = (int) $request['timeout'];
    $read = [$ours];
    $none = null;
    $ready = stream_select($read, $none, $none, $seconds, (int) (($request['timeout'] - $seconds) * 1e6));
    $line = $ready ? fgets($ours) : false;
    // It leads its own process group, with every process its tests started.
    posix_kill(-$child, SIGKILL);
    posix_kill($child, SIGKILL);
    pcntl_waitpid($child, $status);
    fclose($ours);
    if ($ready === 0) {
        return ['status' => 'timeout', 'test' => null];
    }

    return $line === false ? ['status' => 'crashed', 'test' => null] : json_decode($line, true);
}

/**
 * Reads what PHPUnit's coverage found: lines, branches when Xdebug told them, and functions and methods.
 *
 * @param object $coverage SebastianBergmann\CodeCoverage\CodeCoverage
 */
function mutate_net_measured(object $coverage, bool $branches): array
{
    // The ways that were taken; not known with PHPUnit 9.
    $taken = null;
    if ($branches && class_exists(MutateNetWays::class, false) && MutateNetWays::$functions !== []) {
        $taken = MutateNetWays::$taken;
        // PHPUnit leaves out what the project ignores. The lines it has already.
        $functions = [];
        foreach (array_keys($coverage->getData()->lineCoverage()) as $file) {
            $functions[$file] = ['lines' => [], 'functions' => MutateNetWays::functions($file)];
        }

        $coverage->append(SebastianBergmann\CodeCoverage\Data\RawCodeCoverageData::fromXdebugWithPathCoverage($functions), 'mutate.net');
    }

    $root = realpath(getcwd()) . DIRECTORY_SEPARATOR;
    $name = static fn (string $file): string => str_replace('\\', '/', str_starts_with($file, $root) ? substr($file, strlen($root)) : $file);
    $get = static fn (array|object $from, string $key): mixed => is_array($from) ? $from[$key] : $from->$key;
    $files = [];
    $unknown = 0;
    foreach ($coverage->getData()->lineCoverage() as $file => $lines) {
        $found = ['lines' => [], 'branches' => [], 'methods' => [], 'parts' => []];
        foreach ($lines as $line => $tests) {
            if ($tests !== null) {
                $found['lines'][] = [$line, $tests === [] ? 0 : 1];
            }
        }

        $files[$name($file)] = $found;
    }

    $named = [];
    foreach ($coverage->getReport() as $node) {
        if (!$node instanceof SebastianBergmann\CodeCoverage\Node\File) {
            continue;
        }

        $methods = $node->functions();
        $named += $methods;
        foreach ([...array_values($node->classes()), ...array_values($node->traits())] as $class) {
            array_push($methods, ...array_values($get($class, 'methods')));
        }

        foreach ($methods as $method) {
            if ($get($method, 'executableLines') > 0) {
                $files[$name($node->pathAsString())]['methods'][] = [(string) $get($method, 'startLine'), $get($method, 'executedLines') > 0 ? 1 : 0];
            }
        }
    }

    if ($branches) {
        // Xdebug finds the branches of a file when PHP loads it.
        $unknown = count(array_filter(array_diff_key($coverage->getData()->lineCoverage(), $coverage->getData()->functionCoverage())));
        $lines = $coverage->getData()->lineCoverage();
        foreach ($coverage->getData()->functionCoverage() as $file => $functions) {
            // A test that says what it covers counts for nothing else, and PHPUnit knows that of lines.
            $counts = static fn (int $line): bool => $taken === null || ($lines[$file][$line] ?? null) !== [];
            foreach ($functions as $function => $data) {
                $function = rtrim($function, '#');
                $closure = str_contains($function, '{closure');
                // Only of functions, methods and closures, not of code outside them.
                if (!$closure && !str_contains($function, '{trait-method') && (str_contains($function, '{') || (!str_contains($function, '->') && !isset($named[$function])))) {
                    continue;
                }

                $blocks = $get($data, 'branches');
                if ($closure) {
                    // PHPUnit does not count them. The line that one is in runs without it.
                    $start = min(array_map(static fn ($block): int => $get($block, 'line_start'), $blocks));
                    $end = max(array_map(static fn ($block): int => $get($block, 'line_end'), $blocks));
                    $ran = array_filter($blocks, static fn ($block): bool => $get($block, 'hit') !== [] && $counts($get($block, 'line_start'))) === [] ? 0 : 1;
                    $files[$name($file)]['methods'][] = [$function, $ran];
                    if ($start === $end) {
                        $files[$name($file)]['parts'][] = [$function, $start, $ran];
                    }
                }

                if ($taken === null) {
                    foreach ($blocks as $id => $block) {
                        $files[$name($file)]['branches'][] = ["$function:$id", $get($block, 'line_start'), $get($block, 'hit') === [] ? 0 : 1];
                    }

                    continue;
                }

                $went = $taken[$file][$function] ?? [];
                // A test in a process of its own tells only the paths it took.
                foreach ($get($data, 'paths') as $path) {
                    if ($get($path, 'hit') !== []) {
                        $steps = array_values($get($path, 'path'));
                        for ($i = 1; $i < count($steps); $i++) {
                            $went[$steps[$i - 1]][$steps[$i]] = true;
                        }
                    }
                }

                // PHP asks twice for one decision, such as whether a foreach has a first element and then a next one: a way was taken when
                // its block ran and one on the same line went there.
                $goals = [];
                foreach ($blocks as $id => $block) {
                    if (count(array_unique($get($block, 'out'))) > 1) {
                        $goals[$get($block, 'line_end')] = ($goals[$get($block, 'line_end')] ?? []) + ($went[$id] ?? []);
                    }
                }

                foreach ($blocks as $id => $block) {
                    $ways = array_unique($get($block, 'out'));
                    foreach (count($ways) > 1 ? $ways : [] as $to) {
                        $line = $get($block, 'line_end');
                        $files[$name($file)]['branches'][] = ["$function:$id>$to", $line, isset($went[$id], $goals[$line][$to]) && $counts($line) ? 1 : 0];
                    }
                }
            }
        }
    }

    $note = $unknown === 0 ? '' : "The branches of $unknown " . ($unknown === 1 ? 'file' : 'files') . ' are missing: no test loads ' . ($unknown === 1 ? 'it.' : 'them.');
    return ['note' => $note, 'branches' => $branches, 'files' => (object) $files];
}

[, $mode, $first] = $argv;
$second = $argv[3] ?? null;
$_SERVER['argv'] = $argv = ['phpunit'];
$_SERVER['argc'] = $argc = 1;
if ($mode === 'coverage') {
    $run = new MutateNetRun();
    // What the autoloader's files reached counts for no test.
    $run->enterClass(null);
    $before = hrtime(true);
    $exit = mutate_net_phpunit($run, []);
    $run->finish();
    $run->enterClass(null);
    $testClasses = array_flip(array_column($run->tests, 'class'));
    $classes = array_filter(
        [...get_declared_classes(), ...get_declared_interfaces(), ...get_declared_traits()],
        static fn (string $class): bool => !isset($testClasses[$class]) && !str_contains($class, '@') && !str_starts_with($class, 'MutateNet') && !(new ReflectionClass($class))->isInternal(),
    );
    file_put_contents($first, json_encode([
        'tests' => $run->tests,
        'static' => (object) $run->static,
        'classes' => $run->classes,
        'exit' => $exit,
        'broken' => $run->broken,
        'loaded' => array_values($classes),
    ], JSON_INVALID_UTF8_SUBSTITUTE | JSON_THROW_ON_ERROR));
} elseif ($mode === 'measure') {
    $request = json_decode((string) file_get_contents($first), true);
    $report = $second . '.php';
    $arguments = ['phpunit', '--do-not-cache-result', '--coverage-php', $report];
    foreach ($request['sources'] as $source) {
        array_push($arguments, '--coverage-filter', $source);
    }

    if ($request['branches']) {
        // Also for tests in a process of their own, which have PHPUnit's driver.
        $arguments[] = '--path-coverage';
        if (class_exists(MutateNetDriverTracer::class, false)) {
            PHPUnit\Event\Facade::instance()->registerTracer(new MutateNetDriverTracer());
        }
    }

    if (($filter = mutate_net_filter($request['tests'])) !== null) {
        array_push($arguments, '--filter', $filter);
    }

    // A test may end the process, and older versions of PHPUnit do.
    register_shutdown_function(static function () use ($report, $second, $request): void {
        if (is_file($report)) {
            file_put_contents($second, json_encode(mutate_net_measured(require $report, $request['branches']), JSON_INVALID_UTF8_SUBSTITUTE | JSON_THROW_ON_ERROR));
        }
    });
    class_exists(PHPUnit\TextUI\Application::class) ? (new PHPUnit\TextUI\Application())->run($arguments) : (new PHPUnit\TextUI\Command())->run($arguments, false);
} elseif ($mode === 'once') {
    $request = json_decode((string) file_get_contents($first), true);
    mutate_net_request($request, static function (array $answer) use ($second): void {
        if (!file_exists($second)) {
            file_put_contents($second, json_encode($answer, JSON_INVALID_UTF8_SUBSTITUTE));
        }
    });
} else {
    foreach (json_decode((string) file_get_contents($first), true) as $class) {
        try {
            class_exists($class);
        } catch (Throwable) {
            // The tests load it another way.
        }
    }

    gc_collect_cycles();
    fwrite(STDOUT, "\n@@mutate {\"ready\":true}\n");
    while (($line = fgets(STDIN)) !== false) {
        fwrite(STDOUT, "\n@@mutate " . json_encode(mutate_net_fork(json_decode($line, true))) . "\n");
    }
}
