namespace Calculator.Store;

public sealed record EvaluateAction(string Expression);

public sealed record EvaluatedAction(string Expression, double Result);

public sealed record FailedAction(string Message);

public sealed record MemoryAddAction;

public sealed record MemoryClearAction;

public sealed record MemoryRecallAction;

public sealed record ClearHistoryAction;
