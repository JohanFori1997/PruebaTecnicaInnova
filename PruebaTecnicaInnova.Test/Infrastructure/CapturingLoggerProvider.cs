using Microsoft.Extensions.Logging;
using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;

namespace PruebaTecnicaInnova.Test.Infrastructure;

public sealed record LogEntry(
    string Category,
    LogLevel Level,
    EventId EventId,
    string Message,
    Exception? Exception,
    IReadOnlyList<KeyValuePair<string, string>> Properties,
    IReadOnlyList<KeyValuePair<string, string>> Scopes)
{
    public string? Property(string name) =>
        Properties.FirstOrDefault(p => p.Key == name).Value;

    public string? ScopeValue(string name) =>
        Scopes.LastOrDefault(p => p.Key == name).Value;

    // Lo que escribiría un proveedor que no incluye scopes
    public string TextWithoutScopes() => string.Join(
        '\n',
        new[] { Category, EventId.Name, Message, Exception?.ToString() }
            .Concat(Properties.Select(p => $"{p.Key}={p.Value}")));

    // Todo lo que un proveedor podría llegar a escribir
    public string AllText() => string.Join(
        '\n',
        new[] { TextWithoutScopes() }
            .Concat(Scopes.Select(s => $"{s.Key}={s.Value}")));
}

// Conserva en memoria los registros de la aplicación, incluidas las
// propiedades estructuradas y los scopes
public sealed class CapturingLoggerProvider : ILoggerProvider, ISupportExternalScope
{
    private readonly ConcurrentQueue<LogEntry> _entries = new();
    private IExternalScopeProvider _scopeProvider = new LoggerExternalScopeProvider();

    public IReadOnlyCollection<LogEntry> Entries => _entries;

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) =>
        _scopeProvider = scopeProvider;

    public ILogger CreateLogger(string categoryName) =>
        new CapturingLogger(categoryName, this);

    public void Dispose()
    {
    }

    private static IEnumerable<KeyValuePair<string, string>> Pairs(object? state) =>
        state is IEnumerable<KeyValuePair<string, object?>> pairs
            ? pairs.Select(p => KeyValuePair.Create(p.Key, Format(p.Value)))
            : [];

    // Se convierte a texto al registrar: el estado puede cambiar después
    private static string Format(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        IEnumerable items => string.Join(",", items.Cast<object?>().Select(Format)),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
    };

    private sealed class CapturingLogger(
        string category,
        CapturingLoggerProvider provider) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => provider._scopeProvider.Push(state);

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var scopes = new List<KeyValuePair<string, string>>();

            provider._scopeProvider.ForEachScope(
                (scope, list) =>
                {
                    list.AddRange(Pairs(scope));

                    // El texto del scope completo, con clave vacía
                    list.Add(KeyValuePair.Create(
                        string.Empty,
                        Convert.ToString(scope, CultureInfo.InvariantCulture) ?? string.Empty));
                },
                scopes);

            provider._entries.Enqueue(new LogEntry(
                category,
                logLevel,
                eventId,
                formatter(state, exception),
                exception,
                Pairs(state).ToList(),
                scopes));
        }
    }
}
