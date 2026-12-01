#:property PublishAot=false

using System.Security.Cryptography;
using System.Text;

Console.OutputEncoding = Encoding.UTF8;

if (args.Length != 4 || args[0] is not ("add" or "get"))
{
    Console.Error.WriteLine("Команды для MirrorStorage.cs:");
    Console.Error.WriteLine("  add <основной каталог> <зеркальный каталог> <исходный файл>");
    Console.Error.WriteLine("  get <основной каталог> <зеркальный каталог> <имя или путь выдачи>");
    return 2;
}

try
{
    string primary = ResolveDirectory(args[1]);
    string mirror = ResolveDirectory(args[2]);
    if (IsInside(primary, mirror) || IsInside(mirror, primary))
        throw new ArgumentException("Каталоги должны быть разными и не могут быть вложенными.");

    string fileName = Path.GetFileName(args[3]);
    if (string.IsNullOrWhiteSpace(fileName) || fileName is "." or ".." ||
        fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
        fileName.EndsWith(".checksum", StringComparison.OrdinalIgnoreCase))
        throw new ArgumentException("Укажите допустимое имя файла без суффикса .checksum.");

    string primaryFile = Path.Combine(primary, fileName);
    string mirrorFile = Path.Combine(mirror, fileName);
    if (args[0] == "add")
    {
        byte[] data = File.ReadAllBytes(args[3]);
        Directory.CreateDirectory(primary);
        Directory.CreateDirectory(mirror);
        SaveCopies(data, primaryFile, mirrorFile);
        Console.WriteLine($"Файл «{fileName}» сохранён. SHA-256 обеих копий подтверждён.");
        return 0;
    }

    byte[]? primaryData = CheckCopy("Основная копия", primaryFile);
    byte[]? mirrorData = CheckCopy("Зеркальная копия", mirrorFile);
    byte[]? dataToReturn = primaryData ?? mirrorData;
    if (dataToReturn is null)
    {
        Console.Error.WriteLine("Выгрузка невозможна: обе копии не прошли проверку.");
        return 1;
    }

    string destination = Path.GetFullPath(args[3]);
    string destinationDirectory = ResolveDirectory(Path.GetDirectoryName(destination)!);
    if (IsInside(primary, destinationDirectory) || IsInside(mirror, destinationDirectory))
        throw new ArgumentException("Путь выдачи должен находиться за пределами хранилища.");

    WriteNewFile(destination, dataToReturn);
    string source = primaryData is not null ? "основной копии" : "зеркальной копии";
    Console.WriteLine($"Файл «{fileName}» выгружен из {source}.");
    return 0;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException
    or ArgumentException or NotSupportedException)
{
    Console.Error.WriteLine($"Ошибка: {error.Message}");
    return 1;
}

static string ResolveDirectory(string path)
{
    string fullPath = Path.GetFullPath(path);
    string root = Path.GetPathRoot(fullPath)!;
    string current = root;
    foreach (string part in fullPath[root.Length..].Split(Path.DirectorySeparatorChar,
        StringSplitOptions.RemoveEmptyEntries))
    {
        current = Path.Combine(current, part);
        var directory = new DirectoryInfo(current);
        if (directory.LinkTarget is not null)
            current = directory.ResolveLinkTarget(returnFinalTarget: true)!.FullName;
    }
    return Path.TrimEndingDirectorySeparator(current);
}

static bool IsInside(string parent, string candidate)
{
    string relative = Path.GetRelativePath(parent, candidate);
    return !Path.IsPathRooted(relative) && relative != ".." &&
        !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
}

static void SaveCopies(byte[] data, string primary, string mirror)
{
    string hash = Convert.ToHexString(SHA256.HashData(data));
    byte[] checksum = Encoding.ASCII.GetBytes(hash + "\n");
    var written = new List<string>();
    try
    {
        foreach (string path in new[] { primary, mirror })
        {
            WriteNewFile(path, data);
            written.Add(path);
            WriteNewFile(path + ".checksum", checksum);
            written.Add(path + ".checksum");
        }

        byte[]? first = ReadVerified(primary);
        byte[]? second = ReadVerified(mirror);
        if (first is null || second is null ||
            !first.AsSpan().SequenceEqual(data) || !second.AsSpan().SequenceEqual(data))
            throw new IOException("Повторная проверка сохранённых копий не пройдена.");
    }
    catch
    {
        for (int index = written.Count - 1; index >= 0; index--)
            DeleteIncompleteFile(written[index]);
        throw;
    }
}

static void WriteNewFile(string path, byte[] data)
{
    var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    try
    {
        using (stream)
        {
            stream.Write(data);
            stream.Flush(flushToDisk: true);
        }
    }
    catch
    {
        DeleteIncompleteFile(path);
        throw;
    }
}

static void DeleteIncompleteFile(string path)
{
    try
    {
        File.Delete(path);
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"Не удалось удалить частично сохранённый файл «{path}».");
    }
}

static byte[]? CheckCopy(string label, string path)
{
    byte[]? data = ReadVerified(path);
    Console.WriteLine(data is null
        ? $"{label}: проверка не пройдена."
        : $"{label}: SHA-256 подтверждён.");
    return data;
}

static byte[]? ReadVerified(string path)
{
    string checksumPath = path + ".checksum";
    try
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
            (File.GetAttributes(checksumPath) & FileAttributes.ReparsePoint) != 0)
            return null;

        string expectedHash = File.ReadAllText(checksumPath, Encoding.ASCII).Trim();
        if (expectedHash.Length != 64)
            return null;

        byte[] data = File.ReadAllBytes(path);
        string actualHash = Convert.ToHexString(SHA256.HashData(data));
        return string.Equals(expectedHash, actualHash, StringComparison.OrdinalIgnoreCase)
            ? data
            : null;
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
    {
        return null;
    }
}
