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
        public static int $limit = 0;
        public static int $count = 0;
        /** @var array<int, int> times each mutant was reached */
        public static array $hits = [];
        /** Called past the hit limit. */
        public static ?Closure $atLimit = null;
    }

    function mutate_net_on(int $mutant): bool
    {
        if (MutateNet::$active === 0) {
            return false;
        }

        if (MutateNet::$active === $mutant) {
            if (MutateNet::$limit > 0 && ++MutateNet::$count > MutateNet::$limit) {
                if (MutateNet::$atLimit !== null) {
                    (MutateNet::$atLimit)();
                }

                exit(86);
            }

            return true;
        }

        if (MutateNet::$active === -1) {
            MutateNet::$hits[$mutant] = (MutateNet::$hits[$mutant] ?? 0) + 1;
        }

        return false;
    }

    MutateNet::$active = (int) getenv('MUTATE_ACTIVE');
    MutateNet::$limit = (int) getenv('MUTATE_HIT_LIMIT');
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
