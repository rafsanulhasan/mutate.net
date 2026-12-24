namespace MutateNet.Dashboard;

/// <summary>The key a person typed, kept while the page stays open so that they type it once. It is stored nowhere.</summary>
public sealed class AdminKey
{
    /// <summary>The key.</summary>
    public string Value { get; set; } = "";
}
