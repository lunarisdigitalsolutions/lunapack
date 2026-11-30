using System.Reflection;
using System.Runtime.ExceptionServices;

namespace Lunapack.Cli.UnitTests;

public class FaultInjectingFileProxy : DispatchProxy
{
    public System.IO.Abstractions.IFile? Target { get; set; }

    public Action<MethodInfo, object?[]>? BeforeInvocation { get; set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? arguments)
    {
        var method = targetMethod ?? throw new ArgumentNullException(nameof(targetMethod));
        var invocationArguments = arguments ?? [];
        BeforeInvocation?.Invoke(method, invocationArguments);
        var target = Target ?? throw new InvalidOperationException("File proxy target is missing.");

        try
        {
            return method.Invoke(target, invocationArguments);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is { } inner)
        {
            ExceptionDispatchInfo.Capture(inner).Throw();
            throw;
        }
    }
}
