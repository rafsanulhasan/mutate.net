import java.io.BufferedReader;
import java.io.IOException;
import java.io.InputStreamReader;
import java.io.PrintStream;
import java.io.StringWriter;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import javax.tools.Diagnostic;
import javax.tools.DiagnosticCollector;
import javax.tools.JavaCompiler;
import javax.tools.JavaFileObject;
import javax.tools.StandardJavaFileManager;
import javax.tools.ToolProvider;

/**
 * Compiles Java files for mutate.net in one warm process. Written by mutate.net for each run; do not edit.
 * Each line on standard input names a file with one argument of javac per line. The answer is "@@mutate " and the path
 * of a file with the errors: "path, tab, line, tab, column in bytes, tab, message", or "ok" when everything compiled.
 */
public final class MutateCompiler {
    public static void main(String[] args) throws IOException {
        PrintStream out = new PrintStream(System.out, true, "UTF-8");
        JavaCompiler compiler = ToolProvider.getSystemJavaCompiler();
        out.println("@@mutate " + (compiler == null ? "none" : "ready " + System.getProperty("java.specification.version")));
        if (compiler == null) {
            return;
        }

        BufferedReader in = new BufferedReader(new InputStreamReader(System.in, StandardCharsets.UTF_8));
        for (String line = in.readLine(); line != null; line = in.readLine()) {
            Path request = Paths.get(line);
            List<String> options = new ArrayList<>();
            List<String> files = new ArrayList<>();
            for (String argument : Files.readAllLines(request, StandardCharsets.UTF_8)) {
                (argument.endsWith(".java") ? files : options).add(argument);
            }

            DiagnosticCollector<JavaFileObject> diagnostics = new DiagnosticCollector<>();
            StringWriter other = new StringWriter();
            boolean compiled;
            try (StandardJavaFileManager manager = compiler.getStandardFileManager(diagnostics, Locale.ENGLISH, StandardCharsets.UTF_8)) {
                compiled = compiler.getTask(other, manager, diagnostics, options, null, manager.getJavaFileObjectsFromStrings(files)).call();
            } catch (RuntimeException e) {
                // A bad option, or an annotation processor that failed.
                other.append(String.valueOf(e));
                compiled = false;
            }

            if (compiled) {
                out.println("@@mutate ok");
                continue;
            }

            List<String> errors = new ArrayList<>();
            for (Diagnostic<? extends JavaFileObject> d : diagnostics.getDiagnostics()) {
                if (d.getKind() == Diagnostic.Kind.ERROR) {
                    errors.add(describe(d));
                }
            }

            if (other.getBuffer().length() > 0) {
                errors.add("\t0\t0\t" + oneLine(other.toString()));
            }

            Path answer = Paths.get(line + ".errors");
            Files.write(answer, errors, StandardCharsets.UTF_8);
            out.println("@@mutate " + answer);
        }
    }

    private static String describe(Diagnostic<? extends JavaFileObject> d) throws IOException {
        String message = oneLine(d.getMessage(Locale.ENGLISH));
        JavaFileObject source = d.getSource();
        if (source == null || d.getPosition() == Diagnostic.NOPOS) {
            return (source == null ? "" : source.toUri().getPath()) + "\t0\t0\t" + message;
        }

        // The column javac gives counts a tab as up to eight.
        CharSequence text = source.getCharContent(true);
        int at = (int) Math.min(d.getPosition(), text.length());
        int start = at;
        while (start > 0 && text.charAt(start - 1) != '\n') {
            start--;
        }

        int line = 1;
        for (int i = 0; i < start; i++) {
            if (text.charAt(i) == '\n') {
                line++;
            }
        }

        int column = text.subSequence(start, at).toString().getBytes(StandardCharsets.UTF_8).length + 1;
        return Paths.get(source.toUri()) + "\t" + line + "\t" + column + "\t" + message;
    }

    private static String oneLine(String text) {
        return text.trim().replaceAll("\\s+", " ");
    }
}
