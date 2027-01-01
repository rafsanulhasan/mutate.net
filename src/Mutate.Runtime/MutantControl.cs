// Mutate.CSharp embeds this file: it marks the copy it adds to a mutated assembly as generated and moves it to
// the namespace MutateNet.Runtime, so that this project can be mutated like any other.
#pragma warning disable
namespace MutateNet.Runtime.Source
{
    using System;
    using System.IO;
    using System.IO.MemoryMappedFiles;
    using System.Threading;

    [global::System.Diagnostics.DebuggerNonUserCode]
    [global::System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    [global::System.Runtime.CompilerServices.CompilerGenerated]
    internal static unsafe partial class MutantControl
    {
        /// <summary>The environment variable that selects the active mutant when the process starts.</summary>
        public const string ActiveMutantVariable = "MUTATE_ACTIVE_MUTANT";

        /// <summary>The environment variable that turns on coverage capture when set to 1.</summary>
        public const string CaptureCoverageVariable = "MUTATE_CAPTURE_COVERAGE";

        /// <summary>
        /// The environment variable naming a control file shared with the runner. When set, the active mutant,
        /// the capture flag and the hits live in that file, mapped into memory, so a warm test host can switch
        /// mutants without restarting. Layout (4-byte ints): magic, active id, capture flag, mutant count, hit limit,
        /// the active mutant's hits, why the run stopped (<see cref="StoppedByHits"/> and the others; 0: it did not), flags
        /// (<see cref="Watch"/> and the others); then one hit counter per mutant id.
        /// </summary>
        public const string ControlFileVariable = "MUTATE_CONTROL_FILE";

        /// <summary>
        /// The value of <see cref="ControlFileVariable"/> in WebAssembly, where no file can be mapped: the page is allocated
        /// in the program's memory, which the JavaScript around it reads too, and its address goes to standard output on a
        /// line that starts with <see cref="HeapPagePrefix"/>.
        /// </summary>
        public const string HeapPage = "heap";

        /// <summary>The start of the line that says where a <see cref="HeapPage"/> is and how many counters it has.</summary>
        public const string HeapPagePrefix = "##mutate-page ";

        /// <summary>The environment variable with the hit limit of a <see cref="HeapPage"/>.</summary>
        public const string HitLimitVariable = "MUTATE_HIT_LIMIT";

        /// <summary>"MUT2": the runner writes it first, so a page of zeroes is never mistaken for a valid one.</summary>
        public const int ControlMagic = 0x4D555432;

        /// <summary>Bytes before the hit counters.</summary>
        public const int ControlHeaderSize = 32;

        /// <summary>The active mutant's code ran more often than its hit limit allows.</summary>
        public const int StoppedByHits = 1;

        /// <summary>The active mutant's code called itself until the stack was almost full.</summary>
        public const int StoppedByStack = 2;

        /// <summary>
        /// Another mutant's code ran more often than its own limit allows. The runner sets the watch flag, with the capture flag and
        /// every counter at minus its limit, once a run takes much longer than it should: a loop that the active mutant made
        /// endless need not hold the mutant itself.
        /// </summary>
        public const int StoppedByWatch = 3;

        /// <summary>
        /// A loop, or a method that can call itself, ran more often than its own limit allows while the watch flag was set. Their counters
        /// follow those of the mutants, and mutate.net adds the calls to <see cref="Loop"/> and <see cref="Enter"/> to the built assembly.
        /// </summary>
        public const int StoppedByGuard = 4;

        /// <summary>The flag that makes every counter stop the run at 0 (<see cref="StoppedByWatch"/>).</summary>
        public const int Watch = 1;

        /// <summary>
        /// The flag that makes a thread pause where the active mutant's code begins, so that another one can come between what it did
        /// before and what it does next. A mutant that only matters then is found every time, not by luck.
        /// </summary>
        public const int Pause = 2;

        /// <summary>The flag that runs the original code at the active mutant, with the same pauses: tests that fail then prove nothing.</summary>
        public const int Original = 4;

        /// <summary>After this many hits a run has no more pauses, so that code that runs very often still ends in time.</summary>
        public const int PausesPerRun = 100000;

        /// <summary>The message of the <see cref="HitLimitException"/> a mutant past its hit limit throws.</summary>
        public const string HitLimitMessage = "mutate.net: the active mutant's code ran more often than its hit limit allows (likely an endless loop). The run stops here.";

        private static int s_active = ReadActiveFromEnvironment();
        private static bool s_capture = Environment.GetEnvironmentVariable(CaptureCoverageVariable) == "1";
        private static byte[] s_hits = new byte[MutantCount + 1];

        // The mapped control page, or null. The acquired pointer keeps the mapping alive for the life of the process.
        private static int s_pageHits;
        private static int* s_page = AttachTo(Environment.GetEnvironmentVariable(ControlFileVariable));

        /// <summary>
        /// True when the given mutant is the active one. Placed mutants call this on every evaluation,
        /// so it is a field read and a compare (two reads from the control page) unless capture is on. The active
        /// mutant also counts its hits against the hit limit: an increment and a compare, with no lock.
        /// </summary>
        [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public static bool Is(int id)
        {
            int* page = s_page;
            if (page != null)
            {
                if (Volatile.Read(ref page[2]) != 0)
                {
                    HitPage(page, id, StoppedByWatch);
                }

                if (id != Volatile.Read(ref page[1]))
                {
                    return false;
                }

                // Racing threads may lose an increment; the limit is a guard against endless loops, not a count.
                int hits = page[5] + 1;
                page[5] = hits;
                int limit = page[4];
                if (limit != 0)
                {
                    if (hits > limit)
                    {
                        HitLimitReached(page, StoppedByHits);
                    }

                    EnsureStack(page);
                }

                return page[7] < Pause || PauseAt(page, hits);
            }

            if (s_capture)
            {
                Hit(id);
            }

            return id == Volatile.Read(ref s_active);
        }

        /// <summary>
        /// Like <see cref="Is"/>, without recording coverage: for the initializer of a static field whose reads are recorded
        /// instead (<see cref="Read"/>), since it runs for whichever test comes first.
        /// </summary>
        public static bool IsUnrecorded(int id)
        {
            return id == Active;
        }

        /// <summary>Returns <paramref name="value"/>, a static field's; the coverage pass counts it as a hit of the field's mutants, <paramref name="first"/> to <paramref name="last"/>.</summary>
        [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public static T Read<T>(T value, int first, int last)
        {
            int* page = s_page;
            if (page != null ? Volatile.Read(ref page[2]) != 0 : s_capture)
            {
                HitAll(page, first, last);
            }

            return value;
        }

        /// <summary>One pass of a loop: counts like the code of a mutant.</summary>
        [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public static void Loop(int id)
        {
            int* page = s_page;
            if (page != null && Volatile.Read(ref page[2]) != 0)
            {
                HitPage(page, id, StoppedByGuard);
            }
        }

        /// <summary>
        /// The start of a method that can call itself: counts, and stops endless recursion before it ends the process, whichever mutant is
        /// active and wherever it is.
        /// </summary>
        public static void Enter(int id)
        {
            Loop(id);
            int* page = s_page;
            if (page != null && page[4] != 0)
            {
                EnsureStack(page);
            }
        }

        /// <summary>Evaluates nothing more than its argument: lets a switched value stand where a statement is required (a for incrementor).</summary>
        [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public static void Discard<T>(T value)
        {
        }

        /// <summary>The active mutant id, or 0 when none is active.</summary>
        public static int Active
        {
            get
            {
                int* page = s_page;
                return page == null ? Volatile.Read(ref s_active) : (page[7] & Original) != 0 ? 0 : Volatile.Read(ref page[1]);
            }
        }

        /// <summary>How often the active mutant's code has run since it was activated; 0 when nobody counts.</summary>
        public static int ActiveHits
        {
            get
            {
                int* page = s_page;
                return page != null ? Volatile.Read(ref page[5]) : 0;
            }
        }

        /// <summary>True when a control file is attached.</summary>
        public static bool IsAttached
        {
            get { return s_page != null; }
        }

        /// <summary>Activates a mutant (0 deactivates all).</summary>
        public static void SetActive(int id)
        {
            int* page = s_page;
            if (page != null)
            {
                Volatile.Write(ref page[1], id);
            }
            else
            {
                Volatile.Write(ref s_active, id);
            }
        }

        /// <summary>Clears recorded hits and starts recording.</summary>
        public static void StartCoverage()
        {
            int* page = s_page;
            if (page != null)
            {
                int* hits = (int*)((byte*)page + ControlHeaderSize);
                for (int i = 0; i < s_pageHits; i++)
                {
                    hits[i] = 0;
                }

                Volatile.Write(ref page[2], 1);
            }
            else
            {
                Array.Clear(s_hits, 0, s_hits.Length);
                Volatile.Write(ref s_capture, true);
            }
        }

        /// <summary>Stops recording and returns the ids of every mutant reached since the last start.</summary>
        public static int[] StopCoverage()
        {
            int* page = s_page;
            if (page != null)
            {
                Volatile.Write(ref page[2], 0);
                int* pageHits = (int*)((byte*)page + ControlHeaderSize);
                byte[] copy = new byte[s_pageHits];
                for (int i = 0; i < copy.Length; i++)
                {
                    copy[i] = pageHits[i] != 0 ? (byte)1 : (byte)0;
                }

                return Collect(copy);
            }

            Volatile.Write(ref s_capture, false);
            return Collect(s_hits);
        }

        /// <summary>
        /// Maps a control file and switches to it. Returns false, and keeps the current mode, when the file is
        /// missing, too small for this assembly's mutants, or not written by the runner yet.
        /// </summary>
        public static bool AttachControlFile(string path)
        {
            int* page = Map(path);
            if (page == null)
            {
                return false;
            }

            s_page = page;
            return true;
        }

        private static int[] Collect(byte[] hits)
        {
            global::System.Collections.Generic.List<int> reached = new global::System.Collections.Generic.List<int>();
            for (int i = 1; i < hits.Length; i++)
            {
                if (hits[i] != 0)
                {
                    reached.Add(i);
                }
            }

            return reached.ToArray();
        }

        [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void HitAll(int* page, int first, int last)
        {
            for (int id = first; id <= last; id++)
            {
                if (page != null)
                {
                    HitPage(page, id, StoppedByWatch);
                }
                else
                {
                    Hit(id);
                }
            }
        }

        [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void Hit(int id)
        {
            byte[] hits = s_hits;
            if ((uint)id < (uint)hits.Length)
            {
                hits[id] = 1;
            }
        }

        [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void HitPage(int* page, int id, int reason)
        {
            if ((uint)id < (uint)s_pageHits)
            {
                // A counter per mutant: the runner derives each mutant's hit limit from it. It stops at the maximum.
                int* counter = (int*)((byte*)page + ControlHeaderSize) + id;
                int value = *counter;
                if (value != int.MaxValue)
                {
                    *counter = value + 1;
                }

                if (value >= 0 && (Volatile.Read(ref page[7]) & Watch) != 0)
                {
                    HitLimitReached(page, reason);
                }
            }
        }

        /// <summary>Lets another thread run, and says whether the mutant's code comes next, not the original.</summary>
        [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool PauseAt(int* page, int hits)
        {
            if (hits <= PausesPerRun)
            {
                Thread.Yield();
            }

            return (page[7] & Original) == 0;
        }

        /// <summary>
        /// Endless recursion would end the process. Mutated code that calls itself is stopped before the stack is full.
        /// </summary>
        [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void EnsureStack(int* page)
        {
            try
            {
                global::System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            }
            catch (InsufficientExecutionStackException)
            {
                HitLimitReached(page, StoppedByStack);
            }
        }

        /// <summary>
        /// Flags the page for the runner, which reports the mutant as a timeout, and throws to leave the loop. Every
        /// later hit throws again, so code that swallows the exception still cannot loop on.
        /// </summary>
        [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void HitLimitReached(int* page, int reason)
        {
            page[5] = page[4];
            if (page[6] == 0)
            {
                Volatile.Write(ref page[6], reason);
            }

            throw new HitLimitException();
        }

        internal static int* AttachTo(string path)
        {
            // Not through Console.Out, which test frameworks replace.
            return path == HeapPage ? Allocate(Console.OpenStandardOutput()) : Map(path); // without the variable: no such file
        }

        internal static int* Allocate(Stream output)
        {
            int slots = MutantCount + 1;
            byte[] empty = new byte[ControlHeaderSize + slots * 4];
            int* page = (int*)global::System.Runtime.InteropServices.Marshal.AllocHGlobal(empty.Length);
            int[] header = { ControlMagic, ReadNumber(ActiveMutantVariable), ReadNumber(CaptureCoverageVariable), MutantCount, ReadNumber(HitLimitVariable) };
            global::System.Runtime.InteropServices.Marshal.Copy(empty, 0, (IntPtr)page, empty.Length);
            global::System.Runtime.InteropServices.Marshal.Copy(header, 0, (IntPtr)page, header.Length);
            s_pageHits = slots;
            byte[] line = global::System.Text.Encoding.UTF8.GetBytes(HeapPagePrefix + ((long)page).ToString() + " " + slots.ToString() + "\n");
            output.Write(line, 0, line.Length);
            return page;
        }

        private static int* Map(string path)
        {
            try
            {
                // The runner keeps the file open too, so share it both ways.
                FileStream stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
                MemoryMappedFile file = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, false);
                MemoryMappedViewAccessor view = file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.ReadWrite);
                int hitSlots = view.ReadInt32(12) + 1;
                if (view.ReadInt32(0) != ControlMagic || hitSlots < MutantCount + 1 || stream.Length < ControlHeaderSize + (long)hitSlots * 4)
                {
                    using (file)
                    {
                        view.Dispose();
                    }

                    return null;
                }

                // The pointer stays acquired, so the view is never unmapped, even after a later attach.
                byte* pointer = null;
                view.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);
                s_pageHits = hitSlots;
                return (int*)pointer; // the view begins where the file does
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static int ReadActiveFromEnvironment()
        {
            return ReadNumber(ActiveMutantVariable);
        }

        private static int ReadNumber(string variable)
        {
            string value = Environment.GetEnvironmentVariable(variable);
            int number;
            return value != null && int.TryParse(value, out number) ? number : 0;
        }
    }

    /// <summary>
    /// Thrown by <see cref="MutantControl.Is"/> when the active mutant's code has run more often than its hit limit
    /// allows. The runner sees the flag on the control page and reports the mutant as a timeout.
    /// </summary>
    [global::System.Diagnostics.DebuggerNonUserCode]
    [global::System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    [global::System.Runtime.CompilerServices.CompilerGenerated]
    internal sealed class HitLimitException : Exception
    {
        public HitLimitException()
            : base(MutantControl.HitLimitMessage)
        {
        }

        /// <summary>Empty: after endless recursion it has tens of thousands of lines, which take a test framework seconds to report.</summary>
        public override string StackTrace
        {
            get { return ""; }
        }
    }

    /// <summary>Helpers for the async.configure-await-* mutants, outside MutantControl's unsafe context.</summary>
    [global::System.Diagnostics.DebuggerNonUserCode]
    [global::System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    [global::System.Runtime.CompilerServices.CompilerGenerated]
    internal static class MutantAwait
    {
        // The async.configure-await-capture mutant: x.ConfigureAwait(false) becomes ResumeOnCapturedContext(x).
        // Flipping the flag only shows when the await captures a context (see CapturedContext), and even then only when
        // the task is still running at the await: after a task that is already done nothing resumes anywhere. So the
        // mutant decides that race itself. With a context captured, x's outcome always comes through that context, as
        // the code after the await does: something is posted to it every time, and a caller that blocks the context's
        // only thread always deadlocks. Only a test that notices that kills the mutant; that a test reaches the await is
        // not enough. Without a context the flip changes nothing, so the mutant awaits x as the original does.

        public static global::System.Runtime.CompilerServices.ConfiguredTaskAwaitable ResumeOnCapturedContext(global::System.Threading.Tasks.Task task)
        {
            object context = CapturedContext();
            return (context == null ? task : PassThrough(task, context)).ConfigureAwait(true);
        }

        public static global::System.Runtime.CompilerServices.ConfiguredTaskAwaitable<T> ResumeOnCapturedContext<T>(global::System.Threading.Tasks.Task<T> task)
        {
            object context = CapturedContext();
            return (context == null ? task : PassThrough(task, context)).ConfigureAwait(true);
        }

#if NETCOREAPP || NETSTANDARD2_1_OR_GREATER
        public static global::System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable ResumeOnCapturedContext(global::System.Threading.Tasks.ValueTask task)
        {
            object context = CapturedContext();
            return (context == null ? task : new global::System.Threading.Tasks.ValueTask(PassThrough(task.AsTask(), context))).ConfigureAwait(true);
        }

        public static global::System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable<T> ResumeOnCapturedContext<T>(global::System.Threading.Tasks.ValueTask<T> task)
        {
            object context = CapturedContext();
            return (context == null ? task : new global::System.Threading.Tasks.ValueTask<T>(PassThrough(task.AsTask(), context))).ConfigureAwait(true);
        }
#endif

        // The async.configure-await-release mutant: x.ConfigureAwait(true) becomes ResumeOffCapturedContext(x).
        // Flipping the flag only shows when the await captures a context (a SynchronizationContext other than the
        // base class, or a TaskScheduler other than the default), and even then only when the task is still running
        // at the await: a task that is already done continues inline, still on the context. So the mutant decides
        // that race itself. With a context captured, the await waits for a task that is completed through that
        // context: once x completes, its outcome is passed on by a callback posted to the context (or queued to
        // the scheduler), which cannot run before the code holding the context has suspended at the await. The
        // continuation is then queued to the thread pool, never inlined, so the code after the await runs off the
        // context every time, with x's result or exception. Without a context there is nothing to leave and the
        // flip changes nothing, so the mutant awaits x exactly as the original does: an equivalent mutant, which
        // survives the same way on every run rather than flaking.

        public static global::System.Runtime.CompilerServices.ConfiguredTaskAwaitable ResumeOffCapturedContext(global::System.Threading.Tasks.Task task)
        {
            object context = CapturedContext();
            return (context == null ? task : PassThrough(task, context)).ConfigureAwait(context == null);
        }

        public static global::System.Runtime.CompilerServices.ConfiguredTaskAwaitable<T> ResumeOffCapturedContext<T>(global::System.Threading.Tasks.Task<T> task)
        {
            object context = CapturedContext();
            return (context == null ? task : PassThrough(task, context)).ConfigureAwait(context == null);
        }

#if NETCOREAPP || NETSTANDARD2_1_OR_GREATER
        public static global::System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable ResumeOffCapturedContext(global::System.Threading.Tasks.ValueTask task)
        {
            object context = CapturedContext();
            return (context == null ? task : new global::System.Threading.Tasks.ValueTask(PassThrough(task.AsTask(), context))).ConfigureAwait(context == null);
        }

        public static global::System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable<T> ResumeOffCapturedContext<T>(global::System.Threading.Tasks.ValueTask<T> task)
        {
            object context = CapturedContext();
            return (context == null ? task : new global::System.Threading.Tasks.ValueTask<T>(PassThrough(task.AsTask(), context))).ConfigureAwait(context == null);
        }
#endif

        /// <summary>What ConfigureAwait(true) would resume on, or null when it resumes anywhere.</summary>
        private static object CapturedContext()
        {
            SynchronizationContext synchronizationContext = SynchronizationContext.Current;
            if (synchronizationContext != null && synchronizationContext.GetType() != typeof(SynchronizationContext))
            {
                return synchronizationContext;
            }

            global::System.Threading.Tasks.TaskScheduler scheduler = global::System.Threading.Tasks.TaskScheduler.Current;
            return scheduler != global::System.Threading.Tasks.TaskScheduler.Default ? scheduler : null;
        }

        /// <summary>A task that ends as the given one does, but only once the context has run what is posted to it.</summary>
        private static global::System.Threading.Tasks.Task PassThrough(global::System.Threading.Tasks.Task task, object context)
        {
            global::System.Threading.Tasks.TaskCompletionSource<object> passed =
                new global::System.Threading.Tasks.TaskCompletionSource<object>(global::System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
            task.ContinueWith(
                delegate(global::System.Threading.Tasks.Task done)
                {
                    Through(context, delegate
                    {
                        if (done.IsFaulted) passed.TrySetException(done.Exception.InnerExceptions);
                        else if (done.IsCanceled) passed.TrySetCanceled();
                        else passed.TrySetResult(null);
                    });
                },
                CancellationToken.None,
                global::System.Threading.Tasks.TaskContinuationOptions.ExecuteSynchronously,
                global::System.Threading.Tasks.TaskScheduler.Default);
            return passed.Task;
        }

        private static global::System.Threading.Tasks.Task<T> PassThrough<T>(global::System.Threading.Tasks.Task<T> task, object context)
        {
            global::System.Threading.Tasks.TaskCompletionSource<T> passed =
                new global::System.Threading.Tasks.TaskCompletionSource<T>(global::System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
            task.ContinueWith(
                delegate(global::System.Threading.Tasks.Task<T> done)
                {
                    Through(context, delegate
                    {
                        if (done.IsFaulted) passed.TrySetException(done.Exception.InnerExceptions);
                        else if (done.IsCanceled) passed.TrySetCanceled();
                        else passed.TrySetResult(done.Result);
                    });
                },
                CancellationToken.None,
                global::System.Threading.Tasks.TaskContinuationOptions.ExecuteSynchronously,
                global::System.Threading.Tasks.TaskScheduler.Default);
            return passed.Task;
        }

        /// <summary>Runs the action on the context: after whatever holds it now, for a context that runs one thing at a time.</summary>
        private static void Through(object context, Action action)
        {
            SynchronizationContext synchronizationContext = context as SynchronizationContext;
            if (synchronizationContext != null)
            {
                synchronizationContext.Post(delegate(object state) { ((Action)state)(); }, action);
            }
            else
            {
                global::System.Threading.Tasks.Task.Factory.StartNew(
                    action, CancellationToken.None, global::System.Threading.Tasks.TaskCreationOptions.None, (global::System.Threading.Tasks.TaskScheduler)context);
            }
        }
    }

    /// <summary>
    /// What the async.whenall-to-whenany, async.whenany-to-whenall and parallel.* mutants run. They keep the type of the
    /// original call and settle what a plain swap would leave to timing.
    /// </summary>
    [global::System.Diagnostics.DebuggerNonUserCode]
    [global::System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    [global::System.Runtime.CompilerServices.CompilerGenerated]
    internal static class MutantParallel
    {
        // Task.WhenAll(tasks) becomes WhenFirst(tasks): done once one task is, whether it failed or not. Of the results, only
        // that task's is there, even when others are ready too, so a test that looks at all of them fails every time.
        // With fewer than two tasks there is nothing to leave out, and it waits as the original does.

        public static global::System.Threading.Tasks.Task WhenFirst(params global::System.Threading.Tasks.Task[] tasks)
        {
            return WhenFirst((global::System.Collections.Generic.IEnumerable<global::System.Threading.Tasks.Task>)tasks);
        }

        public static global::System.Threading.Tasks.Task WhenFirst(global::System.Collections.Generic.IEnumerable<global::System.Threading.Tasks.Task> tasks)
        {
            global::System.Threading.Tasks.Task[] all = new global::System.Collections.Generic.List<global::System.Threading.Tasks.Task>(tasks).ToArray();
            return all.Length < 2 ? global::System.Threading.Tasks.Task.WhenAll(all) : global::System.Threading.Tasks.Task.WhenAny(all);
        }

        public static global::System.Threading.Tasks.Task<T[]> WhenFirst<T>(params global::System.Threading.Tasks.Task<T>[] tasks)
        {
            return WhenFirst((global::System.Collections.Generic.IEnumerable<global::System.Threading.Tasks.Task<T>>)tasks);
        }

        public static global::System.Threading.Tasks.Task<T[]> WhenFirst<T>(global::System.Collections.Generic.IEnumerable<global::System.Threading.Tasks.Task<T>> tasks)
        {
            global::System.Threading.Tasks.Task<T>[] all = new global::System.Collections.Generic.List<global::System.Threading.Tasks.Task<T>>(tasks).ToArray();
            return all.Length < 2 ? global::System.Threading.Tasks.Task.WhenAll(all) : FirstResult(all);
        }

        private static async global::System.Threading.Tasks.Task<T[]> FirstResult<T>(global::System.Threading.Tasks.Task<T>[] all)
        {
            global::System.Threading.Tasks.Task<T> first = await global::System.Threading.Tasks.Task.WhenAny(all).ConfigureAwait(false);
            T[] results = new T[all.Length];
            if (first.Status == global::System.Threading.Tasks.TaskStatus.RanToCompletion)
            {
                results[Array.IndexOf(all, first)] = first.Result;
            }

            return results;
        }

        // Task.WhenAny(tasks) becomes WhenLast(tasks): it waits for every task, fails when one of them does, and gives the
        // task that ended last. Of tasks that are done already, WhenAny gives the first one and this the last one.

        public static global::System.Threading.Tasks.Task<global::System.Threading.Tasks.Task> WhenLast(params global::System.Threading.Tasks.Task[] tasks)
        {
            return WhenLast((global::System.Collections.Generic.IEnumerable<global::System.Threading.Tasks.Task>)tasks);
        }

        public static global::System.Threading.Tasks.Task<global::System.Threading.Tasks.Task> WhenLast(global::System.Collections.Generic.IEnumerable<global::System.Threading.Tasks.Task> tasks)
        {
            global::System.Threading.Tasks.Task[] all = new global::System.Collections.Generic.List<global::System.Threading.Tasks.Task>(tasks).ToArray();
            return all.Length < 2 ? global::System.Threading.Tasks.Task.WhenAny(all) : Last(all);
        }

        public static global::System.Threading.Tasks.Task<global::System.Threading.Tasks.Task<T>> WhenLast<T>(params global::System.Threading.Tasks.Task<T>[] tasks)
        {
            return WhenLast((global::System.Collections.Generic.IEnumerable<global::System.Threading.Tasks.Task<T>>)tasks);
        }

        public static global::System.Threading.Tasks.Task<global::System.Threading.Tasks.Task<T>> WhenLast<T>(global::System.Collections.Generic.IEnumerable<global::System.Threading.Tasks.Task<T>> tasks)
        {
            global::System.Threading.Tasks.Task<T>[] all = new global::System.Collections.Generic.List<global::System.Threading.Tasks.Task<T>>(tasks).ToArray();
            return all.Length < 2 ? global::System.Threading.Tasks.Task.WhenAny(all) : Last(all);
        }

        private static async global::System.Threading.Tasks.Task<TTask> Last<TTask>(TTask[] all)
            where TTask : global::System.Threading.Tasks.Task
        {
            TTask last = null;
            global::System.Threading.Tasks.Task[] ends = new global::System.Threading.Tasks.Task[all.Length];
            for (int i = 0; i < all.Length; i++)
            {
                TTask task = all[i];
                ends[i] = task.ContinueWith(
                    delegate(global::System.Threading.Tasks.Task done) { Volatile.Write(ref last, task); },
                    CancellationToken.None,
                    global::System.Threading.Tasks.TaskContinuationOptions.ExecuteSynchronously,
                    global::System.Threading.Tasks.TaskScheduler.Default);
            }

            await global::System.Threading.Tasks.Task.WhenAll(ends).ConfigureAwait(false);
            global::System.Threading.Tasks.Task.WhenAll(all).GetAwaiter().GetResult(); // all have ended: fails as they did
            return last;
        }

        /// <summary>The parallel.first-item-only mutant: what Parallel.ForEach and Parallel.ForEachAsync get to go through.</summary>
        public static global::System.Collections.Generic.IEnumerable<T> FirstItem<T>(global::System.Collections.Generic.IEnumerable<T> source)
        {
            return source == null ? null : FirstOf(source);
        }

        private static global::System.Collections.Generic.IEnumerable<T> FirstOf<T>(global::System.Collections.Generic.IEnumerable<T> source)
        {
            foreach (T item in source)
            {
                yield return item;
                yield break;
            }
        }

        /// <summary>The parallel.one-at-a-time mutant: the loop's own options, but for how many items run at once.</summary>
        public static global::System.Threading.Tasks.ParallelOptions OneAtATime(global::System.Threading.Tasks.ParallelOptions options)
        {
            return options == null ? null : new global::System.Threading.Tasks.ParallelOptions
            {
                MaxDegreeOfParallelism = 1,
                CancellationToken = options.CancellationToken,
                TaskScheduler = options.TaskScheduler,
            };
        }

        /// <summary>The same for a loop without options, or with only a cancellation token.</summary>
        public static global::System.Threading.Tasks.ParallelOptions OneAtATimeUntil(CancellationToken cancellationToken)
        {
            return new global::System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 1, CancellationToken = cancellationToken };
        }

        /// <summary>The parallel.ignore-failures mutant: the loop is waited for, but its exceptions are lost. A canceled loop stays canceled.</summary>
        public static async global::System.Threading.Tasks.Task IgnoreFailures(global::System.Threading.Tasks.Task loop)
        {
            try
            {
                await loop.ConfigureAwait(false);
            }
            catch (Exception) when (!loop.IsCanceled)
            {
            }
        }

#if NET6_0_OR_GREATER
        /// <summary>The first item of an asynchronous sequence.</summary>
        public static global::System.Collections.Generic.IAsyncEnumerable<T> FirstItemAsync<T>(global::System.Collections.Generic.IAsyncEnumerable<T> source)
        {
            return source == null ? null : new FirstAsync<T>(source, null);
        }

        private sealed class FirstAsync<T> : global::System.Collections.Generic.IAsyncEnumerable<T>, global::System.Collections.Generic.IAsyncEnumerator<T>
        {
            private readonly global::System.Collections.Generic.IAsyncEnumerable<T> _source;
            private readonly global::System.Collections.Generic.IAsyncEnumerator<T> _items;
            private bool _moved;

            public FirstAsync(global::System.Collections.Generic.IAsyncEnumerable<T> source, global::System.Collections.Generic.IAsyncEnumerator<T> items)
            {
                _source = source;
                _items = items;
            }

            public T Current { get { return _items.Current; } }

            public global::System.Collections.Generic.IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken)
            {
                return new FirstAsync<T>(_source, _source.GetAsyncEnumerator(cancellationToken));
            }

            public global::System.Threading.Tasks.ValueTask<bool> MoveNextAsync()
            {
                if (_moved)
                {
                    return new global::System.Threading.Tasks.ValueTask<bool>(false);
                }

                _moved = true;
                return _items.MoveNextAsync();
            }

            public global::System.Threading.Tasks.ValueTask DisposeAsync()
            {
                return _items.DisposeAsync();
            }
        }
#endif
    }
}
