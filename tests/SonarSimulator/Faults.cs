using System.Collections.Concurrent;

namespace SonarSimulator;

public enum FaultKind
{
    Unauthorized,
    Forbidden,
    NotFound,
    TooManyRequests,
    Unavailable,
    Slow,
    Abort,
}

/// <summary>A fault for the next <paramref name="Count"/> requests whose path contains <paramref name="PathContains"/> (empty = any).</summary>
public sealed record Fault(FaultKind Kind, string PathContains = "", int Count = 1, int RetryAfterSeconds = 1, int DelayMilliseconds = 0);

/// <summary>Faults on demand, in-process (<see cref="Enqueue"/>) or over POST /_sim/faults.</summary>
public sealed class FaultSchedule
{
    private readonly ConcurrentQueue<Fault> _queue = new();
    private readonly Lock _lock = new();

    public void Enqueue(Fault fault) => _queue.Enqueue(fault);

    public void Clear() => _queue.Clear();

    public int Pending => _queue.Count;

    /// <summary>Takes the first matching fault for this path, counting it down.</summary>
    public Fault? Take(string path)
    {
        lock (_lock)
        {
            var all = _queue.ToArray();
            _queue.Clear();
            Fault? hit = null;
            foreach (var f in all)
            {
                if (hit is null && (f.PathContains.Length == 0 || path.Contains(f.PathContains, StringComparison.Ordinal)))
                {
                    hit = f;
                    if (f.Count > 1)
                    {
                        _queue.Enqueue(f with { Count = f.Count - 1 });
                    }

                    continue;
                }

                _queue.Enqueue(f);
            }

            return hit;
        }
    }
}
