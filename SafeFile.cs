using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace BluberryJam;

public static class SafeFile
{
    public static void WriteAllText(string path, string text)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, path, overwrite: true);
    }
}

public sealed class QuietWrite
{
    private readonly object _gate = new();
    private readonly string _path;
    private string? _next;
    private int _writing;

    public QuietWrite(string path) => _path = path;

    public void Save(string json, bool wait)
    {
        var start = false;
        lock (_gate)
        {
            _next = json;
            if (_writing == 0)
            {
                _writing = 1;
                start = true;
            }
        }

        if (start)
        {
            if (wait)
                Drain();
            else
                Task.Run(Drain);
            return;
        }

        if (!wait)
            return;

        while (true)
        {
            lock (_gate)
            {
                if (_writing == 0 && _next == null)
                    return;
            }

            Thread.Sleep(1);
        }
    }

    private void Drain()
    {
        try
        {
            while (true)
            {
                string? json;
                lock (_gate)
                {
                    json = _next;
                    _next = null;
                    if (json == null)
                    {
                        _writing = 0;
                        return;
                    }
                }

                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                    SafeFile.WriteAllText(_path, json);
                }
                catch (Exception ex)
                {
                    Logger.Log(ex);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            lock (_gate)
                _writing = 0;
        }
    }
}
