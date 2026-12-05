namespace StateSpaceExamples.Locking;

// ─────────────────────────────────────────────────────────────────────────────
// "Production" code of a small storage service protected by a lease-based lock.
// Nothing in this file knows about Petri nets: these are the types and the
// acceptance logic a real service would ship. The model in LeaseLock.cs uses
// them directly as colour sets and inside its arc inscriptions, so the state
// space exercises exactly this code in every reachable interleaving.
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>A client competing for the lock.</summary>
public sealed record Client(string Name)
{
    public static readonly Client A = new("A"), B = new("B");

    /// <summary>Client number <paramref name="i"/>: A, B, C, …</summary>
    public static Client Numbered(int i) => new(((char)('A' + i)).ToString());
    public override string ToString() => Name;
}

/// <summary>
/// A lease: the lock was granted to <paramref name="Holder"/> with fencing token
/// <paramref name="Fence"/>. Fencing tokens increase with every grant.
/// </summary>
public sealed record Lease(Client Holder, int Fence)
{
    public override string ToString() => $"{Holder}#{Fence}";
}

/// <summary>A write request carrying the fencing token of the lease under which it was issued.</summary>
public sealed record Write(Client Writer, int Fence)
{
    public override string ToString() => $"write({Writer}#{Fence})";
}

/// <summary>
/// The state of the lock service: who holds the lock (if anyone) and the last fencing
/// token handed out.
/// </summary>
public sealed record LockState(Client? Holder, int Fence)
{
    public static readonly LockState Initial = new(null, 0);
    public bool IsFree => Holder is null;
    public LockState Grant(Client c) => new(c, Fence + 1);

    /// <summary>Frees the lock if <paramref name="lease"/> is still the current lease; otherwise no change.</summary>
    public LockState Release(Lease lease) => Holder == lease.Holder && Fence == lease.Fence ? this with { Holder = null } : this;

    public override string ToString() => IsFree ? $"free(#{Fence})" : $"held({Holder}#{Fence})";
}

/// <summary>The data in storage: the fencing token and writer of the last accepted write.</summary>
public sealed record Stored(int Fence, Client? Writer)
{
    public static readonly Stored Empty = new(0, null);
    public override string ToString() => Writer is null ? "empty" : $"data({Writer}#{Fence})";
}

/// <summary>The storage service's write path.</summary>
public interface IStorage
{
    /// <summary>The stored data after <paramref name="write"/> arrives at storage holding <paramref name="current"/>.</summary>
    Stored Apply(Stored current, Write write);
}

/// <summary>Accepts every write — the design that trusts the lock.</summary>
public sealed class NaiveStorage : IStorage
{
    public Stored Apply(Stored current, Write write) => new(write.Fence, write.Writer);
}

/// <summary>
/// Rejects a write whose fencing token is older than that of the data already stored
/// (Kleppmann's fencing tokens): a client whose lease expired can no longer overwrite the
/// work of the next lease holder.
/// </summary>
public sealed class FencedStorage : IStorage
{
    public Stored Apply(Stored current, Write write)
        => write.Fence >= current.Fence ? new(write.Fence, write.Writer) : current;
}
