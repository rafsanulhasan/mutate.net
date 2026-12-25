import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collection;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.TreeMap;
import java.util.stream.Stream;
import org.objectweb.asm.ClassReader;
import org.objectweb.asm.ClassWriter;
import org.objectweb.asm.Opcodes;
import org.objectweb.asm.Type;
import org.objectweb.asm.tree.AbstractInsnNode;
import org.objectweb.asm.tree.ClassNode;
import org.objectweb.asm.tree.FieldInsnNode;
import org.objectweb.asm.tree.FrameNode;
import org.objectweb.asm.tree.IincInsnNode;
import org.objectweb.asm.tree.InsnList;
import org.objectweb.asm.tree.InsnNode;
import org.objectweb.asm.tree.IntInsnNode;
import org.objectweb.asm.tree.JumpInsnNode;
import org.objectweb.asm.tree.LabelNode;
import org.objectweb.asm.tree.LdcInsnNode;
import org.objectweb.asm.tree.LineNumberNode;
import org.objectweb.asm.tree.LocalVariableNode;
import org.objectweb.asm.tree.MethodInsnNode;
import org.objectweb.asm.tree.MethodNode;
import org.objectweb.asm.tree.VarInsnNode;

/**
 * Places mutants in compiled classes. Written by mutate.net for each run; do not edit.
 *
 * The argument is a file with one setting per line, its fields separated by tabs:
 *   first   the first mutant's id
 *   out     the folder for the changed classes
 *   answer  the file for the mutants
 *   on      a mutator that takes part
 *   classes a folder with classes; a class in more than one is read from the first. The last has the project's own
 *   source  a kind, the path in the reports, and the file. Kinds: "generated" for a source file whose annotations (Lombok's)
 *           add code that is mutated, "all" for one whose own code is, "both".
 *
 * An answer has a line per mutant: id, mutator, path, start and length in UTF-16 units, 1 when its code runs once per
 * process, replacement, description, and what the class was compiled to and the mutant's place in it. A line that starts with "warning" has a message.
 *
 * Bytecode knows lines, not columns. So the instructions of a line become mutants only when the line has exactly as many
 * matching operators; what a compiler adds by itself has none. Code that annotations add has no operators at all, and
 * its instructions are mutated for themselves.
 */
public final class MutateBytecode {
    private static final String OPS = "mutatenet/Bytecode";
    private static final String[] OPERATORS = {"<", "<=", ">", ">="};
    private static final String[] NAMES = {"lt", "le", "gt", "ge"};

    private enum Kind {
        ADD, SUB, MUL, DIV, REM, AND, OR, XOR, SHL, SHR, NEG, RELATIONAL, EQUALITY, CONDITION, NUMBER, TRUE, FALSE, STRING, CALL
    }

    /** A word, operator or literal of a source file. */
    private static final class Token {
        final int start;
        final int end;
        final String text;
        /** The kinds of instructions it is compiled to; null for others. */
        Kind kind;
        /** The value of a number or string. */
        Object value;
        boolean negative;
        int index;

        Token(int start, int end, String text) {
            this.start = start;
            this.end = end;
            this.text = text;
        }
    }

    private static final class Source {
        final String kind;
        final String path;
        final String text;
        final int[] lines;
        final List<Token> tokens;
        /** The first token of each line, and the number of tokens. */
        final int[] first;

        Source(String kind, String path, String text) {
            this.kind = kind;
            this.path = path;
            this.text = text;
            List<Integer> starts = new ArrayList<>();
            starts.add(0);
            for (int i = 0; i < text.length(); i++) {
                if (text.charAt(i) == '\n') {
                    starts.add(i + 1);
                }
            }

            starts.add(text.length() + 1);
            lines = starts.stream().mapToInt(i -> i).toArray();
            tokens = tokenize(text);
            first = new int[lines.length];
            int at = 0;
            for (int line = 0; line < lines.length; line++) {
                while (at < tokens.size() && tokens.get(at).start < lines[line]) {
                    at++;
                }

                first[line] = at;
            }

            for (int i = 0; i < tokens.size(); i++) {
                tokens.get(i).index = i;
            }
        }

        List<Token> tokens(int line) {
            return tokens.subList(first[line - 1], first[line]);
        }

        int count() {
            return lines.length - 1;
        }

        String line(int number) {
            return text.substring(lines[number - 1], Math.max(lines[number - 1], lines[number] - 1));
        }

        boolean names(int line, String name) {
            return line >= 1 && line <= count() && tokens(line).stream().anyMatch(t -> t.text.equals(name));
        }

        List<Token> tokens(int line, Kind kind) {
            List<Token> found = new ArrayList<>();
            for (Token t : tokens(line)) {
                if (t.kind == kind) {
                    found.add(t);
                }
            }

            return found;
        }
    }

    /** An instruction that can be changed. */
    private static final class Site {
        final Compiled in;
        final MethodNode method;
        final AbstractInsnNode code;
        final Kind kind;
        final int line;
        final Object value;

        Site(Compiled in, MethodNode method, AbstractInsnNode code, Kind kind, int line, Object value) {
            this.in = in;
            this.method = method;
            this.code = code;
            this.kind = kind;
            this.line = line;
            this.value = value;
        }
    }

    private static final class Compiled {
        final ClassNode node;
        final Path relative;
        final Source source;
        final String hash;
        final List<String[]> mutants = new ArrayList<>();
        int calls;

        Compiled(ClassNode node, Path relative, Source source, String hash) {
            this.hash = hash;
            this.node = node;
            this.relative = relative;
            this.source = source;
        }
    }

    private final Set<String> on = new HashSet<>();
    private final Set<String> project = new HashSet<>();
    private int next;

    public static void main(String[] args) throws IOException {
        new MutateBytecode().run(Files.readAllLines(Paths.get(args[0]), StandardCharsets.UTF_8));
    }

    private void run(List<String> settings) throws IOException {
        Path out = null;
        Path answer = null;
        List<Path> folders = new ArrayList<>();
        Map<String, List<Source>> sources = new HashMap<>();
        for (String setting : settings) {
            String[] fields = setting.split("\t", -1);
            switch (fields[0]) {
                case "first": next = Integer.parseInt(fields[1]); break;
                case "out": out = Paths.get(fields[1]); break;
                case "answer": answer = Paths.get(fields[1]); break;
                case "on": on.add(fields[1]); break;
                case "classes": folders.add(Paths.get(fields[1])); break;
                default:
                    String text = new String(Files.readAllBytes(Paths.get(fields[3])), StandardCharsets.UTF_8);
                    Source source = new Source(fields[1], fields[2], text.startsWith("\uFEFF") ? text.substring(1) : text);
                    sources.computeIfAbsent(Paths.get(fields[3]).getFileName().toString(), k -> new ArrayList<>()).add(source);
            }
        }

        // A source file is compiled to several classes, which share its lines.
        Map<String, Path> files = new TreeMap<>();
        Map<String, Path> originals = new HashMap<>();
        for (Path folder : folders) {
            try (Stream<Path> all = Files.walk(folder)) {
                all.filter(f -> f.toString().endsWith(".class")).forEach(f -> {
                    files.putIfAbsent(folder.relativize(f).toString(), f);
                    originals.put(folder.relativize(f).toString(), f);
                });
            }
        }

        Map<Source, List<Compiled>> compiled = new HashMap<>();
        List<Source> order = new ArrayList<>();
        List<String> lines = new ArrayList<>();
        for (Map.Entry<String, Path> file : files.entrySet()) {
            ClassNode node = new ClassNode();
            try {
                new ClassReader(Files.readAllBytes(file.getValue())).accept(node, 0);
            } catch (IllegalArgumentException e) {
                lines.add("warning\t" + escape(file.getKey() + " could not be read, so it has no bytecode mutants: " + e.getMessage()));
                continue;
            }

            project.add(node.name);
            Source source = source(node, sources);
            if (source != null && !node.name.startsWith("mutatenet/") && (node.access & Opcodes.ACC_MODULE) == 0) {
                if (!compiled.containsKey(source)) {
                    order.add(source);
                }

                compiled.computeIfAbsent(source, k -> new ArrayList<>()).add(new Compiled(node, Paths.get(file.getKey()), source, hash(originals.get(file.getKey()))));
            }
        }

        order.sort((a, b) -> a.path.compareTo(b.path));
        for (Source source : order) {
            mutate(source, compiled.get(source));
            for (Compiled c : compiled.get(source)) {
                if (c.mutants.isEmpty()) {
                    continue;
                }

                byte[] bytes;
                try {
                    ClassWriter writer = new ClassWriter(ClassWriter.COMPUTE_MAXS);
                    c.node.accept(writer);
                    bytes = writer.toByteArray();
                } catch (org.objectweb.asm.MethodTooLargeException | org.objectweb.asm.ClassTooLargeException e) {
                    lines.add("warning\t" + escape(c.node.name + " is too large to hold mutants."));
                    continue;
                }

                Path target = out.resolve(c.relative);
                Files.createDirectories(target.getParent());
                Files.write(target, bytes);
                for (String[] mutant : c.mutants) {
                    lines.add(String.join("\t", mutant));
                }
            }
        }

        Files.write(answer, lines, StandardCharsets.UTF_8);
    }

    private static String hash(Path file) throws IOException {
        try {
            return new java.math.BigInteger(1, java.security.MessageDigest.getInstance("SHA-256").digest(Files.readAllBytes(file))).toString(16);
        } catch (java.security.NoSuchAlgorithmException e) {
            throw new IllegalStateException(e);
        }
    }

    /** The source file of a class: the one with its name whose folder fits its package best. */
    private static Source source(ClassNode node, Map<String, List<Source>> sources) {
        List<Source> named = node.sourceFile == null ? null : sources.get(node.sourceFile);
        if (named == null) {
            return null;
        }

        String[] folders = node.name.split("/");
        Source best = null;
        int most = -1;
        boolean tie = false;
        for (Source s : named) {
            // Kotlin may leave out the folders that all packages share.
            String[] parts = s.path.split("/");
            int fits = 0;
            while (fits < Math.min(parts.length, folders.length) - 1 && parts[parts.length - 2 - fits].equals(folders[folders.length - 2 - fits])) {
                fits++;
            }

            tie = fits == most;
            if (fits > most) {
                best = s;
                most = fits;
                tie = false;
            }
        }

        return tie || node.sourceFile.endsWith(".java") && most < folders.length - 1 ? null : best;
    }

    private void mutate(Source source, List<Compiled> classes) {
        Map<Integer, List<Site>> written = new TreeMap<>();
        List<Site> generated = new ArrayList<>();
        for (Compiled c : classes) {
            for (MethodNode method : new ArrayList<>(c.node.methods)) {
                boolean lambda = method.name.contains("lambda") || method.name.contains("$anonfun");
                if ((method.access & Opcodes.ACC_BRIDGE) != 0 || (method.access & Opcodes.ACC_SYNTHETIC) != 0 && !lambda) {
                    continue;
                }

                // A constructor that annotations add has the code of the fields too.
                boolean whole = !method.name.startsWith("<") && isGenerated(source, c, method);
                for (Site site : sites(c, method)) {
                    if (site.line < 1 || site.line > source.count()) {
                        continue;
                    }

                    if (whole || method.name.equals("<init>") && isGenerated(source, c, method, site.line)) {
                        // Every hash code is a right one, so no test can tell a mutant in it.
                        if (!method.name.equals("hashCode")) {
                            generated.add(site);
                        }
                    } else if (!source.kind.equals("generated")) {
                        written.computeIfAbsent(site.line, k -> new ArrayList<>()).add(site);
                    }
                }
            }
        }

        for (Map.Entry<Integer, List<Site>> line : written.entrySet()) {
            for (Kind kind : Kind.values()) {
                match(source, line.getKey(), kind, line.getValue());
            }
        }

        for (Site site : generated) {
            String line = source.line(site.line);
            int start = source.lines[site.line - 1] + line.indexOf('@');
            int end = start + 1;
            while (end < source.text.length() && (Character.isJavaIdentifierPart(source.text.charAt(end)) || source.text.charAt(end) == '.')) {
                end++;
            }

            if (site.kind == Kind.RELATIONAL || site.kind == Kind.EQUALITY || site.kind == Kind.CONDITION || site.kind == Kind.CALL
                || site.kind == Kind.ADD || site.kind == Kind.SUB
                || (site.kind == Kind.TRUE || site.kind == Kind.FALSE) && site.method.desc.endsWith(")Z") && following(site.code) != null && following(site.code).getOpcode() == Opcodes.IRETURN) {
                change(site, null, start, end);
            }
        }
    }

    /** Whether annotations added the method: the compiler gives all of it their lines. */
    private static boolean isGenerated(Source source, Compiled in, MethodNode method) {
        boolean any = false;
        for (AbstractInsnNode node : method.instructions) {
            if (node instanceof LineNumberNode) {
                if (!isGenerated(source, in, method, ((LineNumberNode) node).line)) {
                    return false;
                }

                any = true;
            }
        }

        return any;
    }

    /**
     * Whether a line of a method is only an annotation's. A method that is written on the line of its own annotation has
     * its name there; a constructor has its class's, or the code of a field.
     */
    private static boolean isGenerated(Source source, Compiled in, MethodNode method, int line) {
        if (source.kind.equals("all") || method.name.contains("lambda")
            || line < 1 || line > source.count() || !source.line(line).trim().startsWith("@")) {
            return false;
        }

        String owner = in.node.name.substring(Math.max(in.node.name.lastIndexOf('/'), in.node.name.lastIndexOf('$')) + 1);
        for (Token token : source.tokens(line)) {
            if (method.name.equals("<init>") ? token.text.equals("=") && !inParentheses(source, token) || token.text.equals(owner) && token.kind == Kind.CALL : token.text.equals(method.name)) {
                return false;
            }
        }

        return true;
    }

    private static boolean inParentheses(Source source, Token token) {
        String before = source.text.substring(source.text.lastIndexOf('\n', token.start) + 1, token.start);
        return before.chars().filter(c -> c == '(').count() > before.chars().filter(c -> c == ')').count();
    }

    private void match(Source source, int line, Kind kind, List<Site> all) {
        List<Token> tokens = source.tokens(line, kind);
        List<Site> sites = new ArrayList<>();
        for (Site site : all) {
            if (site.kind == kind) {
                sites.add(site);
            }
        }

        if (tokens.isEmpty() || sites.isEmpty()) {
            return;
        }

        if (kind == Kind.NUMBER || kind == Kind.STRING || kind == Kind.CALL) {
            // Only those with the same value belong together.
            Set<Object> seen = new HashSet<>();
            for (Token token : tokens) {
                if (seen.add(token.value)) {
                    List<Token> t = new ArrayList<>(tokens);
                    t.removeIf(o -> !o.value.equals(token.value));
                    List<Site> s = new ArrayList<>(sites);
                    s.removeIf(o -> !o.value.equals(token.value));
                    pair(s, t);
                }
            }
        } else if (kind == Kind.EQUALITY && sites.size() != tokens.size()) {
            // A jump on an int may compare it with 0 or be the compiler's own.
            sites.removeIf(s -> s.value != null);
            pair(sites, tokens);
        } else {
            pair(sites, tokens);
        }
    }

    private void pair(List<Site> sites, List<Token> tokens) {
        // The order is only sure within one method.
        if (sites.size() != tokens.size() || sites.size() > 1 && sites.stream().map(s -> s.method).distinct().count() > 1) {
            return;
        }

        Kind kind = sites.get(0).kind;
        if (sites.size() > 1 && kind != Kind.NUMBER && kind != Kind.STRING && kind != Kind.TRUE && kind != Kind.FALSE) {
            // Code runs an operator once it has its right side: the inner one of a + (b + c) first.
            Source source = sites.get(0).in.source;
            Map<Token, Integer> ends = new HashMap<>();
            tokens.forEach(t -> ends.put(t, rightSide(source, t)));
            tokens.sort((a, b) -> ends.get(a).equals(ends.get(b)) ? b.start - a.start : ends.get(a) - ends.get(b));
        }

        if (kind == Kind.RELATIONAL) {
            for (int i = 0; i < sites.size(); i++) {
                int operator = Arrays.asList(OPERATORS).indexOf(tokens.get(i).text);
                int jump = relation(sites.get(i).code.getOpcode());
                if (operator != jump && operator != 3 - jump) {
                    return;
                }
            }
        }

        for (int i = 0; i < sites.size(); i++) {
            change(sites.get(i), tokens.get(i), tokens.get(i).start, tokens.get(i).end);
        }
    }

    /** How strongly an operator binds; 0 for one that ends every expression before it, -1 for what is no operator. */
    private static int strength(Token token) {
        switch (token.text) {
            case "*": case "/": case "%": return 10;
            case "+": case "-": return 9;
            case "<<": case ">>": case ">>>": case "shl": case "shr": case "ushr": return 8;
            case "<": case ">": case "<=": case ">=": return 7;
            case "==": case "!=": case "===": case "!==": return 6;
            case "&": case "and": return 5;
            case "^": case "xor": return 4;
            case "|": case "or": return 3;
            case "&&": return 2;
            case "||": return 1;
            case ";": case ",": case "?": case ":": case "=": case "->": case "{": case "}": return 0;
            default: return token.text.length() > 1 && token.text.endsWith("=") ? 0 : -1;
        }
    }

    /** Where the right side of an operator ends. A call's is its arguments. */
    private static int rightSide(Source source, Token token) {
        if (token.kind == Kind.CALL || token.text.equals("++") || token.text.equals("--")) {
            return token.end;
        }

        int own = token.kind == Kind.NEG ? 11 : strength(token);
        int depth = 0;
        int at = token.index + 1;
        int first = at;
        for (; at < source.tokens.size(); at++) {
            Token t = source.tokens.get(at);
            if ("([{".contains(t.text)) {
                depth++;
            } else if (")]}".contains(t.text)) {
                if (depth-- == 0) {
                    break;
                }
            } else if (depth == 0 && at > first) {
                int other = strength(t);
                // Without a semicolon, a line break ends a statement.
                if (other >= 0 && other <= own || source.text.substring(source.tokens.get(at - 1).end, t.start).indexOf('\n') >= 0) {
                    break;
                }
            }
        }

        return at < source.tokens.size() ? source.tokens.get(at).start : source.text.length();
    }

    /** The operator of a jump: an index of OPERATORS. */
    private static int relation(int opcode) {
        switch (opcode) {
            case Opcodes.IF_ICMPLT: case Opcodes.IFLT: return 0;
            case Opcodes.IF_ICMPLE: case Opcodes.IFLE: return 1;
            case Opcodes.IF_ICMPGT: case Opcodes.IFGT: return 2;
            case Opcodes.IF_ICMPGE: case Opcodes.IFGE: return 3;
            default: return -1;
        }
    }

    private static AbstractInsnNode previous(AbstractInsnNode node) {
        AbstractInsnNode at = node.getPrevious();
        while (at != null && at.getOpcode() < 0) {
            at = at.getPrevious();
        }

        return at;
    }

    private static AbstractInsnNode following(AbstractInsnNode node) {
        AbstractInsnNode at = node == null ? null : node.getNext();
        while (at != null && at.getOpcode() < 0) {
            at = at.getNext();
        }

        return at;
    }

    /** The instructions of a method that can be changed, with their lines. */
    private List<Site> sites(Compiled c, MethodNode method) {
        List<Site> sites = new ArrayList<>();
        int line = 0;
        boolean enumValues = (c.node.access & Opcodes.ACC_ENUM) != 0 && method.name.equals("<clinit>");
        for (AbstractInsnNode node : method.instructions) {
            if (node instanceof LineNumberNode) {
                line = ((LineNumberNode) node).line;
                continue;
            }

            int opcode = node.getOpcode();
            Kind kind = null;
            Object value = null;
            Object constant = constant(node);
            if (constant instanceof String) {
                kind = Kind.STRING;
                value = constant;
            } else if (constant != null) {
                AbstractInsnNode after = following(node);
                AbstractInsnNode before = previous(node);
                int a = after == null ? -1 : after.getOpcode();
                boolean ofArray = before != null && before.getOpcode() == Opcodes.DUP && (previous(before) == null || previous(before).getOpcode() != Opcodes.NEW)
                    || (a == Opcodes.NEWARRAY || a == Opcodes.ANEWARRAY) && following(after) != null && following(after).getOpcode() == Opcodes.DUP;
                boolean ofDefaults = a == Opcodes.ACONST_NULL && following(after) instanceof MethodInsnNode && ((MethodInsnNode) following(after)).name.endsWith("$default");
                if (!ofArray && !ofDefaults && !enumValues && !isCondition(node)) {
                    kind = Kind.NUMBER;
                    value = ((Number) constant).doubleValue();
                    if (constant.equals(0) || constant.equals(1)) {
                        sites.add(new Site(c, method, node, constant.equals(1) ? Kind.TRUE : Kind.FALSE, line, null));
                    }
                }
            } else if (opcode >= Opcodes.IADD && opcode <= Opcodes.DREM) {
                kind = Kind.values()[(opcode - Opcodes.IADD) / 4];
            } else if (opcode >= Opcodes.INEG && opcode <= Opcodes.DNEG) {
                kind = Kind.NEG;
            } else if (opcode == Opcodes.ISHL || opcode == Opcodes.LSHL) {
                kind = Kind.SHL;
            } else if (opcode >= Opcodes.ISHR && opcode <= Opcodes.LUSHR) {
                kind = Kind.SHR;
            } else if (opcode == Opcodes.IAND || opcode == Opcodes.LAND) {
                kind = Kind.AND;
            } else if (opcode == Opcodes.IOR || opcode == Opcodes.LOR) {
                kind = Kind.OR;
            } else if (opcode == Opcodes.IXOR || opcode == Opcodes.LXOR) {
                Object mask = constant(previous(node));
                kind = mask instanceof Number && ((Number) mask).longValue() == -1 ? null : Kind.XOR;
            } else if (opcode == Opcodes.IINC) {
                // The compiler's own counters have no name in the line.
                LocalVariableNode counter = local(method, node, ((IincInsnNode) node).var);
                if (counter != null && c.source.names(line, counter.name)) {
                    kind = ((IincInsnNode) node).incr > 0 ? Kind.ADD : Kind.SUB;
                }
            } else if (relation(opcode) >= 0) {
                kind = Kind.RELATIONAL;
            } else if (opcode == Opcodes.IF_ICMPEQ || opcode == Opcodes.IF_ICMPNE || opcode == Opcodes.IF_ACMPEQ || opcode == Opcodes.IF_ACMPNE
                || opcode == Opcodes.IFNULL || opcode == Opcodes.IFNONNULL) {
                kind = Kind.EQUALITY;
            } else if (opcode == Opcodes.IFEQ || opcode == Opcodes.IFNE) {
                AbstractInsnNode before = previous(node);
                int b = before == null ? -1 : before.getOpcode();
                boolean compared = b >= Opcodes.LCMP && b <= Opcodes.DCMPG;
                kind = compared || !isBoolean(method, before) ? Kind.EQUALITY : Kind.CONDITION;
                value = compared ? null : "int";
            } else if (node instanceof MethodInsnNode) {
                MethodInsnNode call = (MethodInsnNode) node;
                if (isEquals(call)) {
                    kind = Kind.EQUALITY;
                } else if (call.desc.endsWith(")V") && project.contains(call.owner)
                    // Of these only the class's own private methods can be called from another place.
                    && (opcode != Opcodes.INVOKESPECIAL || call.owner.equals(c.node.name) && !call.name.equals("<init>"))) {
                    kind = Kind.CALL;
                    value = call.name;
                }
            }

            if (kind != null) {
                sites.add(new Site(c, method, node, kind, line, value));
            }
        }

        return sites;
    }

    /** How Kotlin and Scala compile == between objects. */
    private static boolean isEquals(MethodInsnNode call) {
        return call.owner.equals("kotlin/jvm/internal/Intrinsics") && call.name.equals("areEqual")
            || call.owner.equals("scala/runtime/BoxesRunTime") && call.name.equals("equals");
    }

    private static Object constant(AbstractInsnNode node) {
        if (node == null) {
            return null;
        }

        int opcode = node.getOpcode();
        if (opcode >= Opcodes.ICONST_M1 && opcode <= Opcodes.ICONST_5) {
            return opcode - Opcodes.ICONST_0;
        }

        switch (opcode) {
            case Opcodes.LCONST_0: return 0L;
            case Opcodes.LCONST_1: return 1L;
            case Opcodes.FCONST_0: return 0f;
            case Opcodes.FCONST_1: return 1f;
            case Opcodes.FCONST_2: return 2f;
            case Opcodes.DCONST_0: return 0d;
            case Opcodes.DCONST_1: return 1d;
            case Opcodes.BIPUSH: case Opcodes.SIPUSH: return ((IntInsnNode) node).operand;
            case Opcodes.LDC:
                Object value = ((LdcInsnNode) node).cst;
                return value instanceof Number || value instanceof String ? value : null;
            default: return null;
        }
    }

    /** Whether a constant is a half of "a condition as a value": 1, goto, 0. */
    private static boolean isCondition(AbstractInsnNode node) {
        AbstractInsnNode after = following(node);
        AbstractInsnNode before = previous(node);
        return after != null && after.getOpcode() == Opcodes.GOTO && isBit(node) && isBit(following(after))
            || before != null && before.getOpcode() == Opcodes.GOTO && isBit(node) && isBit(previous(before));
    }

    private static boolean isBit(AbstractInsnNode node) {
        return node != null && (node.getOpcode() == Opcodes.ICONST_0 || node.getOpcode() == Opcodes.ICONST_1);
    }

    private static LocalVariableNode local(MethodNode method, AbstractInsnNode node, int variable) {
        if (method.localVariables != null) {
            int at = method.instructions.indexOf(node);
            for (LocalVariableNode local : method.localVariables) {
                if (local.index == variable && method.instructions.indexOf(local.start) <= at && at < method.instructions.indexOf(local.end)) {
                    return local;
                }
            }
        }

        return null;
    }

    private static boolean isBoolean(MethodNode method, AbstractInsnNode node) {
        if (node == null) {
            return true;
        }

        if (node instanceof MethodInsnNode) {
            return ((MethodInsnNode) node).desc.endsWith(")Z");
        }

        if (node instanceof FieldInsnNode) {
            return ((FieldInsnNode) node).desc.equals("Z");
        }

        LocalVariableNode local = node.getOpcode() == Opcodes.ILOAD ? local(method, node, ((VarInsnNode) node).var) : null;
        if (local != null) {
            return local.desc.equals("Z");
        }

        int opcode = node.getOpcode();
        return !(opcode >= Opcodes.IADD && opcode <= Opcodes.LXOR || opcode == Opcodes.ARRAYLENGTH || opcode == Opcodes.IALOAD);
    }

    /** The id of a mutant, 0 when its mutator does not take part. */
    private int add(Site site, String mutator, int start, int end, String replacement, String change) {
        String id = "bytecode." + mutator;
        if (!on.contains(id)) {
            return 0;
        }

        String member = site.method.name + (site.method.name.startsWith("<") ? "" : "()");
        site.in.mutants.add(new String[] {
            String.valueOf(next), id, site.in.source.path, String.valueOf(start), String.valueOf(end - start),
            site.method.name.equals("<clinit>") ? "1" : "0", escape(replacement), escape("bytecode of " + member + ": " + change),
            site.in.hash + ":" + site.in.node.name + ":" + site.in.mutants.size(),
        });
        return next++;
    }

    private static String escape(String text) {
        return text.replace("\\", "\\\\").replace("\t", "\\t").replace("\r", "\\r").replace("\n", "\\n");
    }

    private static MethodInsnNode call(String name, String descriptor) {
        return new MethodInsnNode(Opcodes.INVOKESTATIC, OPS, name, descriptor, false);
    }

    private static AbstractInsnNode push(int value) {
        return value >= -1 && value <= 5 ? new InsnNode(Opcodes.ICONST_0 + value)
            : value >= Short.MIN_VALUE && value <= Short.MAX_VALUE ? new IntInsnNode(value >= -128 && value <= 127 ? Opcodes.BIPUSH : Opcodes.SIPUSH, value)
            : new LdcInsnNode(value);
    }

    /** Puts the mutants of an instruction in its place. The token is null for code without a source. */
    private void change(Site site, Token token, int start, int end) {
        InsnList code = new InsnList();
        AbstractInsnNode node = site.code;
        InsnList method = site.method.instructions;
        int opcode = node.getOpcode();
        String text = token == null ? null : token.text;
        String shown = site.in.source.text.substring(start, end);
        String type = "IJFD".substring((opcode - Opcodes.IADD & 3), (opcode - Opcodes.IADD & 3) + 1);
        switch (site.kind) {
            case ADD: case SUB: {
                boolean plus = site.kind == Kind.ADD;
                int id = add(site, plus ? "arith.add-to-sub" : "arith.sub-to-add", start, end,
                    text == null ? shown : plus ? text.replace('+', '-') : text.replace('-', '+'), plus ? "+ to -" : "- to +");
                if (id == 0) {
                    return;
                }

                if (node instanceof IincInsnNode) {
                    IincInsnNode increment = (IincInsnNode) node;
                    code.add(new VarInsnNode(Opcodes.ILOAD, increment.var));
                    code.add(push(Math.abs(increment.incr)));
                    code.add(push(id));
                    code.add(call(plus ? "add" : "sub", "(III)I"));
                    code.add(new VarInsnNode(Opcodes.ISTORE, increment.var));
                } else {
                    code.add(push(id));
                    code.add(call(plus ? "add" : "sub", "(" + type + type + "I)" + type));
                }

                break;
            }
            case MUL: case DIV: case REM: {
                String name = site.kind.name().toLowerCase(java.util.Locale.ROOT);
                String to = site.kind == Kind.MUL ? "/" : "*";
                String from = site.kind == Kind.MUL ? "*" : site.kind == Kind.DIV ? "/" : "%";
                int id = add(site, "arith." + name + "-to-" + (site.kind == Kind.MUL ? "div" : "mul"), start, end, text.replace(from, to), from + " to " + to);
                if (id == 0) {
                    return;
                }

                code.add(push(id));
                code.add(call(name, "(" + type + type + "I)" + type));
                break;
            }
            case AND: case OR: case XOR: case SHL: case SHR: {
                String name = site.kind.name().toLowerCase(java.util.Locale.ROOT);
                boolean shift = site.kind == Kind.SHL || site.kind == Kind.SHR;
                String other = site.kind == Kind.AND ? "or" : site.kind == Kind.SHL ? "shr" : site.kind == Kind.SHR ? "shl" : "and";
                // Kotlin has words for these.
                boolean word = Character.isLetter(text.charAt(0));
                String symbol = other.equals("or") ? "|" : other.equals("and") ? "&" : other.equals("shr") ? ">>" : "<<";
                String to = word ? other : text.replaceFirst("[&|^]|>>>?|<<", symbol);
                int id = add(site, "bitwise." + name + "-to-" + other, start, end, to, text + " to " + to);
                if (id == 0) {
                    return;
                }

                boolean wide = opcode == Opcodes.LAND || opcode == Opcodes.LOR || opcode == Opcodes.LXOR || opcode == Opcodes.LSHL || opcode == Opcodes.LSHR || opcode == Opcodes.LUSHR;
                boolean unsigned = opcode == Opcodes.IUSHR || opcode == Opcodes.LUSHR;
                String t = wide ? "J" : "I";
                code.add(push(id));
                code.add(call(unsigned ? "ushr" : name, "(" + t + (shift ? "I" : t) + "I)" + t));
                break;
            }
            case NEG: {
                int id = add(site, "unary.negate-removal", start, end, "", "-x to x");
                if (id == 0) {
                    return;
                }

                code.add(push(id));
                code.add(call("neg", "(" + type + "I)" + type));
                break;
            }
            case RELATIONAL: {
                JumpInsnNode jump = (JumpInsnNode) node;
                int relation = relation(opcode);
                // Compilers jump over the code of a condition that is false.
                int operator = token == null ? 3 - relation : Arrays.asList(OPERATORS).indexOf(text);
                int boundary = add(site, "compare." + NAMES[operator] + "-to-" + NAMES[operator ^ 1], start, end, token == null ? shown : OPERATORS[operator ^ 1], OPERATORS[operator] + " to " + OPERATORS[operator ^ 1]);
                int negated = add(site, "compare." + NAMES[operator] + "-to-" + NAMES[3 - operator], start, end, token == null ? shown : OPERATORS[3 - operator], OPERATORS[operator] + " to " + OPERATORS[3 - operator]);
                if (boundary == 0 && negated == 0) {
                    return;
                }

                String of = "I";
                AbstractInsnNode before = previous(node);
                if (opcode >= Opcodes.IFEQ && opcode <= Opcodes.IFLE) {
                    int compared = before == null ? -1 : before.getOpcode();
                    if (compared >= Opcodes.LCMP && compared <= Opcodes.DCMPG) {
                        // With the numbers themselves, one that is not a number is neither less nor greater.
                        of = compared == Opcodes.LCMP ? "J" : compared <= Opcodes.FCMPG ? "F" : "D";
                        method.remove(before);
                    } else {
                        code.add(push(0));
                    }
                }

                code.add(push(operator));
                code.add(push(boundary));
                code.add(push(negated));
                code.add(call("compare", "(" + of + of + "III)Z"));
                code.add(new JumpInsnNode(operator == relation ? Opcodes.IFNE : Opcodes.IFEQ, jump.label));
                break;
            }
            case EQUALITY: {
                boolean jumpsWhenSame = opcode == Opcodes.IF_ICMPEQ || opcode == Opcodes.IF_ACMPEQ || opcode == Opcodes.IFNULL || opcode == Opcodes.IFEQ;
                boolean equal = token == null ? !jumpsWhenSame : text.startsWith("==");
                String to = token == null ? shown : equal ? text.replaceFirst("=", "!") : text.replaceFirst("!", "=");
                int id = add(site, equal ? "compare.eq-to-ne" : "compare.ne-to-eq", start, end, to, equal ? "== to !=" : "!= to ==");
                if (id == 0) {
                    return;
                }

                if (node instanceof MethodInsnNode) {
                    code.add(push(id));
                    code.add(call("not", "(ZI)Z"));
                    method.insert(node, code);
                    return;
                }

                boolean objects = opcode == Opcodes.IF_ACMPEQ || opcode == Opcodes.IF_ACMPNE || opcode == Opcodes.IFNULL || opcode == Opcodes.IFNONNULL;
                if (opcode == Opcodes.IFNULL || opcode == Opcodes.IFNONNULL) {
                    code.add(new InsnNode(Opcodes.ACONST_NULL));
                } else if (opcode == Opcodes.IFEQ || opcode == Opcodes.IFNE) {
                    code.add(push(0));
                }

                code.add(push(id));
                code.add(call("same", objects ? "(Ljava/lang/Object;Ljava/lang/Object;I)Z" : "(III)Z"));
                code.add(new JumpInsnNode(jumpsWhenSame ? Opcodes.IFNE : Opcodes.IFEQ, ((JumpInsnNode) node).label));
                break;
            }
            case CONDITION: {
                int id = add(site, "condition.negate", start, end, shown, "a condition to its opposite");
                if (id == 0) {
                    return;
                }

                code.add(push(id));
                code.add(call("not", "(ZI)Z"));
                method.insertBefore(node, code);
                return;
            }
            case NUMBER: {
                Object value = constant(node);
                int step = token.negative ? -1 : 1;
                Object other = value instanceof Integer ? (Object) ((Integer) value + step) : value instanceof Long ? (Object) ((Long) value + step)
                    : value instanceof Float ? (Object) ((Float) value + step) : (Object) ((Double) value + step);
                char last = text.charAt(text.length() - 1);
                boolean suffix = "lL".indexOf(last) >= 0 || "fFdD".indexOf(last) >= 0 && !text.startsWith("0x") && !text.startsWith("0X");
                String to = (token.negative ? negate(other) : other) + (suffix ? String.valueOf(last) : "");
                int id = add(site, "number.increment", start, end, to, text + " to " + to);
                if (id == 0) {
                    return;
                }

                String t = value instanceof Integer ? "I" : value instanceof Long ? "J" : value instanceof Float ? "F" : "D";
                code.add(new LdcInsnNode(other));
                code.add(push(id));
                code.add(call("constant", "(" + t + t + "I)" + t));
                method.insert(node, code);
                return;
            }
            case TRUE: case FALSE: {
                boolean isTrue = site.kind == Kind.TRUE;
                int id = add(site, isTrue ? "boolean.true-to-false" : "boolean.false-to-true", start, end, token == null ? shown : isTrue ? "false" : "true", isTrue ? "true to false" : "false to true");
                if (id == 0) {
                    return;
                }

                code.add(push(isTrue ? 0 : 1));
                code.add(push(id));
                code.add(call("constant", "(III)I"));
                method.insert(node, code);
                return;
            }
            case STRING: {
                boolean empty = ((String) site.value).isEmpty();
                int id = add(site, empty ? "string.empty-to-text" : "string.to-empty", start, end, empty ? "\"mutate.net\"" : "\"\"", empty ? "\"\" to \"mutate.net\"" : "a text to \"\"");
                if (id == 0) {
                    return;
                }

                code.add(new LdcInsnNode(empty ? "mutate.net" : ""));
                code.add(push(id));
                code.add(call("constant", "(Ljava/lang/String;Ljava/lang/String;I)Ljava/lang/String;"));
                method.insert(node, code);
                return;
            }
            default: {
                MethodInsnNode original = (MethodInsnNode) node;
                int id = add(site, "call.remove-void", start, end, token == null ? shown : "", "the call of " + original.name + "() removed");
                if (id == 0) {
                    return;
                }

                code.add(wrap(site.in, original, id));
                break;
            }
        }

        method.insert(node, code);
        method.remove(node);
    }

    private static Object negate(Object number) {
        return number instanceof Integer ? (Object) (-(Integer) number) : number instanceof Long ? (Object) (-(Long) number)
            : number instanceof Float ? (Object) (-(Float) number) : (Object) (-(Double) number);
    }

    /** A method of the class that makes the call unless the mutant is on: a jump here needs no stack map of the project's. */
    private static MethodInsnNode wrap(Compiled in, MethodInsnNode original, int id) {
        boolean isStatic = original.getOpcode() == Opcodes.INVOKESTATIC;
        boolean isInterface = (in.node.access & Opcodes.ACC_INTERFACE) != 0;
        String descriptor = isStatic ? original.desc : "(L" + original.owner + ";" + original.desc.substring(1);
        String name = "mutatenet$call" + ++in.calls;
        MethodNode wrapper = new MethodNode(Opcodes.ACC_STATIC | Opcodes.ACC_SYNTHETIC | (isInterface ? Opcodes.ACC_PUBLIC : Opcodes.ACC_PRIVATE), name, descriptor, null, null);
        LabelNode calls = new LabelNode();
        wrapper.instructions.add(push(id));
        wrapper.instructions.add(new MethodInsnNode(Opcodes.INVOKESTATIC, "mutatenet/Switch", "on", "(I)Z", false));
        wrapper.instructions.add(new JumpInsnNode(Opcodes.IFEQ, calls));
        wrapper.instructions.add(new InsnNode(Opcodes.RETURN));
        wrapper.instructions.add(calls);
        wrapper.instructions.add(new FrameNode(Opcodes.F_SAME, 0, null, 0, null));
        int local = 0;
        for (Type argument : Type.getArgumentTypes(descriptor)) {
            wrapper.instructions.add(new VarInsnNode(argument.getOpcode(Opcodes.ILOAD), local));
            local += argument.getSize();
        }

        wrapper.instructions.add(new MethodInsnNode(original.getOpcode(), original.owner, original.name, original.desc, original.itf));
        wrapper.instructions.add(new InsnNode(Opcodes.RETURN));
        in.node.methods.add(wrapper);
        return new MethodInsnNode(Opcodes.INVOKESTATIC, in.node.name, name, descriptor, isInterface);
    }

    private static final Collection<String> WORDS = Arrays.asList("return", "case", "in", "is", "else", "when", "yield", "throw", "and", "or", "xor", "shl", "shr", "ushr", "match", "if", "while");

    /** The words, literals and operators of a Java, Kotlin, Scala or Groovy file, without comments. */
    private static List<Token> tokenize(String text) {
        List<Token> tokens = new ArrayList<>();
        int i = 0;
        while (i < text.length()) {
            char c = text.charAt(i);
            if (Character.isWhitespace(c)) {
                i++;
                continue;
            }

            int start = i;
            if (text.startsWith("//", i)) {
                i = until(text, "\n", i);
                continue;
            }

            if (text.startsWith("/*", i)) {
                i = Math.min(text.length(), until(text, "*/", i + 2) + 2);
                continue;
            }

            Token token;
            if (text.startsWith("\"\"\"", i)) {
                i = Math.min(text.length(), until(text, "\"\"\"", i + 3) + 3);
                token = new Token(start, i, "\"\"\"");
            } else if (c == '"' || c == '\'') {
                i++;
                while (i < text.length() && text.charAt(i) != c && text.charAt(i) != '\n') {
                    i += text.charAt(i) == '\\' ? 2 : 1;
                }

                i = Math.min(text.length(), i + 1);
                token = new Token(start, i, text.substring(start, i));
                String value = token.text.length() > 1 ? token.text.substring(1, token.text.length() - 1) : "";
                // One with an escape or a value inside is not what the class has.
                if (c == '"' && value.indexOf('\\') < 0 && value.indexOf('$') < 0) {
                    token.kind = Kind.STRING;
                    token.value = value;
                }
            } else if (Character.isDigit(c)) {
                boolean hex = c == '0' && i + 1 < text.length() && (text.charAt(i + 1) | 32) == 'x';
                while (i < text.length() && (Character.isLetterOrDigit(text.charAt(i)) || text.charAt(i) == '_'
                    || text.charAt(i) == '.' && i + 1 < text.length() && Character.isDigit(text.charAt(i + 1))
                    || (text.charAt(i) == '-' || text.charAt(i) == '+') && !hex && (text.charAt(i - 1) | 32) == 'e')) {
                    i++;
                }

                token = new Token(start, i, text.substring(start, i));
                Double value = number(token.text);
                if (value != null) {
                    boolean negative = !tokens.isEmpty() && tokens.get(tokens.size() - 1).kind == Kind.NEG;
                    if (negative) {
                        // The minus belongs to the number.
                        tokens.get(tokens.size() - 1).kind = null;
                    }

                    token.kind = Kind.NUMBER;
                    token.negative = negative;
                    token.value = negative ? 0.0 - value : value;
                }
            } else if (Character.isJavaIdentifierStart(c)) {
                while (i < text.length() && Character.isJavaIdentifierPart(text.charAt(i))) {
                    i++;
                }

                token = new Token(start, i, text.substring(start, i));
                token.kind = word(token.text);
            } else {
                i++;
                String next = operator(text, start);
                i = start + next.length();
                token = new Token(start, i, next);
                token.kind = kind(next, tokens, text, start, i);
            }

            tokens.add(token);
        }

        for (int t = 0; t + 1 < tokens.size(); t++) {
            Token name = tokens.get(t);
            if (name.kind == null && Character.isJavaIdentifierStart(name.text.charAt(0)) && tokens.get(t + 1).text.equals("(")) {
                int depth = 0;
                for (int e = t + 1; e < tokens.size(); e++) {
                    depth += tokens.get(e).text.equals("(") ? 1 : tokens.get(e).text.equals(")") ? -1 : 0;
                    if (depth == 0) {
                        Token called = new Token(name.start, tokens.get(e).end, name.text);
                        called.kind = Kind.CALL;
                        called.value = name.text;
                        tokens.set(t, called);
                        break;
                    }
                }
            }
        }

        return tokens;
    }

    private static int until(String text, String end, int from) {
        int at = text.indexOf(end, from);
        return at < 0 ? text.length() : at;
    }

    private static final String[] LONG_OPERATORS = {">>>=", ">>>", "<<=", ">>=", "===", "!==", "<<", ">>", "<=", ">=", "==", "!=", "&&", "||", "++", "--", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "->", "=>", "<-", "::"};

    private static String operator(String text, int at) {
        for (String o : LONG_OPERATORS) {
            if (text.startsWith(o, at)) {
                return o;
            }
        }

        return text.substring(at, at + 1);
    }

    private static Kind word(String word) {
        switch (word) {
            case "true": return Kind.TRUE;
            case "false": return Kind.FALSE;
            case "and": return Kind.AND;
            case "or": return Kind.OR;
            case "xor": return Kind.XOR;
            case "shl": return Kind.SHL;
            case "shr": case "ushr": return Kind.SHR;
            default: return null;
        }
    }

    private static Kind kind(String operator, List<Token> before, String text, int start, int end) {
        Token last = before.isEmpty() ? null : before.get(before.size() - 1);
        boolean prefix = last == null || !(Character.isJavaIdentifierPart(last.text.charAt(0)) || last.text.equals(")") || last.text.equals("]") || last.text.charAt(0) == '"')
            || WORDS.contains(last.text);
        boolean spaced = start > 0 && Character.isWhitespace(text.charAt(start - 1)) && end < text.length() && Character.isWhitespace(text.charAt(end));
        switch (operator) {
            case "+": return prefix ? null : Kind.ADD;
            case "+=": case "++": return Kind.ADD;
            case "-": return prefix ? Kind.NEG : Kind.SUB;
            case "-=": case "--": return Kind.SUB;
            case "*": return prefix ? null : Kind.MUL;
            case "*=": return Kind.MUL;
            case "/": case "/=": return Kind.DIV;
            case "%": case "%=": return Kind.REM;
            case "&": case "&=": return Kind.AND;
            case "|": case "|=": return Kind.OR;
            case "^": case "^=": return Kind.XOR;
            case "<<": case "<<=": return Kind.SHL;
            case ">>": case ">>>": case ">>=": case ">>>=": return spaced ? Kind.SHR : null;
            // Without spaces they are most likely the brackets of a generic type.
            case "<": case ">": return spaced ? Kind.RELATIONAL : null;
            case "<=": case ">=": return Kind.RELATIONAL;
            case "==": case "!=": case "===": case "!==": return Kind.EQUALITY;
            default: return null;
        }
    }

    private static Double number(String text) {
        String digits = text.replace("_", "");
        try {
            if (digits.length() > 2 && digits.charAt(0) == '0' && "xXbB".indexOf(digits.charAt(1)) >= 0) {
                String plain = digits.substring(2).replaceAll("[lL]$", "");
                return (double) Long.parseUnsignedLong(plain, (digits.charAt(1) | 32) == 'x' ? 16 : 2);
            }

            return digits.length() > 1 && digits.charAt(0) == '0' && Character.isDigit(digits.charAt(1)) ? null : Double.valueOf(digits.replaceAll("[lLfFdD]$", ""));
        } catch (NumberFormatException e) {
            return null;
        }
    }
}
