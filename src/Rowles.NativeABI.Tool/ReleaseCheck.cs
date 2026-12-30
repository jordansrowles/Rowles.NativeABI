namespace Rowles.NativeABI.Tool;

/// <summary>One thing that verify looked at.</summary>
/// <param name="Result">passed, failed or skipped.</param>
/// <param name="Problems">What is wrong, or why it was skipped.</param>
public sealed record ReleaseCheck(string Name, string Result, params string[] Problems)
{
    public static ReleaseCheck Of(string name, params string[] problems) => new(name, problems.Length == 0 ? "passed" : "failed", problems);
}
