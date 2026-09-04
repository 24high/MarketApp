namespace Marketwatch.Adapters.Tests.Infrastructure;

/// <summary>Loads recorded marketplace responses from disk.</summary>
internal static class Fixtures
{
    public static string Load(string marketplace, string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", marketplace, fileName);

        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                $"Fixture {marketplace}/{fileName} is missing. Adapter tests never hit the network, "
                + "so a missing fixture is a test setup error.",
                path);
        }

        return File.ReadAllText(path);
    }
}
