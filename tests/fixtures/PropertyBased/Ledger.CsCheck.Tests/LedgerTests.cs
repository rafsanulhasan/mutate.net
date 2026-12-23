namespace Ledger.Tests;

/// <summary>One test for each kind CsCheck offers; each kind turns on the property.* mutators written for it.</summary>
public sealed class LedgerTests
{
    private static readonly Gen<Money> s_money =
        Gen.Select(Gen.Long[-1000, 1000], Gen.OneOf(Gen.Const("EUR"), Gen.Const("USD")), Gen.String[0, 3], (cents, currency, note) => new Money(cents, currency, note));

    [Fact]
    public void Random_minus_undoes_plus() =>
        Gen.Select(Gen.Long[-1000, 1000], Gen.Long[-1000, 1000])
            .Sample((a, b) => new Money(a, "EUR").Plus(new Money(b, "EUR")).Minus(new Money(b, "EUR")).Cents == a);

    [Fact]
    public void Random_order_follows_the_amount() =>
        Gen.Select(s_money, s_money).Sample((a, b) => Math.Sign(a.CompareTo(b)) == Math.Sign(a.Cents - b.Cents));

    [Fact]
    public void Random_one_pass_finds_the_best_trade() =>
        Gen.Int[1, 1000].Array[1, 12].Sample(prices => Valuation.BestTrade(prices) == Valuation.BestTradeOfAllPairs(prices));

    [Fact]
    public void Model_based_journal_is_a_queue_and_a_map() =>
        Gen.Const(() => (new Journal(), (Queue: new Queue<int>(), Balances: new Dictionary<string, int>())))
            .SampleModelBased(
                Gen.Int[0, 9].Operation<Journal, (Queue<int> Queue, Dictionary<string, int> Balances)>((j, i) => j.Enqueue(i), (m, i) => m.Queue.Enqueue(i)),
                Gen.Operation<Journal, (Queue<int> Queue, Dictionary<string, int> Balances)>(j => j.Dequeue(), m => m.Queue.TryDequeue(out _)),
                Gen.Select(Gen.OneOf(Gen.Const("a"), Gen.Const("b")), Gen.Int[0, 9]).Operation<Journal, (Queue<int> Queue, Dictionary<string, int> Balances)>(
                    (j, t) => j.SetBalance(t.Item1, t.Item2), (m, t) => m.Balances[t.Item1] = t.Item2),
                equal: (j, m) => j.Pending.SequenceEqual(m.Queue) && j.Balances.OrderBy(b => b.Key).SequenceEqual(m.Balances.OrderBy(b => b.Key)));

    [Fact]
    public void Metamorphic_interest_accrued_in_two_steps() =>
        Gen.Const(() => new Journal())
            .SampleMetamorphic(
                Gen.Select(Gen.Int[0, 200], Gen.Int[0, 200]).Metamorphic<Journal>(
                    (j, t) => { j.Accrue(t.Item1); j.Accrue(t.Item2); },
                    (j, t) => j.Accrue(t.Item1 + t.Item2)),
                equal: (a, b) => a.Last == b.Last);

    [Fact]
    public void Specification_transfer_conforms() =>
        Gen.Const(() => (new Transfer(), new TransferModel()))
            .SampleModelBased(
                Gen.Operation<Transfer, TransferModel>(t => t.Send(), m => m.Move("Draft", "Sent")),
                Gen.Operation<Transfer, TransferModel>(t => t.Settle(), m => m.Move("Sent", "Settled")),
                Gen.Operation<Transfer, TransferModel>(t => t.Cancel(), m => { m.Move("Draft", "Cancelled"); m.Move("Sent", "Cancelled"); }),
                equal: (t, m) => t.State.ToString() == m.State);

    [Fact]
    public void Parallel_counters_are_linearizable() =>
        Gen.Const(() => new Counters())
            .SampleParallel(
                Gen.Operation<Counters>("Post", c => c.Post()),
                Gen.Int[1, 9].Operation<Counters>(i => $"Add({i})", (c, i) => c.Add(i)),
                Gen.Int[0, 1].Operation<Counters>(i => $"CountFor({i})", (c, i) => c.CountFor(i)),
                equal: (a, b) => a.Posted == b.Posted && a.Total == b.Total && a.ByAccount.OrderBy(p => p.Key).SequenceEqual(b.ByAccount.OrderBy(p => p.Key)));

    [Fact]
    public void Equality_is_on_amount_and_currency() =>
        s_money.Equality(f => f
            .Compared((m, v) => new Money(v, m.Currency, m.Note), Gen.Long[-1000, 1000])
            .Compared((m, v) => new Money(m.Cents, v, m.Note), Gen.OneOf(Gen.Const("EUR"), Gen.Const("USD")))
            .Ignored((m, v) => new Money(m.Cents, m.Currency, v), Gen.String[0, 3]));

    [Fact]
    public void Regression_valuation_keeps_its_value() =>
        Check.Hash(h => h.Add(Valuation.Total([10.123456789, 20.987654321, 1234567.891], 1.1)), ExpectedHash, decimalPlaces: 6);

    [Fact]
    public void Performance_one_pass_is_faster_than_all_pairs() =>
        Gen.Int[1, 1000].Array[6].Faster(Valuation.BestTrade, Valuation.BestTradeOfAllPairs, repeat: 100);

    private const long ExpectedHash = 6759169670631696614;

    private sealed class TransferModel
    {
        public string State { get; private set; } = "Draft";

        public void Move(string from, string to)
        {
            if (State == from)
            {
                State = to;
            }
        }
    }
}
