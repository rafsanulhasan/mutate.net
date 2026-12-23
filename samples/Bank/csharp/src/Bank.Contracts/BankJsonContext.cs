using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bank.Contracts;

/// <summary>JSON for every message, generated at build time.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(NewCustomer))]
[JsonSerializable(typeof(CustomerDetails))]
[JsonSerializable(typeof(IReadOnlyList<CustomerDetails>))]
[JsonSerializable(typeof(NewAccount))]
[JsonSerializable(typeof(AccountDetails))]
[JsonSerializable(typeof(IReadOnlyList<AccountDetails>))]
[JsonSerializable(typeof(NewTransfer))]
[JsonSerializable(typeof(TransferDetails))]
[JsonSerializable(typeof(LoanApplication))]
[JsonSerializable(typeof(LoanOffer))]
[JsonSerializable(typeof(IReadOnlyList<Problem>))]
public sealed partial class BankJsonContext : JsonSerializerContext;
