namespace CartService.IntegrationTests;

/// <summary>A LiteDB file in the temp folder that is removed when the test is done.</summary>
public sealed class TempDatabase : IDisposable
{
    public TempDatabase() =>
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"cart-tests-{Guid.NewGuid():N}.db");

    public string Path { get; }

    public string ConnectionString => $"Filename={Path}";

    public void Dispose()
    {
        // LiteDB keeps a "-log" journal next to the data file.
        foreach (var file in new[] { Path, System.IO.Path.ChangeExtension(Path, null) + "-log.db" })
        {
            Delete(file);
        }
    }

    // A test host releases the file shortly after it is disposed, so deleting may need a few attempts.
    private static void Delete(string file)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Delete(file);
                return;
            }
            catch (IOException) when (attempt < 100)
            {
                Thread.Sleep(50);
            }
        }
    }
}
