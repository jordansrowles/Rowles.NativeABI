namespace Rowles.NativeABI.Tests.Infrastructure;

internal static class Repository
{
    public static string Root { get; } = Find();

    private static string Find()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "Rowles.NativeABI.slnx"))) return folder.FullName;
        throw new InvalidOperationException("Run the tests from a build inside the repository.");
    }
}
