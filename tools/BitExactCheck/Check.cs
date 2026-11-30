namespace BitExactCheck;

/// <summary>
/// Failed bit-identity checks of this run. The comparisons that must hold
/// (audit verdicts, the Slang CPU target against the C# reference on exact
/// tests, the terrain pipelines against the CPU reference or the host-driven
/// run) report here. bitexact-check exits with code 3 if any failed, so a CI
/// job can gate on it; the Markdown output is unchanged.
/// </summary>
public static class Check
{
    static readonly List<string> _failures = new();

    public static IReadOnlyList<string> Failures { get { lock (_failures) return _failures.ToArray(); } }

    public static void Expect(bool ok, string what)
    {
        if (!ok) lock (_failures) _failures.Add(what);
    }
}
