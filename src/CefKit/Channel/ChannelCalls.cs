using System.Collections.Concurrent;
using System.Text.Json;

namespace CefKit.Channel;

/// <summary>
/// The calls of the browser side that wait for a render process: evaluations and pings, by request id for every
/// channel of the process. A call ends with its answer, with the detachment of its frame, or with its cancellation.
/// </summary>
internal static class ChannelCalls
{
    private static readonly ConcurrentDictionary<int, PendingCall> s_calls = new();
    private static int s_lastId;

    /// <summary>
    /// A new evaluation in a frame.
    /// </summary>
    public static (int Id, Task<JsonElement> Task) StartEvaluation(string frameId, CancellationToken cancellationToken)
    {
        var call = new PendingCall(frameId, evaluation: true);
        return (Register(call, cancellationToken), call.Evaluation!.Task);
    }

    /// <summary>
    /// A new ping of a frame's render process.
    /// </summary>
    public static (int Id, Task Task) StartPing(string frameId, CancellationToken cancellationToken)
    {
        var call = new PendingCall(frameId, evaluation: false);
        return (Register(call, cancellationToken), call.Ping!.Task);
    }

    /// <summary>
    /// The answer of the render process side: one of the ChannelProtocol.Result* statuses and its text. Unknown ids
    /// (ended calls) are ignored.
    /// </summary>
    public static void Complete(int id, int status, string text)
    {
        if (!s_calls.TryRemove(id, out var call))
        {
            return;
        }

        switch (status)
        {
            case ChannelProtocol.ResultJson:
                try
                {
                    using var document = JsonDocument.Parse(text);
                    call.Succeed(document.RootElement.Clone());
                }
                catch (JsonException ex)
                {
                    call.Fail(new CefScriptChannelException($"The render process answered with text that is not JSON: {ex.Message}"));
                }

                break;
            case ChannelProtocol.ResultUndefined:
                call.Succeed(default);
                break;
            case ChannelProtocol.ResultScriptError:
                call.Fail(new CefScriptException(text));
                break;
            default:
                call.Fail(new CefScriptChannelException(text));
                break;
        }
    }

    /// <summary>
    /// Ends a call with an exception.
    /// </summary>
    public static void Fail(int id, Exception error)
    {
        if (s_calls.TryRemove(id, out var call))
        {
            call.Fail(error);
        }
    }

    /// <summary>
    /// The frame lost its render process (its document went, the process ended, or the browser closed): its calls get
    /// no answer.
    /// </summary>
    public static void FailFrame(string frameId)
    {
        foreach (var (id, call) in s_calls)
        {
            if (call.FrameId == frameId && s_calls.TryRemove(id, out var removed))
            {
                removed.Fail(new CefScriptChannelException("The frame went away: its document closed, its render process ended or the browser closed"));
            }
        }
    }

    private static int Register(PendingCall call, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var id = Interlocked.Increment(ref s_lastId);
        s_calls[id] = call;
        if (cancellationToken.CanBeCanceled)
        {
            call.Registration = cancellationToken.Register(() =>
            {
                if (s_calls.TryRemove(id, out var canceled))
                {
                    canceled.Cancel(cancellationToken);
                }
            });
        }

        return id;
    }

    /// <summary>
    /// A call that waits for the render process: an evaluation or a ping.
    /// </summary>
    private sealed class PendingCall(string frameId, bool evaluation)
    {
        public string FrameId { get; } = frameId;

        public TaskCompletionSource<JsonElement>? Evaluation { get; } =
            evaluation ? new(TaskCreationOptions.RunContinuationsAsynchronously) : null;

        public TaskCompletionSource? Ping { get; } = evaluation ? null : new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationTokenRegistration Registration { get; set; }

        public void Succeed(JsonElement value)
        {
            Registration.Unregister();
            if (Evaluation is not null)
            {
                Evaluation.TrySetResult(value);
            }
            else
            {
                Ping!.TrySetResult();
            }
        }

        public void Fail(Exception error)
        {
            Registration.Unregister();
            if (Evaluation is not null)
            {
                Evaluation.TrySetException(error);
            }
            else
            {
                Ping!.TrySetException(error);
            }
        }

        public void Cancel(CancellationToken cancellationToken)
        {
            if (Evaluation is not null)
            {
                Evaluation.TrySetCanceled(cancellationToken);
            }
            else
            {
                Ping!.TrySetCanceled(cancellationToken);
            }
        }
    }
}
