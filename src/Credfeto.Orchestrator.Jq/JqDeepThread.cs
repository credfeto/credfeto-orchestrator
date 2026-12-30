using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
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

    // The same work for a caller that is not async: the thread joined, and the JqException the work threw thrown again
    // here (the work is a jq run, whose only failure is jq's)
    public static T RunToEnd<T>(Func<T> work)
    {
        DeepWork<T> deep = new(work);
        Thread thread = new(start: deep.Run, maxStackSize: STACK_SIZE) { IsBackground = true, Name = "jq" };
        thread.Start();
        thread.Join();

        return deep.Result();
    }

    private sealed class DeepWork<T>
    {
        private readonly Func<T> _work;
        private ExceptionDispatchInfo? _failure;
        private T? _result;

        public DeepWork(Func<T> work)
        {
            this._work = work;
        }

        public void Run()
        {
            try
            {
                this._result = this._work();
            }
            catch (JqException exception)
            {
                this._failure = ExceptionDispatchInfo.Capture(exception);
            }
        }

        public T Result()
        {
            this._failure?.Throw();

            return this._result!;
        }
    }
}
