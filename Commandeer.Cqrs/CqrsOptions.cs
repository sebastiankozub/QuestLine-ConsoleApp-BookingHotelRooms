using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cqrs;

/// <summary>
/// Settings of the CQRS pipeline, set with
/// <see cref="CqrsServiceCollectionExtensions.AddCommandeerCqrs(IServiceCollection, Action{CqrsOptions}, Assembly[])"/>.
/// One instance per service collection, read by the dispatcher.
/// </summary>
public sealed class CqrsOptions
{
    /// <summary>The <see cref="MaxNestingDepth"/> when the app sets none.</summary>
    public const int DefaultMaxNestingDepth = 16;

    /// <summary>
    /// How many requests deep a request sent from inside a handler may be nested below the top-level request; the
    /// next one is refused with an <see cref="Error.UnexpectedCode"/> failure that names the chain, so runaway
    /// recursion ends instead of exhausting the stack. 0 refuses every nested request; the default is 16.
    /// </summary>
    public int MaxNestingDepth { get; set; } = DefaultMaxNestingDepth;
}
