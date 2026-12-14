using System.Text.Json;

static class LocalJson
{
    public static T Read<T>(string path)
    {
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<T>(stream);
    }

    // Write beside the destination so replacement stays on the same volume.
    public static void Write<T>(string path, T value)
    {
        string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetRandomFileName());
        var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            {
                JsonSerializer.Serialize(stream, value);
                stream.Flush(true);
            }
            File.Move(temp, path, true);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }
}
