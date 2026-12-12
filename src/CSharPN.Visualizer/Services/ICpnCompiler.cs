using CSharPN.Core;

namespace CSharPN.Visualizer.Services;

public sealed record CompileDiagnostic(
    string Severity,
    string Code,
    string Message,
    int Line,
    int Column);

/// <param name="ModelTypes">Every model class the sources declare, the one of <paramref name="Model"/> included.</param>
public sealed record CompileResult(
    CpnModel? Model,
    IReadOnlyList<CompileDiagnostic> Diagnostics,
    IReadOnlyList<Type>? ModelTypes = null);

/// <summary>
/// Optional service — registered only on the Server host.
/// Absent in WASM builds; resolved via IServiceProvider.GetService.
/// </summary>
public interface ICpnCompiler
{
    /// <summary>
    /// Compiles a model that may be split across several source files (e.g.
    /// <c>Domain.cs</c> + <c>Model.cs</c>). Files using top-level statements (a driver
    /// <c>Program.cs</c>) are ignored.
    /// </summary>
    CompileResult Compile(IReadOnlyList<string> sources);
}
