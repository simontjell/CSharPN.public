using CSharPN.Core;

namespace CSharPN.Visualizer.Services;

/// <summary>
/// Registry of built-in example models available for visualization.
/// Each entry is a (Name, Factory) pair so that multiple separate simulations
/// can be created from the same model definition.
/// </summary>
public sealed class ModelCatalog
{
    public sealed record Entry(string Name, Func<CpnModel> Factory);

    public IReadOnlyList<Entry> Models { get; } = BuildCatalog();

    private static List<Entry> BuildCatalog() =>
    [
        new("Dining Philosophers (3)",  DiningPhilosophers),
        new("Simple Protocol",          SimpleProtocol),
        new("Producer-Consumer",        ProducerConsumer),
        new("Resource Allocation",      ResourceAllocation),
        new("Service Queue (Timed)",    ServiceQueueTimed),
        new("Job Shop (Hierarchical)",  JobShopHierarchical),
    ];

    // ── Dining Philosophers (3 philosophers) ──────────────────────────────────
    //
    // Philosopher p eats with forks p and p % 3 + 1 and takes both in one step, so the
    // state where everyone holds one fork cannot arise.

    private static CpnModel DiningPhilosophers() => new DinPhilModel();

    private sealed class DinPhilModel : CpnModel
    {
        public DinPhilModel()
        {
            var thinking = AddPlace<int>("Thinking", Multiset.Of(1, 2, 3));
            var eating   = AddPlace<int>("Eating");
            var forks    = AddPlace<int>("Forks",    Multiset.Of(1, 2, 3));

            var p = new Var<int>();

            AddTransition("TakeForks")
                .Input(thinking, p)
                .Input(forks, () => Multiset.Of(p.Val, p.Val % 3 + 1))
                .Output(eating, p)
                .Build();

            AddTransition("PutDownForks")
                .Input(eating, p)
                .Output(thinking, p)
                .Output(forks, () => Multiset.Of(p.Val, p.Val % 3 + 1))
                .Build();
        }
    }

    // ── Service Queue (Timed) ─────────────────────────────────────────────────
    //
    // A simple M/D/1-style service queue with pre-scheduled arrivals and a
    // fixed service time.  Demonstrates timed CPN (Jensen Vol. 2 §1):
    //
    //   Arrivals (Timed<int>) --Arrive--> Queue (int)
    //                                         |
    //                               +--Idle --+
    //                               |
    //                           StartService
    //                               |
    //                           Busy (Timed<int>)
    //                               |
    //                            Finish
    //                           /        \
    //                       Idle (int)  Done (int)
    //
    // 8 customers arrive at t = 0, 4, 8, 12, 16, 20, 24, 28.
    // Service takes 5 time units.  At most one customer served at a time.

    private static CpnModel ServiceQueueTimed() => new ServiceQueueModel();

    private sealed class ServiceQueueModel : TimedCpnModel
    {
        /// <summary>A customer being served, and the server serving them.</summary>
        public sealed record Service(int Customer, int Server);

        public ServiceQueueModel()
        {
            const int serviceTime    = 5;
            const int numCustomers   = 8;
            const int arrivalInterval = 4;

            // Pre-schedule customer arrivals.
            var arrivals = Enumerable.Range(1, numCustomers)
                .Aggregate(Multiset<Timed<int>>.Empty,
                    (m, i) => m.Add(Timed<int>.At(i, (i - 1) * arrivalInterval), 1));

            var arrivalPlace = AddTimedPlace<int>("Arrivals", arrivals);
            var queue        = AddPlace<int>("Queue");
            var busy         = AddTimedPlace<Service>("Busy");
            var idle         = AddPlace<int>("Idle", Multiset.Of(1));   // one server
            var done         = AddPlace<int>("Done");

            var customer = new Var<int>();
            var server   = new Var<int>();
            var service  = new Var<Service>();

            AddTransition("Arrive")
                .TimedInput(arrivalPlace, customer)
                .Output(queue, customer)
                .Build();

            AddTransition("StartService")
                .Input(queue,  customer)
                .Input(idle,   server)
                .TimedOutput(busy, () => new Service(customer.Val, server.Val), serviceTime)
                .Build();

            AddTransition("Finish")
                .TimedInput(busy, service)
                .Output(idle, () => service.Val.Server)
                .Output(done, () => service.Val.Customer)
                .Build();
        }
    }

    // ── Job Shop (Hierarchical) ────────────────────────────────────────────────
    //
    // A two-department job shop where jobs flow through Dept A then Dept B.
    // Demonstrates hierarchical CPN (Jensen Vol. 2 §2):
    //
    //   [Top page]
    //   Jobs --> [DeptA] --> AfterA --> [DeptB] --> Done
    //
    //   [DeptA / DeptB sub-pages]
    //   InputQueue + Workers --> StartDept --> InProcess --> FinishDept --> Workers + OutputQueue

    private static CpnModel JobShopHierarchical() => BuildJobShop();

    private static HierarchicalCpnModel BuildJobShop()
    {
        const int numJobs    = 5;
        const int workersA   = 2;
        const int workersB   = 1;

        var model  = new HierarchicalCpnModel("JobShop");
        var jobs   = model.AddPlace<int>("Jobs",
            Enumerable.Range(1, numJobs)
                      .Aggregate(Multiset<int>.Empty, (m, i) => m.Add(i, 1)));
        var afterA = model.AddPlace<int>("AfterA");
        var done   = model.AddPlace<int>("Done");

        model.AddSubPage(new DeptPage("DeptA", jobs,   afterA, workersA), "Department_A");
        model.AddSubPage(new DeptPage("DeptB", afterA, done,   workersB), "Department_B");
        return model;
    }

    /// <summary>A job in process, and the worker processing it.</summary>
    public sealed record Work(int Job, int Worker);

    private sealed class DeptPage : CpnPage
    {
        public DeptPage(string name, Place<int> input, Place<int> output, int numWorkers)
            : base(name)
        {
            In(input);
            Out(output);

            var workers   = AddPlace<int>($"Workers_{name}",
                Enumerable.Range(1, numWorkers)
                          .Aggregate(Multiset<int>.Empty, (m, i) => m.Add(i, 1)));
            var inProcess = AddPlace<Work>($"InProcess_{name}");

            var job  = new Var<int>();
            var w    = new Var<int>();
            var work = new Var<Work>();

            AddTransition($"Start_{name}")
                .Input(input,    job)
                .Input(workers,  w)
                .Output(inProcess, () => new Work(job.Val, w.Val))
                .Build();

            AddTransition($"Finish_{name}")
                .Input(inProcess, work)
                .Output(workers,  () => work.Val.Worker)
                .Output(output,   () => work.Val.Job)
                .Build();
        }
    }

    // ── Simple Protocol (Alternating Bit) ─────────────────────────────────────

    private static CpnModel SimpleProtocol() => new SimpleProtocolModel();

    private sealed class SimpleProtocolModel : CpnModel
    {
        private static readonly string[] Data = ["a", "b", "c", "d", "e", "f"];

        public sealed record Packet(int Seq, string Data);

        public SimpleProtocolModel()
        {
            var nextToSend = AddPlace<int>("NextToSend", Multiset.Of(0));
            var a          = AddPlace<Packet>("A");
            var b          = AddPlace<int>("B");
            var nextRec    = AddPlace<int>("NextRec", Multiset.Of(0));
            var received   = AddPlace<string>("Received");

            var n = new Var<int>();
            var p = new Var<Packet>();
            var k = new Var<int>();

            AddTransition("SendPacket")
                .Input(nextToSend, n)
                .Guard(() => n.Val < Data.Length)
                .Output(nextToSend, () => n.Val)
                .Output(a,          () => new Packet(n.Val % 2, Data[n.Val]))
                .Build();

            AddTransition("LosePacket")
                .Input(a, p)
                .Build();

            AddTransition("ReceivePacket_New")
                .Input(a, p)
                .Input(nextRec, k)
                .Guard(() => p.Val.Seq == k.Val % 2)
                .Output(nextRec,  () => k.Val + 1)
                .Output(received, () => p.Val.Data)
                .Output(b,        () => k.Val + 1)
                .Build();

            AddTransition("ReceivePacket_Dup")
                .Input(a, p)
                .Input(nextRec, k)
                .Guard(() => p.Val.Seq != k.Val % 2)
                .Output(nextRec, () => k.Val)
                .Output(b,       () => k.Val)
                .Build();

            AddTransition("LoseAck")
                .Input(b, k)
                .Build();

            AddTransition("ReceiveAck_Correct")
                .Input(nextToSend, n)
                .Input(b, k)
                .Guard(() => n.Val < Data.Length && k.Val == n.Val + 1)
                .Output(nextToSend, () => n.Val + 1)
                .Build();

            AddTransition("ReceiveAck_Dup")
                .Input(nextToSend, n)
                .Input(b, k)
                .Guard(() => k.Val != n.Val + 1)
                .Output(nextToSend, () => n.Val)
                .Build();
        }
    }

    // ── Producer-Consumer (bounded buffer, capacity 3) ────────────────────────

    private static CpnModel ProducerConsumer() => new ProducerConsumerModel();

    private sealed class ProducerConsumerModel : CpnModel
    {
        /// <summary>A buffer slot in use, and the producer or consumer using it.</summary>
        public sealed record Use(int Who, int Slot);

        public ProducerConsumerModel()
        {
            // Buffer slots are represented by int tokens (slot IDs 1..3).
            var freeSlots  = AddPlace<int>("FreeSlots",  Multiset.Of(1, 2, 3));
            var buffer     = AddPlace<int>("Buffer");
            var idle       = AddPlace<int>("Idle",       Multiset.Of(1));
            var producing  = AddPlace<Use>("Producing");
            var ready      = AddPlace<int>("Ready",      Multiset.Of(1));
            var consuming  = AddPlace<Use>("Consuming");

            var producer = new Var<int>();
            var consumer = new Var<int>();
            var slot     = new Var<int>();
            var use      = new Var<Use>();

            AddTransition("StartProduce")
                .Input(idle, producer)
                .Input(freeSlots, slot)
                .Output(producing, () => new Use(producer.Val, slot.Val))
                .Build();

            AddTransition("Deposit")
                .Input(producing, use)
                .Output(idle,   () => use.Val.Who)
                .Output(buffer, () => use.Val.Slot)
                .Build();

            AddTransition("StartConsume")
                .Input(ready, consumer)
                .Input(buffer, slot)
                .Output(consuming, () => new Use(consumer.Val, slot.Val))
                .Build();

            AddTransition("Finish")
                .Input(consuming, use)
                .Output(ready,     () => use.Val.Who)
                .Output(freeSlots, () => use.Val.Slot)
                .Build();
        }
    }

    // ── Resource Allocation (Jensen Vol. 1 Ch. 1, simplified) ─────────────────

    private static CpnModel ResourceAllocation() => new ResourceAllocationModel();

    private sealed class ResourceAllocationModel : CpnModel
    {
        /// <summary>A running process and the units it holds (0 = none of that type).</summary>
        public sealed record Allocation(int Process, int R1, int R2);

        public ResourceAllocationModel()
        {
            // 3 processes, 2 resource types R1 (1 unit) and R2 (2 units).
            var idle    = AddPlace<int>("Idle",    Multiset.Of(1, 2, 3));
            var running = AddPlace<Allocation>("Running");
            var r1      = AddPlace<int>("R1",      Multiset.Of(1));
            var r2      = AddPlace<int>("R2",      Multiset.Of(1, 2));

            var p = new Var<int>();
            var a = new Var<int>();          // a unit of R1
            var b = new Var<int>();          // a unit of R2
            var run = new Var<Allocation>();

            // P1 needs R1 only
            AddTransition("Start_P1")
                .Input(idle, p).Guard(() => p.Val == 1)
                .Input(r1, a)
                .Output(running, () => new Allocation(p.Val, a.Val, 0))
                .Build();
            AddTransition("Stop_P1")
                .Input(running, run).Guard(() => run.Val.Process == 1)
                .Output(idle, () => run.Val.Process)
                .Output(r1,   () => run.Val.R1)
                .Build();

            // P2 needs R2 only (one unit)
            AddTransition("Start_P2")
                .Input(idle, p).Guard(() => p.Val == 2)
                .Input(r2, b)
                .Output(running, () => new Allocation(p.Val, 0, b.Val))
                .Build();
            AddTransition("Stop_P2")
                .Input(running, run).Guard(() => run.Val.Process == 2)
                .Output(idle, () => run.Val.Process)
                .Output(r2,   () => run.Val.R2)
                .Build();

            // P3 needs both R1 and one unit of R2
            AddTransition("Start_P3")
                .Input(idle, p).Guard(() => p.Val == 3)
                .Input(r1, a)
                .Input(r2, b)
                .Output(running, () => new Allocation(p.Val, a.Val, b.Val))
                .Build();
            AddTransition("Stop_P3")
                .Input(running, run).Guard(() => run.Val.Process == 3)
                .Output(idle, () => run.Val.Process)
                .Output(r1,   () => run.Val.R1)
                .Output(r2,   () => run.Val.R2)
                .Build();
        }
    }
}
