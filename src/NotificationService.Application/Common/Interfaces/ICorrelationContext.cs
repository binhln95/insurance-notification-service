namespace NotificationService.Application.Common.Interfaces;

/// <summary>
/// The business flow the current work belongs to: the <c>x-correlation-id</c> header of a request, or the consumed event's
/// <c>correlationId</c>. Stored on every notification it creates, so a message can be traced back to the flow that caused it.
/// </summary>
public interface ICorrelationContext
{
    string CorrelationId { get; }

    void Set(string correlationId);
}
