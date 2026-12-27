using LiminalityV2.Core;

namespace LiminalityV2.Network;

// Tries several routes in order. A route that just failed is skipped for a while, so a queue of messages doesn't wait on a dead route for every single message.
public sealed class FallbackMessageTransport : IMessageTransport
{
    private static readonly TimeSpan SkipAfterFailure = TimeSpan.FromSeconds(30);

    private readonly IMessageTransport[] _routes;
    private readonly DateTime[] _skipUntil;

    public FallbackMessageTransport(params IMessageTransport[] routes)
    {
        _routes = routes;
        _skipUntil = new DateTime[routes.Length];
    }

    public async Task<SendResult> SendAsync(Message message, CancellationToken ct = default)
    {
        for (var i = 0; i < _routes.Length; i++)
        {
            var isLast = i == _routes.Length - 1;
            if (!isLast && DateTime.UtcNow < _skipUntil[i]) continue;

            var result = SendResult.RetryLater;
            try
            {
                result = await _routes[i].SendAsync(message, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // treat any failure as "this route didn't work"
            }

            if (result.Status is SendStatus.Delivered or SendStatus.SequenceConflict)
                return result;

            _skipUntil[i] = DateTime.UtcNow + SkipAfterFailure;
        }
        
        return SendResult.RetryLater;
    }
}