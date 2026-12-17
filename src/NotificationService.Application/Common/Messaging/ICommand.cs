using MediatR;

namespace NotificationService.Application.Common.Messaging;

/// <summary>A request that changes state and returns nothing.</summary>
public interface ICommand : IRequest;

/// <summary>A request that changes state and returns <typeparamref name="TResponse"/>.</summary>
public interface ICommand<out TResponse> : IRequest<TResponse>;

public interface ICommandHandler<in TCommand> : IRequestHandler<TCommand>
    where TCommand : ICommand;

public interface ICommandHandler<in TCommand, TResponse> : IRequestHandler<TCommand, TResponse>
    where TCommand : ICommand<TResponse>;
