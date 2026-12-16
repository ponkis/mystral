using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using Mystral.Models;

namespace Mystral.Services;

/// <summary>
/// Maps exceptions and HTTP status codes to the status icon displayed in place of
/// a loading buffer wheel: Warning for timeouts, offline/network drops, rate limits,
/// temporary unavailability, and not-found responses; Error for hard HTTP failures,
/// unreadable/corrupt payloads, API errors, and unexpected exceptions.
/// </summary>
public static class LoadingFailureClassifier
{
    public static LoadingStatusIcon ClassifyException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        HttpRequestException? requestFailure = null;
        var cause = exception;
        while (true)
        {
            requestFailure ??= cause as HttpRequestException;
            if (cause.InnerException is null)
            {
                break;
            }

            cause = cause.InnerException;
        }

        if (exception is TimeoutException or OperationCanceledException
            || cause is TimeoutException or OperationCanceledException)
        {
            return LoadingStatusIcon.Warning;
        }

        if (exception is InvalidDataException or JsonException or NotSupportedException
            || cause is InvalidDataException or JsonException or NotSupportedException)
        {
            return LoadingStatusIcon.Error;
        }

        if (exception is IOException || cause is IOException)
        {
            return LoadingStatusIcon.Warning;
        }

        if (requestFailure is not null)
        {
            return ClassifyHttpStatus(requestFailure.StatusCode);
        }

        if (exception is GlobeUnavailableException)
        {
            return LoadingStatusIcon.Warning;
        }

        if (exception is GlobeApiException apiException)
        {
            return apiException.StatusCode is { } apiStatus
                ? ClassifyHttpStatus(apiStatus)
                : LoadingStatusIcon.Error;
        }

        return LoadingStatusIcon.Error;
    }

    public static LoadingStatusIcon ClassifyHttpStatus(HttpStatusCode? statusCode)
    {
        if (statusCode is null)
        {
            return LoadingStatusIcon.Warning;
        }

        return statusCode.Value switch
        {
            HttpStatusCode.NotFound => LoadingStatusIcon.Warning,
            HttpStatusCode.RequestTimeout => LoadingStatusIcon.Warning,
            HttpStatusCode.TooManyRequests => LoadingStatusIcon.Warning,
            HttpStatusCode.ServiceUnavailable => LoadingStatusIcon.Warning,
            HttpStatusCode.GatewayTimeout => LoadingStatusIcon.Warning,
            _ => LoadingStatusIcon.Error
        };
    }
}
