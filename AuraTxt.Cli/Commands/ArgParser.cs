namespace AuraTxt.Cli.Commands;

/// Thrown for an option the subcommand doesn't know; Program prints it and exits 1, so a
/// typo (or a removed flag like --thinking) fails loudly instead of "succeeding" silently.
public sealed class UnknownOptionException(string option) : Exception($"Unknown option --{option}");

public static class ArgParser
{
    /// Converts ["--id","foo","--force"] into {"id":"foo","force":"true"}.
    /// Throws UnknownOptionException for any option not in `allowed`.
    public static Dictionary<string, string> Parse(string[] args, params string[] allowed)
    {
        var d = ParseAny(args);
        var unknown = d.Keys.FirstOrDefault(k => !allowed.Contains(k, StringComparer.OrdinalIgnoreCase));
        if (unknown is not null) throw new UnknownOptionException(unknown);
        return d;
    }

    private static Dictionary<string, string> ParseAny(string[] args)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) continue;
            var key = args[i][2..];
            if (i + 1 < args.Length && !args[i + 1].StartsWith("--"))
                d[key] = args[++i];
            else
                d[key] = "true";
        }
        return d;
    }
}
