using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Jq;

// Runs work that recurses once a level of a JSON value (printing it, comparing it) on a thread of its own with a stack
// deep enough for the 10000 levels jq reads, rather than on the 1.5 MB stack of a thread-pool thread
public static class JqDeepThread
{
    private const int STACK_SIZE = 256 * 1024 * 1024;

    [SuppressMessage(
        category: "Microsoft.Design",
        checkId: "CA1031: Do not catch general exception types",
        Justification = "Whatever the work throws is handed to the task the caller awaits"
    )]
    public static Task<T> RunAsync<T>(Func<T> work)
    {
        TaskCompletionSource<T> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Thread thread = new(
            start: () =>
            {
                try
                {
                    completion.SetResult(work());
                }
                catch (Exception exception)
                {
                    completion.SetException(exception);
                }
            },
            maxStackSize: STACK_SIZE
        )
        {
            IsBackground = true,
            Name = "jq",
        };
        thread.Start();

        return completion.Task;
    }
}
