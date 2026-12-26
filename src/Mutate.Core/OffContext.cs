using System.Runtime.CompilerServices;

namespace MutateNet.Core;

/// <summary>
/// Leaves the caller's <see cref="SynchronizationContext"/>. A method with several awaits does this once, before the first,
/// and then no await after it can come back to the caller's context: neither the ones that wait nor those that are done already.
/// </summary>
public static class OffContext
{
    /// <summary>Goes on without a context: at once when there is none, else on a thread of the pool.</summary>
    public static LeaveAwaitable Leave() => default;

    /// <summary>What <see cref="Leave"/> awaits.</summary>
    public readonly record struct LeaveAwaitable : ICriticalNotifyCompletion
    {
        /// <summary>True when there is no context to leave.</summary>
        public bool IsCompleted => SynchronizationContext.Current is null;

        /// <summary>Itself: there is nothing to wait for.</summary>
        public LeaveAwaitable GetAwaiter() => this;

        /// <summary>Nothing.</summary>
        public void GetResult()
        {
        }

        /// <inheritdoc />
        public void OnCompleted(Action continuation) => ThreadPool.QueueUserWorkItem(static next => ((Action)next!)(), continuation);

        /// <inheritdoc />
        public void UnsafeOnCompleted(Action continuation) => ThreadPool.UnsafeQueueUserWorkItem(static next => ((Action)next!)(), continuation);
    }
}
