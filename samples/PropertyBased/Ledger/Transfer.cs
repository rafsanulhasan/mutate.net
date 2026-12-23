namespace Ledger;

public enum TransferState
{
    Draft,
    Sent,
    Settled,
    Cancelled,
}

/// <summary>A transfer: a draft is sent, a sent one settles, and either can be cancelled.</summary>
public sealed class Transfer
{
    public TransferState State { get; private set; } = TransferState.Draft;

    public void Send()
    {
        if (State == TransferState.Draft)
        {
            State = TransferState.Sent;
        }
    }

    public void Settle()
    {
        if (State == TransferState.Sent)
        {
            State = TransferState.Settled;
        }
    }

    public void Cancel()
    {
        if (State is TransferState.Draft or TransferState.Sent)
        {
            State = TransferState.Cancelled;
        }
    }
}
