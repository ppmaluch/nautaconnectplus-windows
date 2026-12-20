using System;
using System.Collections.Generic;

namespace NautaConnect.Core;

public readonly struct FailureDisposition : IEquatable<FailureDisposition>
{
    private FailureDisposition(bool shouldRetry, TimeSpan delay, string? reason)
    {
        ShouldRetry = shouldRetry;
        Delay = delay;
        Reason = reason;
    }

    public bool ShouldRetry { get; }
    public TimeSpan Delay { get; }
    public string? Reason { get; }

    public static FailureDisposition Retry(TimeSpan delay) => new(true, delay, null);
    public static FailureDisposition Stop(string reason) => new(false, TimeSpan.Zero, reason);

    public bool Equals(FailureDisposition other) =>
        ShouldRetry == other.ShouldRetry && Delay == other.Delay && Reason == other.Reason;

    public override bool Equals(object? obj) => obj is FailureDisposition other && Equals(other);

    public override int GetHashCode() => ShouldRetry.GetHashCode() ^ Delay.GetHashCode() ^ (Reason?.GetHashCode() ?? 0);

    public override string ToString() => ShouldRetry ? $"Retry({Delay.TotalSeconds}s)" : $"Stop({Reason})";
}

/// <summary>Pure policy helpers for periodic session health checks and automatic reconnection.</summary>
public static class ReconnectPolicy
{
    public static readonly IReadOnlyList<int> SupportedIntervals = new[] { 30, 60, 120, 300 };
    public const int DefaultIntervalSeconds = 60;

    /// <summary>Classifies a failed auto-reconnect login attempt into a backoff retry or a fatal stop.</summary>
    public static FailureDisposition Disposition(Exception error, int attempt)
    {
        if (error is PortalException { Kind: PortalErrorKind.LoginRejected } rejected)
        {
            string lower = rejected.Message.ToLowerInvariant();
            // Right after a Wi-Fi drop, the AC can momentarily report an active session before freeing it.
            bool isAlreadyConnected = lower.Contains("conectado") || lower.Contains("connected");
            if (isAlreadyConnected && attempt < 4)
            {
                return FailureDisposition.Retry(BackoffDelay(attempt));
            }
            return FailureDisposition.Stop(rejected.Message);
        }
        return FailureDisposition.Retry(BackoffDelay(attempt));
    }

    public static TimeSpan BackoffDelay(int attempt)
    {
        if (attempt <= 1) return TimeSpan.FromSeconds(15);
        return attempt switch
        {
            2 => TimeSpan.FromSeconds(30),
            3 => TimeSpan.FromSeconds(60),
            4 => TimeSpan.FromSeconds(120),
            _ => TimeSpan.FromSeconds(300),
        };
    }
}
