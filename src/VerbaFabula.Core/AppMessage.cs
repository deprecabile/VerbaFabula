using System.Collections.Immutable;
using System.Text.Json;

namespace VerbaFabula.Core;

// Only codes and scalar data cross the application boundary. Views own the wording.
public sealed record AppMessage
{
    private static readonly object ErrorKey = new();
    public string Code { get; }
    public ImmutableDictionary<string, object> Arguments { get; }
    public ImmutableArray<AppMessage> Details { get; private init; } = [];

    public AppMessage(string code, params (string Name, object Value)[] args)
    {
        Code = code;
        var values = ImmutableDictionary.CreateBuilder<string, object>();
        foreach (var (name, value) in args)
        {
            if (value is not (string or int or long or double or decimal or bool or DateTimeOffset))
                throw new ArgumentException(nameof(args));
            values.Add(name, value);
        }
        Arguments = values.ToImmutable();
    }

    public static AppMessage? Join(params AppMessage?[] messages)
    {
        var items = ImmutableArray.CreateBuilder<AppMessage>();
        foreach (var message in messages)
        {
            if (message is null) continue;
            if (message.Code == "common.multiple") items.AddRange(message.Details);
            else items.Add(message);
        }
        return items.Count switch
        {
            0 => null,
            1 => items[0],
            _ => new AppMessage("common.multiple") { Details = items.ToImmutable() }
        };
    }

    public bool Equals(AppMessage? other) => ReferenceEquals(this, other) ||
        other is not null && Code == other.Code && Arguments.Count == other.Arguments.Count &&
        Arguments.All(pair => other.Arguments.TryGetValue(pair.Key, out var value) && Equals(value, pair.Value)) &&
        Details.SequenceEqual(other.Details);

    public override int GetHashCode() => HashCode.Combine(Code, Arguments.Count, Details.Length);

    public bool HasCode(string code) => Code == code || Details.Any(item => item.HasCode(code));

    public static AppMessage FromException(Exception error) => error switch
    {
        AppException known => known.Error,
        _ when error.Data[ErrorKey] is AppMessage value => value,
        OperationCanceledException => new("failure.cancelled"),
        TimeoutException => new("failure.timeout"),
        UnauthorizedAccessException => new("failure.denied"),
        IOException => new("failure.io"),
        InvalidDataException or JsonException => new("failure.data"),
        _ => new("failure.unexpected")
    };

    // Preserve the framework exception types expected by file recovery and validation.
    internal static InvalidDataException Invalid(string code, Exception? inner = null,
        params (string Name, object Value)[] args) =>
        new(code, inner) { Data = { [ErrorKey] = new AppMessage(code, args) } };

    internal static InvalidOperationException Refused(string code, Exception? inner = null) =>
        new(code, inner) { Data = { [ErrorKey] = new AppMessage(code) } };
}

public sealed class AppException(AppMessage message, Exception? inner = null) : Exception(message.Code, inner)
{
    public AppMessage Error { get; } = message;
}
