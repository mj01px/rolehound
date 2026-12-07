using System.Collections.Concurrent;

namespace Rolehound.Api.Features.Social;

/// <summary>
/// Tells waiting requests that something social changed for a person: a message arrived or was
/// read, a friendship was asked for, accepted or ended. Each person has a version that goes up on
/// every change; <c>GET /social/events</c> holds the request until the version moves past the one
/// the browser knows, so a message shows up as soon as it is sent instead of at the next poll.
/// </summary>
/// <remarks>
/// In memory: the API runs as one process. The versions start from the process start time, so
/// after a restart every browser's version differs from the new one and it catches up at once.
/// </remarks>
public sealed class SocialSignals
{
    private readonly long start = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private readonly ConcurrentDictionary<Guid, Slot> slots = new();

    public long Version(Guid user)
    {
        var slot = slots.GetOrAdd(user, _ => new Slot());
        lock (slot)
        {
            return start + slot.Version;
        }
    }

    public void Notify(params Guid[] users)
    {
        foreach (var user in users)
        {
            var slot = slots.GetOrAdd(user, _ => new Slot());
            TaskCompletionSource changed;
            lock (slot)
            {
                slot.Version++;
                changed = slot.Changed;
                slot.Changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            changed.TrySetResult();
        }
    }

    /// <summary>Returns the current version once it differs from <paramref name="since"/>, or after <paramref name="timeout"/>.</summary>
    public async Task<long> WaitAsync(Guid user, long since, TimeSpan timeout, CancellationToken ct)
    {
        var slot = slots.GetOrAdd(user, _ => new Slot());
        Task changed;
        lock (slot)
        {
            if (start + slot.Version != since)
            {
                return start + slot.Version;
            }

            changed = slot.Changed.Task;
        }

        await Task.WhenAny(changed, Task.Delay(timeout, ct));
        ct.ThrowIfCancellationRequested();
        return Version(user);
    }

    private sealed class Slot
    {
        public long Version;

        public TaskCompletionSource Changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
