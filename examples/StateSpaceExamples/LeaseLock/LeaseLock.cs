using CSharPN.Core;

namespace StateSpaceExamples.Locking;

/// <summary>
/// A lock service that grants <em>leases</em>: a client that acquires the lock holds it for
/// <see cref="LeaseTime"/> time units, after which the lock service frees it on its own —
/// so a crashed client cannot block the others forever. The client then writes to a storage
/// service and releases the lock.
/// </summary>
/// <remarks>
/// <para>
/// The trap is the pause: a client may stall between acquiring the lock and its write
/// reaching storage (a garbage-collection pause, a slow network), for <see cref="PauseTime"/>
/// &gt; <see cref="LeaseTime"/>. Meanwhile its lease expires and another client acquires the
/// lock and writes. When the paused write finally arrives, a storage that trusts the lock
/// (<see cref="NaiveStorage"/>) lets it overwrite the newer data. Fencing tokens
/// (<see cref="FencedStorage"/>) make storage reject it.
/// </para>
/// <para>
/// Whether a write is paused is a free variable (<c>slow</c> of <c>StartWrite</c>): the state
/// space contains both outcomes of every write, whereas a simulation hits the bad
/// interleaving only by chance. <see cref="Budget"/> bounds the number of lock acquisitions,
/// which keeps the state space finite.
/// </para>
/// </remarks>
public abstract class LeaseLock : TimedCpnModel
{
    public const int LeaseTime = 3;
    public const int WriteTime = 1;
    public const int PauseTime = 5;

    public readonly Place<Client>       Idle;
    public readonly Place<int>          Budget;
    public readonly Place<LockState>    Lock;
    public readonly Place<Timed<Lease>> Leases;    // lease timers of the lock service
    public readonly Place<Lease>        Holding;   // the client believes it holds the lock
    public readonly Place<Timed<Write>> Writing;   // write on its way to storage
    public readonly Place<Stored>       Storage;
    public readonly Place<Lease>        Done;      // write finished, lock to be released

    /// <param name="storage">The write path of the storage service.</param>
    /// <param name="acquisitions">How many times, in total, the lock can be granted.</param>
    /// <param name="clients">Number of clients (named A, B, C, …).</param>
    public LeaseLock(IStorage storage, int acquisitions = 3, int clients = 2)
        : base($"LeaseLock ({storage.GetType().Name})")
    {
        Idle    = AddPlace("Idle", Multiset.Of(Enumerable.Range(0, clients).Select(Client.Numbered)));
        Budget  = AddPlace("Budget", Multiset.Of(acquisitions));
        Lock    = AddPlace("Lock", Multiset.Of(LockState.Initial));
        Leases  = AddTimedPlace<Lease>("Leases");
        Holding = AddPlace<Lease>("Holding");
        Writing = AddTimedPlace<Write>("Writing");
        Storage = AddPlace("Storage", Multiset.Of(Stored.Empty));
        Done    = AddPlace<Lease>("Done");

        var c    = new Var<Client>("c");
        var n    = new Var<int>("n");
        var l    = new Var<LockState>("l");
        var h    = new Var<Lease>("h");
        var t    = new Var<Lease>("t");
        var w    = new Var<Write>("w");
        var s    = new Var<Stored>("s");
        var d    = new Var<Lease>("d");
        var slow = new Var<bool>("slow");

        // ── Lock service ──────────────────────────────────────────────────────
        AddTransition("Acquire")
            .Input(Idle, c).Input(Lock, l).Input(Budget, n)
            .Guard(() => l.Val.IsFree && n.Val > 0)
            .Output(Lock, () => l.Val.Grant(c.Val))
            .Output(Holding, () => new Lease(c.Val, l.Val.Fence + 1))
            .TimedOutput(Leases, () => new Lease(c.Val, l.Val.Fence + 1), LeaseTime)
            .Output(Budget, () => n.Val - 1)
            .Build();

        AddTransition("Expire")
            .TimedInput(Leases, t).Input(Lock, l)
            .Output(Lock, () => l.Val.Release(t.Val))
            .Build();

        // ── Client ────────────────────────────────────────────────────────────
        AddTransition("StartWrite")
            .Input(Holding, h)
            .TimedOutput(Writing, () => new Write(h.Val.Holder, h.Val.Fence),
                         () => slow.Val ? PauseTime : WriteTime)
            .Free(slow)
            .Build();

        AddTransition("Release")
            .Input(Done, d).Input(Lock, l)
            .Output(Lock, () => l.Val.Release(d.Val))
            .Output(Idle, () => d.Val.Holder)
            .Build();

        // ── Storage service (production code) ─────────────────────────────────
        AddTransition("Write")
            .TimedInput(Writing, w).Input(Storage, s)
            .Output(Storage, () => storage.Apply(s.Val, w.Val))
            .Output(Done, () => new Lease(w.Val.Writer, w.Val.Fence))
            .Build();
    }
}

/// <summary>The lease lock in front of a storage that trusts it.</summary>
public sealed class NaiveLeaseLock() : LeaseLock(new NaiveStorage());

/// <summary>The lease lock in front of a storage that checks fencing tokens.</summary>
public sealed class FencedLeaseLock() : LeaseLock(new FencedStorage());
