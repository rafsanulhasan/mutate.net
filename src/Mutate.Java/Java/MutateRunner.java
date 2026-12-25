import java.io.BufferedReader;
import java.io.ByteArrayInputStream;
import java.io.FileDescriptor;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.io.PrintStream;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Deque;
import java.util.HashMap;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.Set;
import java.util.TreeSet;
import mutatenet.Switch;
import org.junit.platform.engine.DiscoverySelector;
import org.junit.platform.engine.TestExecutionResult;
import org.junit.platform.engine.discovery.ClassNameFilter;
import org.junit.platform.engine.discovery.DiscoverySelectors;
import org.junit.platform.engine.support.descriptor.ClassSource;
import org.junit.platform.engine.support.descriptor.MethodSource;
import org.junit.platform.launcher.Launcher;
import org.junit.platform.launcher.LauncherDiscoveryRequest;
import org.junit.platform.launcher.TestExecutionListener;
import org.junit.platform.launcher.TestIdentifier;
import org.junit.platform.launcher.TestPlan;
import org.junit.platform.launcher.core.LauncherDiscoveryRequestBuilder;
import org.junit.platform.launcher.core.LauncherFactory;

/**
 * Runs tests on the JUnit Platform for mutate.net. Written by mutate.net for each run; do not edit.
 *
 * coverage (result file) (mutant count) (class name pattern or "") (folders with test classes...)
 *     runs every test twice, and writes which mutants each one reached
 * list (result file) (class name pattern or "") (folders with test classes...)
 *     writes the tests without running them
 * once (file with a test id per line, or "" for all) (class name pattern or "") (folders with test classes...)
 *     runs each test once, for a coverage agent
 * serve (file with a test id per line)
 *     answers requests on standard input, "mutant hit-limit test,test,..." with tests as line numbers from 0, with
 *     "@@mutate killed (test or -1)", "@@mutate survived" or "@@mutate hit-limit"
 *
 * A test is a test method: all invocations of a parameterized one count as one test.
 */
public final class MutateRunner {
    private static final PrintStream OUT = new PrintStream(new FileOutputStream(FileDescriptor.out), true);

    public static void main(String[] args) throws IOException {
        // What the tests print must not mix with the answers, nor may they read the requests.
        System.setOut(new PrintStream(new OutputStream() {
            @Override
            public void write(int b) {
            }

            @Override
            public void write(byte[] b, int offset, int length) {
            }
        }));
        System.setIn(new ByteArrayInputStream(new byte[0]));
        Launcher launcher = LauncherFactory.create();
        if (args[0].equals("coverage")) {
            coverage(launcher, Paths.get(args[1]), Integer.parseInt(args[2]), all(args[3], Arrays.asList(args).subList(4, args.length)));
        } else if (args[0].equals("list")) {
            list(launcher, Paths.get(args[1]), all(args[2], Arrays.asList(args).subList(3, args.length)));
        } else if (args[0].equals("once")) {
            launcher.execute(args[1].isEmpty() ? all(args[2], Arrays.asList(args).subList(3, args.length)) : these(Files.readAllLines(Paths.get(args[1]), StandardCharsets.UTF_8)));
            // Not halted: the agent writes its file when the JVM shuts down.
            System.exit(0);
        } else {
            serve(launcher, Files.readAllLines(Paths.get(args[1]), StandardCharsets.UTF_8));
        }

        // Threads the tests left behind must not keep the process.
        Runtime.getRuntime().halt(0);
    }

    private static LauncherDiscoveryRequestBuilder request(List<? extends DiscoverySelector> selectors) {
        return LauncherDiscoveryRequestBuilder.request()
            .selectors(selectors)
            .configurationParameter("junit.jupiter.execution.parallel.enabled", "false");
    }

    private static LauncherDiscoveryRequest these(List<String> ids) {
        List<DiscoverySelector> selectors = new ArrayList<>();
        for (String id : ids) {
            selectors.add(DiscoverySelectors.selectUniqueId(id));
        }

        return request(selectors).build();
    }

    private static LauncherDiscoveryRequest all(String pattern, List<String> folders) {
        Set<Path> roots = new LinkedHashSet<>();
        for (String folder : folders) {
            roots.add(Paths.get(folder));
        }

        LauncherDiscoveryRequestBuilder builder = request(DiscoverySelectors.selectClasspathRoots(roots));
        if (!pattern.isEmpty()) {
            builder.filters(ClassNameFilter.includeClassNamePatterns(pattern));
        }

        return builder.build();
    }

    private static void list(Launcher launcher, Path result, LauncherDiscoveryRequest request) throws IOException {
        List<String> lines = new ArrayList<>();
        TestPlan plan = launcher.discover(request);
        for (TestIdentifier root : plan.getRoots()) {
            for (TestIdentifier identifier : plan.getDescendants(root)) {
                TestIdentifier unit = unitOf(plan, identifier);
                if (unit != null && unit.getUniqueId().equals(identifier.getUniqueId())) {
                    Unit found = new Unit();
                    String name = nameOf(identifier, found);
                    identifier.getTags().forEach(tag -> found.tags.add(tag.getName()));
                    lines.add(String.join("\t", identifier.getUniqueId(), name, found.className, String.join(" ", found.tags)));
                }
            }
        }

        Files.write(result, lines, StandardCharsets.UTF_8);
    }

    // ---- Coverage

    private static void coverage(Launcher launcher, Path result, int mutants, LauncherDiscoveryRequest request) throws IOException {
        Switch.counts = new int[mutants + 1];
        Switch.active = -1;
        Coverage first = new Coverage();
        launcher.execute(request, first);
        first.collect();
        // Again in the same process: what a test no longer reaches filled something that outlives the test.
        Coverage second = new Coverage();
        launcher.execute(request, second);
        second.collect();
        Switch.active = 0;

        List<String> lines = new ArrayList<>();
        Set<Integer> state = new TreeSet<>();
        for (Unit unit : first.units.values()) {
            Map<Integer, Integer> hits = first.reachedBy(unit);
            Unit again = second.units.get(unit.id);
            if (again != null) {
                Set<Integer> gone = new HashSet<>(hits.keySet());
                gone.removeAll(second.reachedBy(again).keySet());
                state.addAll(gone);
            }

            lines.add(String.join("\t", "test", unit.id, unit.name, unit.className, String.valueOf(!unit.failed),
                String.valueOf(again == null || !again.failed), String.valueOf((again == null ? unit : again).nanos / 1e9), text(hits), String.join(" ", unit.tags)));
        }

        lines.add("static\t" + text(first.of(null)));
        StringBuilder ids = new StringBuilder("state\t");
        for (int id : state) {
            ids.append(id).append(' ');
        }

        lines.add(ids.toString());
        for (String failure : first.broken) {
            lines.add("broken\t" + failure.replaceAll("\\s+", " "));
        }

        Files.write(result, lines, StandardCharsets.UTF_8);
    }

    private static String text(Map<Integer, Integer> hits) {
        StringBuilder text = new StringBuilder();
        for (Map.Entry<Integer, Integer> hit : hits.entrySet()) {
            text.append(hit.getKey()).append(':').append(hit.getValue()).append(' ');
        }

        return text.toString();
    }

    private static final class Unit {
        String id;
        String name;
        String className = "";
        List<String> containers = new ArrayList<>();
        Set<String> tags = new TreeSet<>();
        boolean failed;
        long started;
        long nanos;
    }

    private static final class Coverage implements TestExecutionListener {
        final Map<String, Unit> units = new LinkedHashMap<>();
        final List<String> broken = new ArrayList<>();
        /** By the id of a test or a container; null for nobody. */
        private final Map<String, Map<Integer, Integer>> hits = new HashMap<>();
        private final Deque<String> containers = new ArrayDeque<>();
        private TestPlan plan;
        private Unit current;

        @Override
        public void testPlanExecutionStarted(TestPlan testPlan) {
            plan = testPlan;
        }

        @Override
        public void executionStarted(TestIdentifier identifier) {
            TestIdentifier unit = unitOf(plan, identifier);
            if (unit == null) {
                collect();
                containers.push(identifier.getUniqueId());
            } else if (unit.getUniqueId().equals(identifier.getUniqueId())) {
                collect();
                current = new Unit();
                current.id = identifier.getUniqueId();
                current.name = nameOf(identifier, current);
                current.containers.addAll(containers);
                identifier.getTags().forEach(tag -> current.tags.add(tag.getName()));
                units.put(current.id, current);
                current.started = System.nanoTime();
            }
        }

        @Override
        public void executionFinished(TestIdentifier identifier, TestExecutionResult result) {
            boolean failed = result.getStatus() == TestExecutionResult.Status.FAILED;
            if (current != null) {
                current.failed |= failed;
                if (current.id.equals(identifier.getUniqueId())) {
                    current.nanos = System.nanoTime() - current.started;
                    collect();
                    current = null;
                }
            } else {
                collect();
                if (identifier.getUniqueId().equals(containers.peek())) {
                    containers.pop();
                }

                if (failed) {
                    broken.add(identifier.getDisplayName() + ": " + result.getThrowable().map(String::valueOf).orElse("failed"));
                }
            }
        }

        /** Gives what was reached since the last call to the test, or the container around it. */
        void collect() {
            String to = current != null ? current.id : containers.size() > 1 ? containers.peek() : null;
            Map<Integer, Integer> into = null;
            int[] counts = Switch.counts;
            for (int i = 1; i < counts.length; i++) {
                if (counts[i] > 0) {
                    if (into == null) {
                        into = hits.computeIfAbsent(to, k -> new LinkedHashMap<>());
                    }

                    into.merge(i, counts[i], MutateRunner::add);
                    counts[i] = 0;
                }
            }
        }

        Map<Integer, Integer> of(String id) {
            return hits.getOrDefault(id, new LinkedHashMap<>());
        }

        /** What a test and the setup of the classes around it reached. */
        Map<Integer, Integer> reachedBy(Unit unit) {
            Map<Integer, Integer> all = new LinkedHashMap<>(of(unit.id));
            for (String container : unit.containers) {
                of(container).forEach((id, count) -> all.merge(id, count, MutateRunner::add));
            }

            return all;
        }
    }

    private static int add(int a, int b) {
        return a > Integer.MAX_VALUE - b ? Integer.MAX_VALUE : a + b;
    }

    /** The outermost method around a test or container, or the test itself; null for a class or an engine. */
    private static TestIdentifier unitOf(TestPlan plan, TestIdentifier identifier) {
        TestIdentifier unit = identifier.isTest() ? identifier : null;
        for (Optional<TestIdentifier> at = Optional.of(identifier); at.isPresent(); at = plan.getParent(at.get())) {
            if (at.get().getSource().filter(s -> s instanceof MethodSource).isPresent()) {
                unit = at.get();
            }
        }

        return unit;
    }

    private static String nameOf(TestIdentifier identifier, Unit unit) {
        Object source = identifier.getSource().orElse(null);
        if (source instanceof MethodSource) {
            MethodSource method = (MethodSource) source;
            unit.className = method.getClassName();
            String parameters = method.getMethodParameterTypes();
            return unit.className + "." + method.getMethodName() + (parameters == null || parameters.isEmpty() ? "" : "(" + parameters + ")");
        }

        if (source instanceof ClassSource) {
            unit.className = ((ClassSource) source).getClassName();
        }

        return (unit.className + " " + identifier.getDisplayName()).trim().replaceAll("\\s+", " ");
    }

    // ---- Mutants

    private static void serve(Launcher launcher, List<String> tests) throws IOException {
        Map<String, Integer> numbers = new HashMap<>();
        for (int i = 0; i < tests.size(); i++) {
            numbers.put(tests.get(i), i);
        }

        BufferedReader in = new BufferedReader(new InputStreamReader(new FileInputStream(FileDescriptor.in), StandardCharsets.UTF_8));
        OUT.println("@@mutate ready");
        for (String line = in.readLine(); line != null; line = in.readLine()) {
            String[] parts = line.split(" ");
            String[] wanted = parts[2].split(",");
            Switch.hits = 0;
            Switch.limited = false;
            Switch.limit = Integer.parseInt(parts[1]);
            Switch.active = Integer.parseInt(parts[0]);
            Failures failures = new Failures(numbers);
            // The first tests are the likeliest to fail; a request cannot be stopped, so it starts small.
            for (int from = 0, size = 1; from < wanted.length && !failures.any && !Switch.limited; from += size, size *= 8) {
                List<DiscoverySelector> selectors = new ArrayList<>();
                for (int i = from; i < Math.min(wanted.length, from + size); i++) {
                    selectors.add(DiscoverySelectors.selectUniqueId(tests.get(Integer.parseInt(wanted[i]))));
                }

                launcher.execute(request(selectors).build(), failures);
            }

            boolean limited = Switch.limited;
            Switch.active = 0;
            Switch.limit = 0;
            OUT.println("\n@@mutate " + (limited ? "hit-limit" : failures.any ? "killed " + failures.first : "survived"));
        }
    }

    private static final class Failures implements TestExecutionListener {
        private final Map<String, Integer> numbers;
        private TestPlan plan;
        boolean any;
        int first = -1;

        Failures(Map<String, Integer> numbers) {
            this.numbers = numbers;
        }

        @Override
        public void testPlanExecutionStarted(TestPlan testPlan) {
            plan = testPlan;
        }

        @Override
        public void executionFinished(TestIdentifier identifier, TestExecutionResult result) {
            if (result.getStatus() == TestExecutionResult.Status.FAILED && !any) {
                any = true;
                TestIdentifier unit = unitOf(plan, identifier);
                first = unit == null ? -1 : numbers.getOrDefault(unit.getUniqueId(), -1);
            }
        }
    }
}
