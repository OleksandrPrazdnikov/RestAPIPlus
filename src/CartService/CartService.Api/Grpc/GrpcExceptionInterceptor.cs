using CartService.Application.Exceptions;
using CartService.Domain.Exceptions;
using Grpc.Core;
using Grpc.Core.Interceptors;

namespace CartService.Api.Grpc;

/// <summary>
/// The gRPC counterpart of the exception mapping of the REST API: the errors the cart raises on purpose become status codes
/// (validation → INVALID_ARGUMENT, missing cart or item → NOT_FOUND, catalog down → UNAVAILABLE). A call the client cancelled
/// or abandoned (deadline, closed stream, lost connection) is logged as such and ends with CANCELLED instead of an error.
/// Anything else stays an unhandled error and is logged by gRPC itself (status UNKNOWN, details hidden from the client).
/// </summary>
public sealed partial class GrpcExceptionInterceptor(ILogger<GrpcExceptionInterceptor> logger) : Interceptor
{
    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request, ServerCallContext context, UnaryServerMethod<TRequest, TResponse> continuation)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        try
        {
            return await continuation(request, context);
        }
        catch (Exception exception) when (Translate(exception, context) is { } rpcException)
        {
            throw rpcException;
        }
    }

    public override async Task<TResponse> ClientStreamingServerHandler<TRequest, TResponse>(
        IAsyncStreamReader<TRequest> requestStream, ServerCallContext context, ClientStreamingServerMethod<TRequest, TResponse> continuation)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        try
        {
            return await continuation(requestStream, context);
        }
        catch (Exception exception) when (Translate(exception, context) is { } rpcException)
        {
            throw rpcException;
        }
    }

    public override async Task ServerStreamingServerHandler<TRequest, TResponse>(
        TRequest request, IServerStreamWriter<TResponse> responseStream, ServerCallContext context, ServerStreamingServerMethod<TRequest, TResponse> continuation)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        try
        {
            await continuation(request, responseStream, context);
        }
        catch (Exception exception) when (Translate(exception, context) is { } rpcException)
        {
            throw rpcException;
        }
    }

    public override async Task DuplexStreamingServerHandler<TRequest, TResponse>(
        IAsyncStreamReader<TRequest> requestStream,
        IServerStreamWriter<TResponse> responseStream,
        ServerCallContext context,
        DuplexStreamingServerMethod<TRequest, TResponse> continuation)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        try
        {
            await continuation(requestStream, responseStream, context);
        }
        catch (Exception exception) when (Translate(exception, context) is { } rpcException)
        {
            throw rpcException;
        }
    }

    /// <summary>The status the client gets for <paramref name="exception"/>, or <see langword="null"/> to let it through.</summary>
    private RpcException? Translate(Exception exception, ServerCallContext context)
    {
        switch (exception)
        {
            case RpcException:
                return null;
            case ValidationFailedException:
                return Failed(StatusCode.InvalidArgument, exception, context);
            case NotFoundException:
                return Failed(StatusCode.NotFound, exception, context);
            case CatalogUnavailableException:
                return Failed(StatusCode.Unavailable, exception, context);
            case OperationCanceledException or IOException when context.CancellationToken.IsCancellationRequested:
                LogCancelled(logger, context.Method, context.Peer);
                return new RpcException(new Status(StatusCode.Cancelled, "The call was cancelled."));
            default:
                return null;
        }
    }

    private RpcException Failed(StatusCode code, Exception exception, ServerCallContext context)
    {
        LogFailed(logger, context.Method, code, exception.Message);
        return new RpcException(new Status(code, exception.Message));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "gRPC {Method} from {Peer} was cancelled by the client (or its deadline passed)")]
    private static partial void LogCancelled(ILogger logger, string method, string peer);

    [LoggerMessage(Level = LogLevel.Warning, Message = "gRPC {Method} failed with {StatusCode}: {Detail}")]
    private static partial void LogFailed(ILogger logger, string method, StatusCode statusCode, string detail);
}
