<?php
// Runs PHPUnit for mutate.net. Written by mutate.net for each run; do not edit.
//
//   coverage <result file>               runs every test once and writes, per test, the mutants it reached
//   once <request file> <result file>    runs one request in this process
//   measure <request file> <result file> runs the tests once with PHPUnit's code coverage: the request is
//                                        {"tests": [ids] or null for all, "sources": [paths], "branches": bool}
//   serve <class list> <test list>       loads the classes in the list and starts PHPUnit up to its first test, then
//                                        answers requests: one JSON line each on standard input, run in a fork of this
//                                        process, one line back. Forks run side by side.
//   bare <class list> <test list>        does the same with PHPUnit started in each fork, for mutants in code that
//                                        runs while a file is loaded: the list has no classes of the project
//
// A request is {"mutant": id, "tests": [ids] or null for all, "hitLimit": n, "limitOfOthers": n, "memory": bytes, "timeout": seconds,
// "strict": whether PHPUnit's exit code counts, since it was 0 without a mutant}, an answer
// {"status": "killed|survived|hit-limit|endless-loop|memory-limit|timeout|crashed", "test": id or null}. A test's id is Class::method. While
// serving, a request has an "id" that comes back in its answer, and its tests are positions in the test list.
//
// The server's first line says {"ready": true, "warm": whether its forks start with PHPUnit ready, "fixed": the
// mutants that its forks cannot run, since it has run their code or used their values itself}.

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

if ($argv[1] === 'cold') {
    // Counts what runs before there is a fork: no fork can run those mutants.
    MutateNet::$active = -1;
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
    /** Called once, with the whole suite, before its first test. */
    public ?Closure $onSuite = null;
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

    /** The whole suite is about to run. */
    public function suite(object $suite): void
    {
        [$call, $this->onSuite] = [$this->onSuite, null];
        if ($call !== null) {
            $call($suite);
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
            if ($this->run->onSuite !== null && $event instanceof PHPUnit\Event\TestSuite\Started) {
                // The event has a copy; the suite itself is what is running.
                foreach (debug_backtrace(DEBUG_BACKTRACE_PROVIDE_OBJECT | DEBUG_BACKTRACE_IGNORE_ARGS) as $frame) {
                    if (($frame['object'] ?? null) instanceof PHPUnit\Framework\TestSuite) {
                        $this->run->suite($frame['object']);
                        break;
                    }
                }
            }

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
     * PHPUnit's driver, Xdebug or PCOV, which tells PHPUnit of a line only until a test has covered it: PHPUnit keeps the tests of every line,
     * and the report only needs to know whether there is one.
     *
     * With Xdebug, PHPUnit is told only the lines. Given the ways too, it goes through every path of every function after every test, which
     * takes longer than the tests, and still keeps no ways.
     */
    final class MutateNetDriver extends SebastianBergmann\CodeCoverage\Driver\Driver
    {
        // Static, since PHPUnit writes its driver into the report.
        public static bool $branches = false;
        public static ?SebastianBergmann\CodeCoverage\Driver\Driver $theirs = null;
        public static ?SebastianBergmann\CodeCoverage\CodeCoverage $coverage = null;

        public function nameAndVersion(): string
        {
            return self::$theirs?->nameAndVersion() ?? '';
        }

        public function canDetectDeadCode(): bool
        {
            return self::$branches;
        }

        public function isXdebug(): bool
        {
            return self::$branches;
        }

        public function start(): void
        {
            self::$branches ? xdebug_start_code_coverage(XDEBUG_CC_UNUSED | XDEBUG_CC_DEAD_CODE | XDEBUG_CC_BRANCH_CHECK) : self::$theirs->start();
        }

        public function stop(): SebastianBergmann\CodeCoverage\Data\RawCodeCoverageData
        {
            if (self::$branches) {
                $files = xdebug_get_code_coverage();
                xdebug_stop_code_coverage();
                MutateNetWays::add($files);
                $lines = array_map(static fn (array $data): array => $data['lines'], $files);
                unset($files);
            } else {
                $lines = self::$theirs->stop()->lineCoverage();
            }

            $covered = self::$coverage->getData(true)->lineCoverage();
            foreach ($lines as $file => $ran) {
                foreach ($ran as $line => $state) {
                    if ($state > 0 && !empty($covered[$file][$line])) {
                        $lines[$file][$line] = -1;
                    }
                }
            }

            return SebastianBergmann\CodeCoverage\Data\RawCodeCoverageData::fromXdebugWithoutPathCoverage($lines);
        }
    }

    /** Puts MutateNetDriver in the place of PHPUnit's own driver, before the first test. */
    final class MutateNetDriverTracer implements PHPUnit\Event\Tracer\Tracer
    {
        public function __construct(private bool $branches)
        {
        }

        public function trace(PHPUnit\Event\Event $event): void
        {
            if (!$event instanceof PHPUnit\Event\TestRunner\ExecutionStarted || !PHPUnit\Runner\CodeCoverage::instance()->isActive()) {
                return;
            }

            try {
                $runner = PHPUnit\Runner\CodeCoverage::instance();
                $theirs = $runner->codeCoverage();
                $ours = new SebastianBergmann\CodeCoverage\CodeCoverage(new MutateNetDriver(), $theirs->filter());
                MutateNetDriver::$branches = $this->branches;
                MutateNetDriver::$theirs = (new ReflectionProperty($theirs, 'driver'))->getValue($theirs);
                MutateNetDriver::$coverage = $ours;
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
            $this->run->suite($suite);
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

/** Makes a request's mutant active, and gives the answer to $answer at the first failure. */
function mutate_net_begin(MutateNetRun $run, array $request, Closure $answer): void
{
    $run->onFailure = static fn () => $answer(['status' => 'killed', 'test' => $run->failed]);
    MutateNet::$limit = $request['hitLimit'];
    MutateNet::$count = 0;
    MutateNet::$limitOfOthers = $request['limitOfOthers'];
    MutateNet::$others = 0;
    MutateNet::$atLimit = static fn (string $status) => $answer(['status' => $status, 'test' => null]);
    MutateNet::$active = $request['mutant'];
    MutateNet::$constant = $request['mutant'];
    putenv('MUTATE_ACTIVE=' . $request['mutant']);
    putenv('MUTATE_CONSTANT=' . $request['mutant']);
    putenv('MUTATE_HIT_LIMIT=' . $request['hitLimit']);
    putenv('MUTATE_LIMIT_OF_OTHERS=' . $request['limitOfOthers']);
    if ($request['memory'] > 0) {
        // A loop that fills an array would take the memory of the whole computer before it reaches the hit limit.
        ini_set('memory_limit', (string) max($request['memory'], memory_get_usage(true) + $request['memory'] / 2));
        register_shutdown_function(static function () use ($answer): void {
            if (str_starts_with(error_get_last()['message'] ?? '', 'Allowed memory size of ')) {
                ini_set('memory_limit', '-1');
                $answer(['status' => 'memory-limit', 'test' => null]);
            }
        });
    }
}

/** The answer when PHPUnit has run to its end. */
function mutate_net_end(MutateNetRun $run, array $request, int $exit, Closure $answer): void
{
    // PHPUnit also fails a run for its warnings and the like, as the project's configuration has it; a mutant that leaves
    // no test to run broke a data provider.
    $broken = $run->broken || ($request['strict'] && $exit !== 0) || $run->tests === [];
    $answer(['status' => $broken ? 'killed' : 'survived', 'test' => $run->failed]);
}

/** Runs a request in this process and gives each answer to $answer; the first one counts. */
function mutate_net_request(array $request, Closure $answer): void
{
    $run = new MutateNetRun();
    mutate_net_begin($run, $request, $answer);
    $arguments = ['--stop-on-error', '--stop-on-failure'];
    if (($filter = mutate_net_filter($request['tests'])) !== null) {
        array_push($arguments, '--filter', $filter);
    }

    mutate_net_end($run, $request, mutate_net_phpunit($run, $arguments), $answer);
}

/**
 * Leaves only the wanted tests in a suite, and returns whether there are any.
 *
 * @param array<string, int> $wanted the tests' ids as keys
 */
function mutate_net_keep(PHPUnit\Framework\TestSuite $suite, array $wanted): bool
{
    $kept = [];
    foreach ($suite->tests() as $test) {
        if ($test instanceof PHPUnit\Framework\TestSuite) {
            $keep = mutate_net_keep($test, $wanted);
        } else {
            $keep = $test instanceof PHPUnit\Framework\TestCase
                && isset($wanted[$test::class . '::' . (method_exists($test, 'nameWithDataSet') ? $test->name() : $test->getName(false))]);
        }

        if ($keep) {
            $kept[] = $test;
        }
    }

    $suite->setTests($kept);
    return $kept !== [];
}

/** The files and connections this process has open, besides its pipes and devices. */
function mutate_net_open(): array
{
    $open = [];
    foreach (@scandir('/dev/fd') ?: [] as $name) {
        $target = @readlink('/dev/fd/' . $name);
        // Where the system does not say what it is, any will do.
        if (is_numeric($name) && ($target === false ? PHP_OS_FAMILY !== 'Linux' : !preg_match('~^(?:/dev/|/proc/|pipe:|anon_inode:)~', $target))) {
            $open[$name] = $target;
        }
    }

    return $open;
}

/**
 * Whether forks may share what was done before the first test. Every run of the tests expects its own: a connection that
 * several processes use mixes up their answers, and a folder made once is not clean for the second.
 */
function mutate_net_is_shareable(array $before): bool
{
    if (array_diff_key(mutate_net_open(), $before) !== []) {
        return false;
    }

    $root = getcwd() . DIRECTORY_SEPARATOR;
    $vendor = dirname(PHPUNIT_COMPOSER_INSTALL) . DIRECTORY_SEPARATOR;
    $own = '~TEST_TOKEN|(?<![>:$\w])(?:getmypid|uniqid|tempnam|tmpfile|sys_get_temp_dir|mkdir|touch|copy|file_put_contents|fopen|proc_open|popen|shell_exec|exec|system|passthru|mysqli_connect|register_shutdown_function)\s*\(|new\s+\\?(?:PDO|mysqli|Redis|SplFileObject)\b~';
    foreach (get_included_files() as $file) {
        if (!str_starts_with($file, $root) || str_starts_with($file, $vendor)) {
            continue;
        }

        $text = (string) file_get_contents($file);
        // Before the first test, only the bootstrap file and data providers have run.
        $isClass = preg_match('~^\s*(?:(?:abstract|final|readonly)\s+)*(?:class|interface|trait|enum)\s+\w~mi', $text) === 1;
        if ((!$isClass || stripos($text, 'dataProvider') !== false || stripos($text, 'TestWith') !== false) && preg_match($own, $text)) {
            return false;
        }
    }

    return true;
}

/**
 * Answers requests, each in a fork of this process; as many run side by side as were sent.
 *
 * @param resource     $in    where requests come from
 * @param resource     $out   where answers go
 * @param list<string> $tests every test
 * @return array{array, Closure}|null in a fork: its request, and what takes its answer; null when there are no more requests
 */
function mutate_net_serve($in, $out, array $tests, bool $warm): ?array
{
    gc_collect_cycles();
    fwrite($out, "\n@@mutate " . json_encode(['ready' => true, 'warm' => $warm, 'fixed' => [...MutateNet::$fixed, ...array_keys(MutateNet::$hits)]]) . "\n");
    $running = [];
    $say = static function (int $child, array $answer) use (&$running, $out): void {
        // It leads its own process group, with every process its tests started.
        posix_kill(-$child, SIGKILL);
        posix_kill($child, SIGKILL);
        pcntl_waitpid($child, $status);
        fclose($running[$child]['from']);
        fwrite($out, "\n@@mutate " . json_encode(['id' => $running[$child]['id']] + $answer, JSON_INVALID_UTF8_SUBSTITUTE) . "\n");
        unset($running[$child]);
    };
    while (true) {
        $read = array_map(static fn (array $run) => $run['from'], $running);
        $read[0] = $in;
        // A server for a few mutants gives its memory back when there are no more; a later request gets a new one.
        $left = $running === [] ? ($warm ? null : 3) : max(0, min(array_column($running, 'until')) - hrtime(true) / 1e9);
        $none = null;
        stream_select($read, $none, $none, $left === null ? null : (int) $left, $left === null ? null : (int) (($left - (int) $left) * 1e6));
        foreach ($read as $child => $stream) {
            if ($child !== 0) {
                $line = fgets($stream);
                $say($child, $line === false ? ['status' => 'crashed', 'test' => null] : json_decode($line, true));
            }
        }

        foreach ($running as $child => $run) {
            if ($run['until'] <= hrtime(true) / 1e9) {
                $say($child, ['status' => 'timeout', 'test' => null]);
            }
        }

        if (!isset($read[0])) {
            if ($running === [] && $read === [] && !$warm) {
                return null;
            }

            continue;
        }

        if (($line = fgets($in)) === false) {
            foreach (array_keys($running) as $child) {
                $say($child, ['status' => 'crashed', 'test' => null]);
            }

            return null;
        }

        $request = json_decode($line, true);
        if ($request['tests'] !== null) {
            $request['tests'] = array_map(static fn (int $at): string => $tests[$at], $request['tests']);
        }

        for ($slot = 1; in_array($slot, array_column($running, 'slot'), true); $slot++);
        [$ours, $theirs] = stream_socket_pair(STREAM_PF_UNIX, STREAM_SOCK_STREAM, 0);
        $child = pcntl_fork();
        if ($child === 0) {
            fclose($ours);
            posix_setsid();
            // As paratest does, so that tests can use a database of their own per process.
            putenv('TEST_TOKEN=' . $slot);
            $_SERVER['TEST_TOKEN'] = $_ENV['TEST_TOKEN'] = (string) $slot;
            // What the tests print goes nowhere.
            ob_start(static fn (): string => '', 1);
            return [$request, static function (array $answer) use ($theirs): void {
                fwrite($theirs, json_encode($answer, JSON_INVALID_UTF8_SUBSTITUTE) . "\n");
                // At once: no destructors, no shutdown functions.
                posix_kill(getmypid(), SIGKILL);
            }];
        }

        fclose($theirs);
        if ($child === -1) {
            fclose($ours);
            fwrite($out, "\n@@mutate " . json_encode(['id' => $request['id'], 'status' => 'crashed', 'test' => null]) . "\n");
            continue;
        }

        $running[$child] = ['id' => $request['id'], 'from' => $ours, 'slot' => $slot, 'until' => hrtime(true) / 1e9 + $request['timeout']];
    }
}

/** Starts this script again in the same process, with requests on 3 and answers on 4, which no test touches. */
function mutate_net_again(string $mode, string $classes, string $tests, string $redirect): void
{
    pcntl_exec('/bin/sh', ['-c', 'exec "$0" "$@" ' . $redirect, PHP_BINARY, __FILE__, $mode, $classes, $tests]);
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
    $vendor = realpath(dirname(PHPUNIT_COMPOSER_INSTALL)) . DIRECTORY_SEPARATOR;
    file_put_contents($first, json_encode([
        'tests' => $run->tests,
        'static' => (object) $run->static,
        'classes' => $run->classes,
        'exit' => $exit,
        'broken' => $run->broken,
        'memory' => memory_get_peak_usage(true),
        'loaded' => array_values($classes),
        // PHPUnit and other packages.
        'packages' => array_values(array_filter($classes, static fn (string $class): bool => str_starts_with((string) (new ReflectionClass($class))->getFileName(), $vendor))),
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
    }

    if (class_exists(MutateNetDriverTracer::class, false)) {
        PHPUnit\Event\Facade::instance()->registerTracer(new MutateNetDriverTracer($request['branches']));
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
} elseif ($mode === 'serve') {
    mutate_net_again('warm', $first, $second, '3<&0 4>&1 </dev/null >&2');
    exit(3);
} elseif ($mode === 'bare') {
    mutate_net_again('cold', $first, $second, '3<&0 4>&1 </dev/null >&2');
    exit(3);
} else {
    $in = fopen('php://fd/3', 'r');
    $out = fopen('php://fd/4', 'w');
    $tests = json_decode((string) file_get_contents($second), true);
    foreach (json_decode((string) file_get_contents($first), true) as $class) {
        try {
            class_exists($class);
        } catch (Throwable) {
            // The tests load it another way.
        }
    }

    if ($mode === 'cold') {
        // PHPUnit starts in each fork.
        MutateNet::$active = 0;
        if (($fork = mutate_net_serve($in, $out, $tests, false)) !== null) {
            mutate_net_request(...$fork);
        }

        exit(0);
    }

    // PHPUnit starts here, and each fork goes on from its first test.
    $before = mutate_net_open();
    $served = false;
    $fork = null;
    $again = static function () use (&$served, $first, $second): void {
        if (!$served) {
            mutate_net_again('cold', $first, $second, '');
        }
    };
    register_shutdown_function($again);
    $run = new MutateNetRun();
    $run->onSuite = static function (PHPUnit\Framework\TestSuite $suite) use ($run, $before, $in, $out, $tests, $again, &$served, &$fork): void {
        if ($run->broken || !mutate_net_is_shareable($before)) {
            $again();
        }

        $served = true;
        if (($fork = mutate_net_serve($in, $out, $tests, true)) === null) {
            exit(0);
        }

        mutate_net_begin($run, ...$fork);
        if ($fork[0]['tests'] !== null) {
            mutate_net_keep($suite, array_flip($fork[0]['tests']));
        }
    };
    $exit = mutate_net_phpunit($run, ['--stop-on-error', '--stop-on-failure']);
    if ($fork !== null) {
        mutate_net_end($run, $fork[0], $exit, $fork[1]);
    }
}
