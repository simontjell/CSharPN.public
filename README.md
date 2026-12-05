# CSharPN

[![NuGet](https://img.shields.io/nuget/v/CSharPN.Core.svg)](https://www.nuget.org/packages/CSharPN.Core/)

**A code-first framework for Coloured Petri Net modelling with C# as the inscription language.**

CSharPN lets you model, simulate, and visualise [Coloured Petri Nets](https://en.wikipedia.org/wiki/Coloured_Petri_net) (CPNs) without a dedicated graphical editor or a separate inscription language. A model is an ordinary C# class: colour sets are C# types, arc expressions and guards are lambda expressions, and the whole model enjoys IntelliSense, compile-time type checking, and the full .NET ecosystem.

An interactive Blazor-based visualiser provides animation and step-by-step simulation — including directly inside VS Code via a companion extension.

This repository accompanies the paper *“CSharPN: A Code-First Framework for Coloured Petri Net Modelling with C# as Inscription Language”*, accepted at **PNSE'26** (International Workshop on Petri Nets and Software Engineering, satellite workshop of Petri Nets 2026).

## A model at a glance

```csharp
using CSharPN.Core;

public class Simple : CpnModel
{
    public readonly Place<int> Input;
    public readonly Place<Result> Results;

    public record Result(int Input, int Output);

    public Simple() : base("Simple")
    {
        Input   = AddPlace("Input", Multiset.Of(1, 2, 3));
        Results = AddPlace<Result>("Output");

        var x = new Var<int>();

        AddTransition("Double")
            .Input(Input, x)
            .Output(Results, () => new(x, x * 2))
            .Build();
    }
}
```

CSharPN supports **untimed**, **timed**, and **hierarchical** CPNs within a single framework.

## State space analysis as unit tests

`CSharPN.Core` generates the full state space of a model — including timed models, with the
time equivalence method — and checks behavioural properties on it: invariants, deadlocks,
bounds, home and liveness properties, and CTL formulas. `CSharPN.Xunit` turns the checks into
xUnit tests that fail with a shortest counterexample:

```csharp
public sealed class LockSpace : StateSpaceFixture<NaiveLeaseLock>;   // generated once, shared

public class LockTests(LockSpace fx) : IClassFixture<LockSpace>
{
    [Fact]
    public void Storage_never_accepts_a_stale_write() =>
        CpnAssert.AlwaysOnArcs(fx.Space,
            a => a.Target.Marking(fx.Model.Storage).Single().Fence
              >= a.Source.Marking(fx.Model.Storage).Single().Fence,
            "stored data never goes back to an older lease");
}
```

```
Violated: stored data never goes back to an older lease
The binding element Write <w=write(A#1), s=data(B#2)> can occur in #62 and violates the property.
Counterexample (10 steps):
  #1 (initial marking)
     1. Acquire    <c=A, l=free(#0), n=3>  @0  → #2
     2. StartWrite <h=A#1, slow=True>  @0  → #5
     3. Expire     <t=A#1, l=held(A#1)>  @3  → #9
     4. Acquire    <c=B, l=free(#1), n=2>  @3  → #13
     ...
```

See `examples/StateSpaceExamples.Tests` for complete suites (a lease-based lock with fencing
tokens, and the OAuth2 model of the PNSE'26 paper).

## Repository layout

| Path | Description |
|------|-------------|
| `src/CSharPN.Core` | The core framework: places, transitions, arcs, multisets, simulator (untimed, timed, hierarchical), and state space analysis (`CSharPN.Analysis`). |
| `src/CSharPN.Xunit` | State space properties as xUnit tests: fixture, `CpnAssert`, theory data over transitions and places. |
| `src/CSharPN.Visualizer` | Blazor visualiser components and layout engine. |
| `src/CSharPN.Visualizer.Server` | Blazor Server host; compiles a model file with Roslyn and hot-reloads it on save. |
| `src/CSharPN.Wasm` | Blazor WebAssembly build of the visualiser. |
| `examples/` | Classic, timed, hierarchical, and user-API example models; `StateSpaceExamples(.Tests)` for state space analysis. |
| `tests/` | xUnit test suites for the core framework, the visualiser and `CSharPN.Xunit`. |
| `tools/` | Standalone packing/test tooling. |
| `scripts/` | Build and serve scripts. |
| `vscode-extension/` | VS Code extension for live in-editor CPN preview. |

## Requirements

- [.NET SDK 10.0+](https://dotnet.microsoft.com/)

## Install

The core framework is published to [NuGet](https://www.nuget.org/packages/CSharPN.Core/):

```bash
dotnet add package CSharPN.Core
dotnet add package CSharPN.Xunit   # state space analysis as xUnit tests
```

Packages are versioned with [Semantic Versioning](https://semver.org/) and released
automatically from [Conventional Commits](https://www.conventionalcommits.org/) via
[release-please](https://github.com/googleapis/release-please). Publishing uses
nuget.org [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing)
(OIDC) — no API key is stored.

## Build & test

```bash
dotnet build CSharPN.sln --configuration Release
dotnet test  CSharPN.sln --configuration Release
```

## Run an example

```bash
dotnet run --project examples/ClassicExamples
```

## Run the visualiser

The Blazor Server visualiser (full features, including hot reload of a model file as you edit it in your own editor):

```bash
./scripts/serve.sh                 # http://localhost:5000
./scripts/serve.sh examples/ClassicExamples/Simple.cs   # single model, hot-reload
```

The WebAssembly build (no server, static hosting):

```bash
./scripts/build-and-serve-wasm.sh  # http://localhost:8080
```

A hosted WebAssembly build is available at <https://simontjell.github.io/CSharPN.public/>.

## VS Code extension

The `vscode-extension/` folder contains *CPN Preview*, which opens the visualiser in a side panel next to your model source and hot-reloads on save. See [`vscode-extension/README.md`](vscode-extension/README.md) for build and install instructions.

## Citing

If you use CSharPN in academic work, please cite the PNSE'26 paper
([CEUR-WS Vol-4236](https://ceur-ws.org/Vol-4236/paper11.pdf); the camera-ready PDF is
also available at [`papers/PNSE2026.pdf`](papers/PNSE2026.pdf)):

```bibtex
@inproceedings{tjell2026csharpn,
  author    = {Simon Tjell},
  title     = {{CSharPN: A Code-First Framework for Coloured Petri Net Modelling with C\# as Inscription Language}},
  booktitle = {Joint Workshop Proceedings of PNSE'26, PNAS'26, ATAED'26 and PHOCON'26
               co-located with the 47th International Conference on Application and
               Theory of Petri Nets and Concurrency (PETRI NETS 2026)},
  editor    = {Michael K{\"o}hler-Bu{\ss}meier and Daniel Moldt and Heiko R{\"o}lke and
               Lorenzo Capra and Robin Bergenthum and Sander Leemans and Andrey Rivkin and
               Uli Fahrenberg and Lo{\"i}c H{\'e}lou{\"e}t and Philipp Schlehuber-Caissier and
               Krzysztof Ziemia{\'n}ski},
  series    = {CEUR Workshop Proceedings},
  volume    = {4236},
  publisher = {CEUR-WS.org},
  address   = {Hamburg, Germany},
  year      = {2026},
  issn      = {1613-0073},
  url       = {https://ceur-ws.org/Vol-4236/paper11.pdf},
}
```

## License

Released under the [MIT License](LICENSE).
