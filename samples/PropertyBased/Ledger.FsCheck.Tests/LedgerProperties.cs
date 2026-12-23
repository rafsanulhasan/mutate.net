using FsCheck;
using FsCheck.Experimental;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace Ledger.Tests;

/// <summary>The same code tested with FsCheck: properties, a state machine, and threads started by the test itself.</summary>
public sealed class LedgerProperties
{
    [Property]
    public bool Minus_undoes_plus(int a, int b) =>
        new Money(a, "EUR").Plus(new Money(b, "EUR")).Minus(new Money(b, "EUR")).Cents == a;

    [Property]
    public bool Order_follows_the_amount(int a, int b) =>
        Math.Sign(new Money(a, "EUR").CompareTo(new Money(b, "EUR"))) == Math.Sign((long)a - b);

    [Property]
    public bool Equal_values_share_a_hash_code(int cents, NonNull<string> note)
    {
        var a = new Money(cents, "EUR", note.Get);
        var b = new Money(cents, "EUR");
        return a.Equals(b) && a.GetHashCode() == b.GetHashCode() && !a.Equals(new Money(cents, "USD")) && !a.Equals(new Money(cents + 1L, "EUR"));
    }

    [Property]
    public bool Metamorphic_interest_accrued_in_two_steps(byte a, byte b)
    {
        var once = new Journal();
        once.Accrue(a);
        once.Accrue(b);
        var other = new Journal();
        other.Accrue(a + b);
        return once.Last == other.Last;
    }

    [Property]
    public Property Journal_is_a_queue() => new JournalMachine().ToProperty();

    [Property(MaxTest = 20)]
    public bool Parallel_posts_all_count(PositiveInt posts)
    {
        var counters = new Counters();
        int n = 2 + (posts.Get % 4);
        Task.WaitAll([.. Enumerable.Range(0, n).Select(_ => Task.Run(() =>
        {
            counters.Post();
            counters.Add(2);
            counters.CountFor(1);
        }))]);
        return counters.Posted == n && counters.Total == 2 * n && counters.ByAccount[1] == n;
    }

    private sealed class JournalMachine : Machine<Journal, int[]>
    {
        public override Arbitrary<Setup<Journal, int[]>> Setup => Arb.From(Gen.Constant<Setup<Journal, int[]>>(new Empty()));

        public override Gen<Operation<Journal, int[]>> Next(int[] model) =>
            Gen.OneOf(
                Gen.Choose(0, 9).Select(i => (Operation<Journal, int[]>)new Enqueue(i)),
                Gen.Constant((Operation<Journal, int[]>)new Dequeue()));

        private sealed class Empty : Setup<Journal, int[]>
        {
            public override Journal Actual() => new();

            public override int[] Model() => [];
        }

        private sealed class Enqueue(int entry) : Operation<Journal, int[]>
        {
            public override Property Check(Journal actual, int[] model)
            {
                actual.Enqueue(entry);
                return actual.Pending.SequenceEqual(model).ToProperty();
            }

            public override int[] Run(int[] model) => [.. model, entry];

            public override string ToString() => $"Enqueue({entry})";
        }

        private sealed class Dequeue : Operation<Journal, int[]>
        {
            public override Property Check(Journal actual, int[] model)
            {
                actual.Dequeue();
                return actual.Pending.SequenceEqual(model).ToProperty();
            }

            public override int[] Run(int[] model) => [.. model.Skip(1)];

            public override string ToString() => "Dequeue()";
        }
    }
}
