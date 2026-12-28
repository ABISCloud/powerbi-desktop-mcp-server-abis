namespace PbiMcpServer.Services.Graph;

public sealed class BuiltinParsers
{
    private readonly Dictionary<string, TokenRule[]> _parsers;

    public BuiltinParsers(IDictionary<string, TokenRule[]>? initialParsers = null)
    {
        _parsers = new Dictionary<string, TokenRule[]>(StringComparer.OrdinalIgnoreCase);
        if (initialParsers is null)
            return;

        foreach (var entry in initialParsers)
            _parsers[entry.Key] = entry.Value;
    }

    public bool TryGet(string parserName, out TokenRule[] rules)
    {
        if (_parsers.TryGetValue(parserName, out var known))
        {
            rules = known;
            return true;
        }

        rules = Array.Empty<TokenRule>();
        return false;
    }

    public void Register(string parserName, IEnumerable<TokenRule> rules)
    {
        if (string.IsNullOrWhiteSpace(parserName))
            throw new InvalidOperationException("parserName is required.");
        _parsers[parserName] = rules.ToArray();
    }
}
