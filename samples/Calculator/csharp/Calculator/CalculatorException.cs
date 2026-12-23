namespace Calculator;

/// <summary>An expression or operation the calculator cannot work out; the message is meant for its user.</summary>
public sealed class CalculatorException(string message) : Exception(message);
