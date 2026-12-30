<?php
// The switch of code instrumented by mutate.net. Written by mutate.net for each run; do not edit.
//
// PHP loads it before every script (auto_prepend_file), so that processes the tests start have it too. MUTATE_ACTIVE
// names the active mutant. With MUTATE_COVERAGE_DIR set, every mutant reached is counted; a process that the tests
// started leaves its counts in that folder for the one that runs the tests.

if (!class_exists('MutateNet', false)) {
    final class MutateNet
    {
        /** The active mutant; 0: none; -1: count every mutant reached. */
        public static int $active = 0;
        /** The mutant that constant expressions pick; 0: none. */
        public static int $constant = 0;
        /** @var list<int> the mutants of constant expressions that this process has settled */
        public static array $fixed = [];
        public static int $limit = 0;
        public static int $count = 0;
        /** How often all other mutants may be reached while one is active; 0: no limit. */
        public static int $limitOfOthers = 0;
        public static int $others = 0;
        /** @var array<int, int> times each mutant was reached */
        public static array $hits = [];
        /** Called past a limit, with the answer: hit-limit or endless-loop. */
        public static ?Closure $atLimit = null;

        public static function stop(string $answer): never
        {
            if (self::$atLimit !== null) {
                (self::$atLimit)($answer);
            }

            exit(86);
        }
    }

    function mutate_net_on(int $mutant): bool
    {
        if (MutateNet::$active === 0) {
            return false;
        }

        if (MutateNet::$active === $mutant) {
            if (MutateNet::$limit > 0 && ++MutateNet::$count > MutateNet::$limit) {
                MutateNet::stop('hit-limit');
            }

            return true;
        }

        if (MutateNet::$active === -1) {
            MutateNet::$hits[$mutant] = (MutateNet::$hits[$mutant] ?? 0) + 1;
        } elseif (MutateNet::$limitOfOthers > 0 && ++MutateNet::$others > MutateNet::$limitOfOthers) {
            // The mutant made a loop endless that it is not part of.
            MutateNet::stop('endless-loop');
        }

        return false;
    }

    /**
     * What a method that is less visible than before does at its start: PHP's own error, unless the caller may still call it.
     *
     * @param string $class the class that has the method
     * @param string $to    what it became: protected or private
     * @param bool   $taken whether the project takes a method of this name as a value: $this->f(...)
     */
    function mutate_net_hide(string $class, string $to, bool $taken = false): void
    {
        $frames = debug_backtrace(DEBUG_BACKTRACE_IGNORE_ARGS);
        $scope = null;
        foreach (array_slice($frames, 2) as $frame) {
            if (isset($frame['class'])) {
                $isBuiltIn = !(new ReflectionClass($frame['class']))->isUserDefined();
                if ($frame['class'] === ReflectionMethod::class) {
                    return;
                }

                // PHP's own classes call what they were given as their caller.
                if (!$isBuiltIn) {
                    $scope = $frame['class'];
                    break;
                }
            } elseif (!in_array($frame['function'], ['include', 'include_once', 'require', 'require_once', 'eval'], true)
                && !(function_exists($frame['function']) && (new ReflectionFunction($frame['function']))->isInternal())) {
                // A function, or a closure outside any class.
                break;
            }
        }

        if ($scope !== null && (strcasecmp($scope, $class) === 0 || ($to === 'protected' && (is_subclass_of($scope, $class) || is_subclass_of($class, $scope))))) {
            return;
        }

        // Who has $this->f(...) may call it from anywhere. Such a call does not name the method.
        if ($taken && isset($frames[1]['file'], $frames[1]['line']) && is_file($frames[1]['file'])) {
            $near = implode('', array_slice(file($frames[1]['file']) ?: [], max(0, $frames[1]['line'] - 3), 5));
            if (!preg_match('/(?:->|::)\s*' . preg_quote($frames[1]['function'], '/') . '\s*\((?!\s*\.\.\.\s*\))/i', $near)) {
                return;
            }
        }

        throw new Error('Call to ' . $to . ' method ' . $class . '::' . $frames[1]['function'] . '() from ' . ($scope === null ? 'global scope' : 'scope ' . $scope));
    }

    // Picks the mutants of constant expressions, which cannot call mutate_net_on. Each has a class of its own, which PHP
    // loads when it needs the value, and keeps: from then on this process stays with it.
    MutateNet::$constant = (int) getenv('MUTATE_CONSTANT');
    spl_autoload_register(static function (string $class): void {
        if (str_starts_with($class, 'MutateNetMutant')) {
            $mutant = (int) substr($class, strlen('MutateNetMutant'));
            MutateNet::$fixed[] = $mutant;
            eval('final class ' . $class . ' { public const ON = ' . ($mutant === MutateNet::$constant ? 'true' : 'false') . '; }');
        }
    });
    MutateNet::$active = (int) getenv('MUTATE_ACTIVE');
    MutateNet::$limit = (int) getenv('MUTATE_HIT_LIMIT');
    MutateNet::$limitOfOthers = (int) getenv('MUTATE_LIMIT_OF_OTHERS');
    if (($directory = getenv('MUTATE_COVERAGE_DIR')) !== false && $directory !== '') {
        MutateNet::$active = -1;
        $main = getmypid();
        if (getenv('MUTATE_MAIN') !== '1') {
            register_shutdown_function(static function () use ($directory, $main): void {
                if (getmypid() === $main && MutateNet::$hits !== []) {
                    file_put_contents($directory . '/' . $main . '-' . hrtime(true) . '.json', json_encode(MutateNet::$hits));
                }
            });
        }

        // Only the first process of a run is the main one.
        putenv('MUTATE_MAIN');
        unset($_ENV['MUTATE_MAIN'], $_SERVER['MUTATE_MAIN'], $main);
    }

    unset($directory);
}
