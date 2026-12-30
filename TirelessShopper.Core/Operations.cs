namespace TirelessShopper.Core;

/// <summary>Answers to a request to buy. Other plugins know these numbers.</summary>
public enum StartResult
{
    Started = 0,
    Busy = 1,
    InvalidCurrency = 2,
    EmptyList = 3,
    NotReady = 4,
    NotLoggedIn = 5,
    NotAllowed = 6,
    ItemUnavailable = 7,
    InvalidQuantity = 8,
    ListNotFound = 9,
    BelowCurrencyThreshold = 10,
}

/// <summary>Other plugins know these numbers, too.</summary>
public enum OperationState
{
    Unknown = 0,
    Running = 1,
    CancellationRequested = 2,
    Succeeded = 3,
    Failed = 4,
    Cancelled = 5,
}

public sealed record Operation(Guid Id, string By, OperationState State, int Index, int Total, uint ItemId, string Message)
{
    public bool IsOver => this.State is OperationState.Succeeded or OperationState.Failed or OperationState.Cancelled;
}

/// <summary>Keeps track of the purchase that runs, and remembers how the last ones ended.</summary>
public sealed class Operations
{
    private const int Remembered = 100;

    private readonly Queue<Operation> past = new();

    /// <summary>Sent once for each operation.</summary>
    public event Action<Operation>? Finished;

    public Operation? Current { get; private set; }

    public Operation? Last => this.past.LastOrDefault();

    public Guid Begin(string by, int total)
    {
        if (this.Current is not null)
            throw new InvalidOperationException("Something is being bought already.");
        this.Current = new Operation(Guid.NewGuid(), by, OperationState.Running, 0, total, 0, "Starting");
        return this.Current.Id;
    }

    public void Progress(int index, uint item, string message)
    {
        if (this.Current is { State: OperationState.Running } current)
            this.Current = current with { Index = index, ItemId = item, Message = message };
    }

    /// <summary>Only the one that runs can be cancelled.</summary>
    public bool Cancel(Guid id)
    {
        if (this.Current is not { } current || current.Id != id)
            return false;
        this.Current = current with { State = OperationState.CancellationRequested, Message = "Stopping" };
        return true;
    }

    public void End(OperationState state, string message)
    {
        if (this.Current is not { } current)
            return;
        var over = current with { State = state, Message = message, Index = state == OperationState.Succeeded ? current.Total : current.Index };
        this.past.Enqueue(over);
        while (this.past.Count > Remembered)
            this.past.Dequeue();
        this.Current = null;
        this.Finished?.Invoke(over);
    }

    public Operation? Find(Guid id) => this.Current?.Id == id ? this.Current : this.past.FirstOrDefault(x => x.Id == id);
}
